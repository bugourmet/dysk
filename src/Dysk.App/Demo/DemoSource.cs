using Dysk.Core.Collection;
using Dysk.Core.Rules;

namespace Dysk.App.Demo;

/// <summary>Fake event source for demo mode: replays DemoData.Apps at their rates with a bit of jitter. No ETW, no admin.</summary>
public sealed class DemoSource : IIoEventSource
{
    private const double MB = 1024 * 1024;
    private readonly Random _rng = new(42);
    private Timer? _timer;
    private DateTimeOffset _last;

    public CollectorState State { get; private set; } = CollectorState.Running;
    public string? FaultReason => null;
    public long DroppedEvents => 0;

    public event Action<IoEvent>? Io;
    public event Action<ProcessInfo>? Started;
    public event Action<int>? Stopped;
    public event Action<CollectorState>? StateChanged;

    public void Start()
    {
        _last = DateTimeOffset.UtcNow;
        Announce(_last);
        StateChanged?.Invoke(State);
        _timer = new Timer(_ =>
        {
            var now = DateTimeOffset.UtcNow;
            Emit(now, now - _last);
            _last = now;
        }, null, 250, 250);
    }

    public void Announce(DateTimeOffset now)
    {
        foreach (var a in DemoData.Apps) Started?.Invoke(new ProcessInfo(a.Pid, a.Exe, now.AddHours(-3)));
    }

    public void Emit(DateTimeOffset now, TimeSpan span)
    {
        double s = span.TotalSeconds;
        foreach (var a in DemoData.Apps)
        {
            double j = 0.6 + _rng.NextDouble() * 0.8;
            long w = (long)(a.WriteMBps * j * s * MB), r = (long)(a.ReadMBps * j * s * MB);
            int disk = a.File.StartsWith("D:") ? 1 : 0;
            if (w > 0)
            {
                Io?.Invoke(new IoEvent(now, a.Pid, a.Exe, IoDirection.Write, IoLayer.Logical, w, a.File, null));
                Io?.Invoke(new IoEvent(now, a.Pid, a.Exe, IoDirection.Write, IoLayer.Physical, w, null, disk));
            }
            if (r > 0)
            {
                Io?.Invoke(new IoEvent(now, a.Pid, a.Exe, IoDirection.Read, IoLayer.Logical, r, a.File, null));
                Io?.Invoke(new IoEvent(now, a.Pid, a.Exe, IoDirection.Read, IoLayer.Physical, r / 3, null, disk));
            }
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        State = CollectorState.Stopped;
        _ = Stopped; // unused: demo processes never exit
    }
}
