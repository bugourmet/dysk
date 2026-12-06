using Dysk.Core.Actions;
using Dysk.Core.Collection;
using Dysk.Core.Common;
using Dysk.Core.Rules;
using Dysk.Core.Smart;
using Dysk.Core.Storage;

namespace Dysk.Core;

public sealed record AlertRaised(AlertRecord Record, RuleHit Hit, IReadOnlyList<(ProcessInfo, ActionResult)> Results)
{
    /// <summary>Kill and suspend are never done automatically: the alert asks the user instead.</summary>
    public bool NeedsConfirmation => ActionPolicy.AsksFirst(Hit.EffectiveAction.Kind);
}

public sealed record MonitorOptions(
    TimeSpan? Tick = null,
    TimeSpan? FlushEvery = null,
    TimeSpan? SmartPoll = null,
    TimeSpan? IdleThreshold = null,
    int RetentionDays = 90,
    bool RunTimers = true)
{
    public TimeSpan TickInterval => Tick ?? TimeSpan.FromSeconds(1);
    public TimeSpan FlushInterval => FlushEvery ?? TimeSpan.FromSeconds(60);
    public TimeSpan SmartInterval => SmartPoll ?? TimeSpan.FromHours(1);
    public TimeSpan Idle => IdleThreshold ?? TimeSpan.FromMinutes(5);
}

/// <summary>
/// Wires collection → aggregation → rules → actions → storage. UI-free so a Windows service can host it later.
/// Disk writes happen only in Flush (every 60 s) to keep Dysk's own wear negligible.
/// </summary>
public sealed class DyskMonitor : IDisposable
{
    private readonly IIoEventSource _src;
    private readonly IoAggregator _agg;
    private readonly RuleEngine _engine;
    private readonly IDriveWearReader _wear;
    private readonly IIdleProvider _idle;
    private readonly IClock _clock;
    private readonly MonitorOptions _opts;
    private readonly SemaphoreSlim _tickGate = new(1, 1);
    private readonly object _queueLock = new();
    private readonly List<AlertRecord> _pendingAlerts = [];
    private readonly List<DriveWearSample> _pendingWear = [];
    private readonly List<Timer> _timers = [];
    private readonly int _ownPid = Environment.ProcessId;
    private DateTimeOffset? _lastPrune;
    private RuleSet? _watchedFor;
    private bool _started, _disposed;

    public DyskMonitor(IIoEventSource src, IoAggregator agg, RuleEngine engine, RuleStore rules, ActionCoordinator actions,
        DyskDb db, IDriveWearReader wear, IIdleProvider idle, IClock clock, MonitorOptions opts)
    {
        _src = src; _agg = agg; _engine = engine; Rules = rules; Actions = actions;
        Db = db; _wear = wear; _idle = idle; _clock = clock; _opts = opts;
    }

    public static DyskMonitor CreateDefault(MonitorOptions? options = null)
    {
        var clock = SystemClock.Instance;
        return new DyskMonitor(
            KernelIoCollector.CreateDefault(), new IoAggregator(clock), new RuleEngine(clock), new RuleStore(DataPaths.Rules),
            new ActionCoordinator(new ProcessActions()), new DyskDb(DataPaths.Db), new DriveWearReader(), new Win32IdleProvider(),
            clock, options ?? new MonitorOptions());
    }

    public RuleStore Rules { get; }
    public DyskDb Db { get; }
    public ActionCoordinator Actions { get; }
    public RuleEngine Engine => _engine;
    public IoAggregator Aggregator => _agg;
    public IIoEventSource Collector => _src;

    /// <summary>Collection continues while paused; rules are not evaluated.</summary>
    public bool Paused { get; set; }

    /// <summary>When set, each flush also appends the minute rollups as CSV. Null (off) by default.</summary>
    public ActivityLog? ActivityLog { get; set; }

    public IReadOnlyList<DriveWear> LastWear { get; private set; } = [];

    public event Action<AlertRaised>? Alert;
    public event Action<CollectorState, string?>? CollectorStateChanged;
    public event Action<ProcessInfo, RuleAction, ActionResult>? ActionReapplied;
    public event Action<IReadOnlyList<DriveWear>>? WearUpdated;

    public IReadOnlyCollection<IExeStats> Live => _agg.Snapshot();

    public void Start()
    {
        if (_started) return;
        _started = true;

        Db.Migrate();
        var now = _clock.UtcNow;
        foreach (var r in Db.Rollups(null, now - TimeSpan.FromHours(24), now))
            _agg.Seed(r.ExePath, r.Minute, r.LogicalRead, r.LogicalWrite);

        _src.Io += e => { if (e.Pid != _ownPid) _agg.Add(e); };
        _src.Started += p =>
        {
            _agg.ProcessStarted(p);
            Actions.OnProcessStarted(p);
        };
        _src.Stopped += _agg.ProcessStopped;
        _src.StateChanged += s => CollectorStateChanged?.Invoke(s, _src.FaultReason);
        Actions.Reapplied += (p, a, r) => ActionReapplied?.Invoke(p, a, r);
        _src.Start();

        if (_opts.RunTimers)
        {
            _timers.Add(new Timer(_ => _ = TickAsync(), null, _opts.TickInterval, _opts.TickInterval));
            _timers.Add(new Timer(_ => Safe(Flush), null, _opts.FlushInterval, _opts.FlushInterval));
            _timers.Add(new Timer(_ => Safe(PollWear), null, TimeSpan.FromSeconds(5), _opts.SmartInterval));
        }
    }

    public async Task TickAsync()
    {
        if (!await _tickGate.WaitAsync(0)) return;
        try
        {
            if (Paused || Rules.Current is not { } rules) return;
            if (!ReferenceEquals(rules, _watchedFor))
            {
                _agg.WatchFolders(rules.Rules.Where(r => r.Enabled && r.Match.Kind == MatchKind.Folder && r.Match.Pattern is not null).Select(r => r.Match.Pattern!));
                _watchedFor = rules;
            }
            var userIdle = _idle.SinceLastInput >= _opts.Idle;
            foreach (var hit in _engine.Evaluate(rules, _agg.Snapshot(), userIdle, _agg.FolderSnapshot()))
            {
                bool ask = ActionPolicy.AsksFirst(hit.EffectiveAction.Kind);
                var results = ask ? [] : await Actions.ApplyAsync(hit);
                var summary = ask ? "Waiting for your OK" : results.Count == 0 ? null
                    : string.Join("; ", results.Select(r => r.R.Ok ? $"pid {r.P.Pid}: done" : $"pid {r.P.Pid}: {r.R.Error}"));
                var record = new AlertRecord(0, hit.At, hit.Rule.Id, hit.Rule.Name, hit.Exe.ExePath, hit.EffectiveAction.Kind, hit.Reason, summary);
                lock (_queueLock) _pendingAlerts.Add(record);
                Alert?.Invoke(new AlertRaised(record, hit, results));
            }
        }
        catch
        {
            // A bad tick must not kill the timer; next tick retries.
        }
        finally { _tickGate.Release(); }
    }

    public Task<IReadOnlyList<(ProcessInfo P, ActionResult R)>> RunActionAsync(string exePath, RuleAction action)
    {
        var procs = _agg.Snapshot().FirstOrDefault(s => string.Equals(s.ExePath, exePath, StringComparison.OrdinalIgnoreCase))?.LiveProcesses ?? [];
        return Actions.ApplyAsync(exePath, procs, action);
    }

    public void PollWear()
    {
        var drives = _wear.ReadAll();
        LastWear = drives;
        var now = _clock.UtcNow;
        lock (_queueLock)
            _pendingWear.AddRange(drives.Where(d => d.TotalWrittenTB is not null).Select(d => new DriveWearSample(now, d.DriveId, d.Model, d.TotalWrittenTB!.Value)));
        WearUpdated?.Invoke(drives);
    }

    public void Flush()
    {
        List<AlertRecord> alerts;
        List<DriveWearSample> wear;
        lock (_queueLock)
        {
            alerts = [.. _pendingAlerts];
            wear = [.. _pendingWear];
            _pendingAlerts.Clear();
            _pendingWear.Clear();
        }
        var rollups = _agg.DrainRollups();
        Db.WriteBatch(rollups, alerts, wear);
        if (ActivityLog is { } log) Safe(() => log.Append(rollups));

        var now = _clock.UtcNow;
        if (_lastPrune is null || now - _lastPrune > TimeSpan.FromDays(1))
        {
            Db.PruneOlderThan(now - TimeSpan.FromDays(_opts.RetentionDays));
            _lastPrune = now;
        }
    }

    private static void Safe(Action a)
    {
        try { a(); } catch { /* retried next period */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var t in _timers) t.Dispose();
        Safe(Actions.ResumeAll);
        _src.Dispose();
        if (_started) Safe(Flush);
    }
}
