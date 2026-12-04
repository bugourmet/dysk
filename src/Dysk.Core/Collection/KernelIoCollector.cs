using System.Collections.Concurrent;
using System.Threading.Channels;
using Dysk.Core.Common;
using Dysk.Core.Rules;

namespace Dysk.Core.Collection;

public sealed record CollectorOptions(int Capacity = 65536, TimeSpan? RetryDelay = null)
{
    public TimeSpan Retry => RetryDelay ?? TimeSpan.FromSeconds(30);
}

/// <summary>
/// Runs an ETW kernel session on its own thread, turns raw callbacks into IoEvents and forwards them through a
/// bounded drop-oldest channel so a slow consumer never blocks ETW. Faults (no admin, session busy, session
/// stopped) are reported and retried every 30 s.
/// </summary>
public sealed class KernelIoCollector : IIoEventSource
{
    private readonly Func<ITraceSession> _factory;
    private readonly IClock _clock;
    private readonly IScheduler _scheduler;
    private readonly Func<int, string?> _resolve;
    private readonly CollectorOptions _options;
    private readonly Channel<object> _channel;
    private readonly ConcurrentDictionary<int, string> _pidExe = new();
    private readonly object _gate = new();
    private readonly Task _consumer;
    private ITraceSession? _session;
    private IDisposable? _retry;
    private long _dropped;
    private bool _disposed;

    public KernelIoCollector(Func<ITraceSession> factory, IClock clock, IScheduler scheduler, Func<int, string?> resolveExe, CollectorOptions options)
    {
        _factory = factory;
        _clock = clock;
        _scheduler = scheduler;
        _resolve = resolveExe;
        _options = options;
        _channel = Channel.CreateBounded<object>(
            new BoundedChannelOptions(options.Capacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
            _ => Interlocked.Increment(ref _dropped));
        _consumer = Task.Factory.StartNew(Consume, TaskCreationOptions.LongRunning);
    }

    public static KernelIoCollector CreateDefault() =>
        new(() => new TraceEventKernelSession(), SystemClock.Instance, TimerScheduler.Instance, ProcessQuery.TryGetImagePath, new CollectorOptions());

    public CollectorState State { get; private set; } = CollectorState.Stopped;
    public string? FaultReason { get; private set; }
    public long DroppedEvents => Interlocked.Read(ref _dropped);

    public event Action<IoEvent>? Io;
    public event Action<ProcessInfo>? Started;
    public event Action<int>? Stopped;
    public event Action<CollectorState>? StateChanged;

    public void Start()
    {
        ITraceSession session;
        lock (_gate)
        {
            if (_disposed || State == CollectorState.Running) return;
            _retry?.Dispose();
            _retry = null;
            try { session = _factory(); }
            catch (Exception e) { FaultLocked(e.Message); return; }
            _session = session;
            SetState(CollectorState.Running, null);
        }

        var thread = new Thread(() => RunSession(session)) { IsBackground = true, Name = "Dysk ETW" };
        thread.Start();
    }

    private void RunSession(ITraceSession session)
    {
        string reason;
        try
        {
            session.Run(new Sink(this));
            reason = "The disk tracing session stopped unexpectedly.";
        }
        catch (Exception e) { reason = e.Message; }

        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(session, _session)) return;
            session.Dispose();
            _session = null;
            FaultLocked(reason);
        }
    }

    private void FaultLocked(string reason)
    {
        SetState(CollectorState.Faulted, reason);
        _retry = _scheduler.Schedule(_options.Retry, Start);
    }

    private void SetState(CollectorState state, string? reason)
    {
        State = state;
        FaultReason = reason;
        StateChanged?.Invoke(state);
    }

    private async Task Consume()
    {
        await foreach (var item in _channel.Reader.ReadAllAsync())
        {
            try
            {
                switch (item)
                {
                    case IoEvent e: Io?.Invoke(e); break;
                    case ProcessInfo p: Started?.Invoke(p); break;
                    case int pid: Stopped?.Invoke(pid); break;
                }
            }
            catch
            {
                // A faulty subscriber must not stop collection.
            }
        }
    }

    private string ExeFor(int pid) => pid switch
    {
        0 => "Idle",
        4 => "System",
        _ => _pidExe.TryGetValue(pid, out var exe) ? exe : _pidExe.GetOrAdd(pid, p => _resolve(p) ?? $"<pid {p}>"),
    };

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _retry?.Dispose();
            _session?.Dispose();
            _session = null;
            if (State != CollectorState.Stopped) SetState(CollectorState.Stopped, null);
        }
        _channel.Writer.TryComplete();
    }

    private sealed class Sink(KernelIoCollector c) : ITraceSink
    {
        public void FileIo(int pid, IoDirection direction, long bytes, string? file, DateTimeOffset at) =>
            c._channel.Writer.TryWrite(new IoEvent(at, pid, c.ExeFor(pid), direction, IoLayer.Logical, bytes, string.IsNullOrEmpty(file) ? null : file, null));

        public void DiskIo(int pid, IoDirection direction, long bytes, int disk, DateTimeOffset at) =>
            c._channel.Writer.TryWrite(new IoEvent(at, pid, c.ExeFor(pid), direction, IoLayer.Physical, bytes, null, disk));

        public void ProcessStart(int pid, string exePath, DateTimeOffset startTime)
        {
            c._pidExe[pid] = exePath;
            c._channel.Writer.TryWrite(new ProcessInfo(pid, exePath, startTime));
        }

        public void ProcessStop(int pid)
        {
            c._channel.Writer.TryWrite(pid);
            c._pidExe.TryRemove(pid, out _);
        }
    }
}
