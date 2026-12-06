using Dysk.Tests.Support;
using Dysk.Core.Actions;
using Dysk.Core.Collection;
using Dysk.Core.Common;
using Dysk.Core.Rules;
using Dysk.Core.Smart;
using Dysk.Core.Storage;
using Dysk.Core.Tests.Actions;
using Dysk.Core.Tests.Collection;
using Xunit;

namespace Dysk.Core.Tests;

internal sealed class FakeSource : IIoEventSource
{
    public CollectorState State { get; private set; }
    public string? FaultReason { get; private set; }
    public long DroppedEvents => 0;
    public event Action<IoEvent>? Io;
    public event Action<ProcessInfo>? Started;
    public event Action<int>? Stopped;
    public event Action<CollectorState>? StateChanged;
    public bool StartCalled { get; private set; }
    public void Start() { StartCalled = true; State = CollectorState.Running; StateChanged?.Invoke(State); }
    public void Emit(IoEvent e) => Io?.Invoke(e);
    public void EmitStart(ProcessInfo p) => Started?.Invoke(p);
    public void EmitStop(int pid) => Stopped?.Invoke(pid);
    public void Fault(string reason) { State = CollectorState.Faulted; FaultReason = reason; StateChanged?.Invoke(State); }
    public void Dispose() { }
}

internal sealed class FakeIdle : IIdleProvider
{
    public TimeSpan SinceLastInput { get; set; }
}

internal sealed class FakeWear : IDriveWearReader
{
    public List<DriveWear> Drives { get; } = [new("disk0", "Test SSD", true, 12.5, null)];
    public IReadOnlyList<DriveWear> ReadAll() => Drives;
}

public sealed class DyskMonitorTests : IDisposable
{
    private const long GB = 1024L * 1024 * 1024;
    private const string Hog = @"C:\hog\hog.exe";
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 10, 0, 30, TimeSpan.Zero);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dysk-mon-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new(T0);
    private readonly FakeSource _src = new();
    private readonly FakeIdle _idle = new();
    private readonly FakeActions _native = new();
    private readonly IoAggregator _agg;
    private readonly RuleStore _rules;
    private readonly DyskDb _db;
    private readonly DyskMonitor _mon;

    public DyskMonitorTests()
    {
        Directory.CreateDirectory(_dir);
        _agg = new IoAggregator(_clock);
        _rules = new RuleStore(Path.Combine(_dir, "rules.json"));
        _db = new DyskDb(Path.Combine(_dir, "dysk.db"));
        _mon = new DyskMonitor(_src, _agg, new RuleEngine(_clock), _rules, new ActionCoordinator(_native, _ => DateTimeOffset.UnixEpoch),
            _db, new FakeWear(), _idle, _clock, new MonitorOptions(RunTimers: false));
    }

    public void Dispose()
    {
        _mon.Dispose();
        _db.Dispose();
        TempDir.Delete(_dir);
    }

    private static Rule GbRule(double gb, ActionKind action = ActionKind.Alert) =>
        new("gb", "Over " + gb, true, new RuleMatch(MatchKind.Any, null), new RuleCondition(IoDirection.Write, null, null, gb, false), new RuleAction(action), TimeSpan.FromHours(1));

    private void WriteGb(double gb, int pid = 50, string exe = Hog) =>
        _src.Emit(new IoEvent(_clock.UtcNow, pid, exe, IoDirection.Write, IoLayer.Logical, (long)(gb * GB), @"C:\log", null));

    [Fact]
    public async Task Hit_raises_Alert_event_and_persists_on_next_flush()
    {
        _rules.Save(new RuleSet(PresetKind.Custom, [GbRule(1)]));
        _mon.Start();
        AlertRaised? raised = null;
        _mon.Alert += a => raised = a;

        WriteGb(2);
        await _mon.TickAsync();

        Assert.NotNull(raised);
        Assert.Equal(Hog, raised!.Record.ExePath);
        Assert.Contains("2 GB", raised.Record.Reason);
        Assert.Empty(_db.Alerts(10));

        _mon.Flush();
        Assert.Equal("gb", Assert.Single(_db.Alerts(10)).RuleId);
    }

    [Fact]
    public async Task Hit_with_action_runs_it_and_records_result()
    {
        _rules.Save(new RuleSet(PresetKind.Custom, [GbRule(1, ActionKind.LowerIoPriority)]));
        _mon.Start();
        _src.EmitStart(new ProcessInfo(50, Hog, DateTimeOffset.UnixEpoch));
        AlertRaised? raised = null;
        _mon.Alert += a => raised = a;

        WriteGb(2);
        await _mon.TickAsync();

        Assert.Equal(["lower:50"], _native.Calls);
        Assert.True(Assert.Single(raised!.Results).Item2.Ok);
    }

    [Fact]
    public async Task Nothing_written_to_db_between_flushes()
    {
        _rules.Save(new RuleSet(PresetKind.Custom, [GbRule(1)]));
        _mon.Start();
        WriteGb(2);
        _clock.Advance(TimeSpan.FromMinutes(2));
        await _mon.TickAsync();
        Assert.Empty(_db.Rollups(null, T0.AddHours(-1), T0.AddHours(1)));
        Assert.Empty(_db.Alerts(10));

        _mon.Flush();
        Assert.Single(_db.Rollups(null, T0.AddHours(-1), T0.AddHours(1)));
    }

    [Fact]
    public void Start_seeds_24h_totals_from_db()
    {
        _db.Migrate();
        _db.WriteBatch([new MinuteRollup(T0.AddHours(-2), Hog, 0, 3 * GB, []), new MinuteRollup(T0.AddHours(-30), Hog, 0, 50 * GB, [])], [], []);
        _mon.Start();
        var stats = _agg.Snapshot().Single(s => s.ExePath == Hog);
        Assert.InRange(stats.TotalGB(IoDirection.Write, TimeSpan.FromHours(24), _clock.UtcNow), 2.99, 3.01);
        Assert.True(_src.StartCalled);
    }

    [Fact]
    public async Task Own_pid_events_ignored()
    {
        _rules.Save(new RuleSet(PresetKind.Custom, [GbRule(1)]));
        _mon.Start();
        var hits = 0;
        _mon.Alert += _ => hits++;
        WriteGb(5, pid: Environment.ProcessId, exe: @"C:\dysk\Dysk.exe");
        await _mon.TickAsync();
        Assert.Equal(0, hits);
        Assert.DoesNotContain(_agg.Snapshot(), s => s.ExePath == @"C:\dysk\Dysk.exe");
    }

    [Fact]
    public async Task Rules_Changed_takes_effect_next_tick()
    {
        _rules.Save(new RuleSet(PresetKind.Custom, [GbRule(10)]));
        _mon.Start();
        var hits = 0;
        _mon.Alert += _ => hits++;
        WriteGb(2);
        await _mon.TickAsync();
        Assert.Equal(0, hits);

        _rules.Save(new RuleSet(PresetKind.Custom, [GbRule(1)]));
        await _mon.TickAsync();
        Assert.Equal(1, hits);
    }

    [Fact]
    public async Task Paused_monitor_does_not_evaluate_rules()
    {
        _rules.Save(new RuleSet(PresetKind.Custom, [GbRule(1)]));
        _mon.Start();
        _mon.Paused = true;
        var hits = 0;
        _mon.Alert += _ => hits++;
        WriteGb(2);
        await _mon.TickAsync();
        Assert.Equal(0, hits);
    }

    [Fact]
    public async Task Idle_threshold_passed_to_engine()
    {
        var idleRule = new Rule("idle", "idle", true, new RuleMatch(MatchKind.Any, null), new RuleCondition(IoDirection.Write, null, null, 1, true), new RuleAction(ActionKind.Alert), TimeSpan.FromHours(1));
        _rules.Save(new RuleSet(PresetKind.Custom, [idleRule]));
        _mon.Start();
        var hits = 0;
        _mon.Alert += _ => hits++;
        WriteGb(2);
        _idle.SinceLastInput = TimeSpan.FromMinutes(4);
        await _mon.TickAsync();
        Assert.Equal(0, hits);
        _idle.SinceLastInput = TimeSpan.FromMinutes(5);
        await _mon.TickAsync();
        Assert.Equal(1, hits);
    }

    [Fact]
    public void SmartPoll_updates_LastWear_and_persists_on_flush()
    {
        _mon.Start();
        _mon.PollWear();
        Assert.Equal(12.5, Assert.Single(_mon.LastWear).TotalWrittenTB);
        _mon.Flush();
        Assert.Single(_db.Wear("disk0", T0.AddHours(-1)));
    }

    [Fact]
    public void Collector_state_changes_are_forwarded()
    {
        _mon.Start();
        (CollectorState, string?)? seen = null;
        _mon.CollectorStateChanged += (s, r) => seen = (s, r);
        _src.Fault("needs admin");
        Assert.Equal((CollectorState.Faulted, "needs admin"), seen);
    }

    [Fact]
    public void Flush_prunes_rows_older_than_retention()
    {
        _db.Migrate();
        _db.WriteBatch([new MinuteRollup(T0.AddDays(-100), Hog, 1, 1, [])], [], []);
        _mon.Start();
        _mon.Flush();
        Assert.Empty(_db.Rollups(Hog, T0.AddDays(-101), T0));
    }

    [Fact]
    public void Flush_appends_rollups_to_activity_log_only_when_enabled()
    {
        _mon.Start();
        WriteGb(0.01);
        _clock.Advance(TimeSpan.FromMinutes(2));
        _mon.Flush();
        var logDir = Path.Combine(_dir, "activity");
        Assert.False(Directory.Exists(logDir));

        _mon.ActivityLog = new ActivityLog(logDir);
        WriteGb(0.01);
        _clock.Advance(TimeSpan.FromMinutes(2));
        _mon.Flush();
        var file = Assert.Single(Directory.GetFiles(logDir));
        Assert.Contains("hog.exe", File.ReadAllText(file));
    }

    [Fact]
    public async Task Folder_rule_alerts_on_writes_into_watched_folder()
    {
        const string amd = @"*\AMD\MmdDumps\*";
        _rules.Save(new RuleSet(PresetKind.Custom, [new Rule("amd", "AMD driver dumps", true, new RuleMatch(MatchKind.Folder, amd),
            new RuleCondition(IoDirection.Write, null, null, 1, false), new RuleAction(ActionKind.Alert), TimeSpan.FromHours(1))]));
        _mon.Start();
        await _mon.TickAsync(); // picks up the watched folder
        AlertRaised? raised = null;
        _mon.Alert += a => raised = a;

        _src.Emit(new IoEvent(_clock.UtcNow, 4, "System", IoDirection.Write, IoLayer.Logical, 2 * GB, @"C:\Windows\System32\AMD\MmdDumps\R-gpu-0.log", null));
        await _mon.TickAsync();

        Assert.NotNull(raised);
        Assert.Equal("System", raised!.Record.ExePath);
        Assert.Contains(@"C:\Windows\System32\AMD\MmdDumps", raised.Record.Reason);
        Assert.Empty(raised.Results);
    }

    [Theory]
    [InlineData(ActionKind.Kill)]
    [InlineData(ActionKind.Suspend)]
    public async Task Kill_or_suspend_rule_asks_first_instead_of_acting(ActionKind action)
    {
        _rules.Save(new RuleSet(PresetKind.Custom, [GbRule(1, action) with { Match = new RuleMatch(MatchKind.Name, "hog.exe") }]));
        _mon.Start();
        _src.EmitStart(new ProcessInfo(50, Hog, DateTimeOffset.UnixEpoch));
        AlertRaised? raised = null;
        _mon.Alert += a => raised = a;

        WriteGb(2);
        await _mon.TickAsync();

        Assert.Empty(_native.Calls);
        Assert.True(raised!.NeedsConfirmation);
        Assert.Empty(raised.Results);
        Assert.Equal("Waiting for your OK", raised.Record.Result);
    }

    [Fact]
    public async Task Dispose_resumes_apps_left_suspended()
    {
        _mon.Start();
        _src.EmitStart(new ProcessInfo(50, Hog, DateTimeOffset.UnixEpoch));
        WriteGb(0.1);
        await _mon.RunActionAsync(Hog, new RuleAction(ActionKind.Suspend));

        _mon.Dispose();

        Assert.Equal(["suspend:50", "resume:50"], _native.Calls);
    }
}
