using Dysk.Core.Collection;
using Dysk.Core.Common;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.Core.Tests.Collection;

internal sealed class FakeScheduler : IScheduler
{
    public List<(TimeSpan Delay, Action Action)> Scheduled { get; } = [];
    public IDisposable Schedule(TimeSpan delay, Action action)
    {
        Scheduled.Add((delay, action));
        return new Noop();
    }
    private sealed class Noop : IDisposable { public void Dispose() { } }
}

internal sealed class FakeSession : ITraceSession
{
    private readonly ManualResetEventSlim _stop = new();
    private readonly TaskCompletionSource<ITraceSink> _sink = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Exception? ThrowOnRun { get; init; }

    public ITraceSink Sink => _sink.Task.Wait(TimeSpan.FromSeconds(5)) ? _sink.Task.Result : throw new TimeoutException("Run not called");

    public void Run(ITraceSink sink)
    {
        if (ThrowOnRun is not null) throw ThrowOnRun;
        _sink.SetResult(sink);
        _stop.Wait();
    }

    public void EndUnexpectedly() => _stop.Set();
    public void Dispose() => _stop.Set();
}

public sealed class KernelIoCollectorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
    private readonly FakeScheduler _scheduler = new();

    private KernelIoCollector Make(Func<ITraceSession> factory, int capacity = 1024) =>
        new(factory, SystemClock.Instance, _scheduler, pid => null, new CollectorOptions(Capacity: capacity));

    private static async Task<T> Await<T>(TaskCompletionSource<T> tcs) =>
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

    [Fact]
    public void Start_when_session_creation_throws_reports_faulted_and_retries()
    {
        int calls = 0;
        var session = new FakeSession();
        using var c = Make(() => ++calls == 1 ? throw new UnauthorizedAccessException("needs admin") : session);
        var states = new List<CollectorState>();
        c.StateChanged += states.Add;

        c.Start();

        Assert.Equal(CollectorState.Faulted, c.State);
        Assert.Contains("needs admin", c.FaultReason);
        var (delay, retry) = Assert.Single(_scheduler.Scheduled);
        Assert.Equal(TimeSpan.FromSeconds(30), delay);

        retry();
        Assert.Equal(CollectorState.Running, c.State);
        Assert.Null(c.FaultReason);
        Assert.Equal([CollectorState.Faulted, CollectorState.Running], states);
    }

    [Fact]
    public void Session_ending_unexpectedly_faults_and_schedules_retry()
    {
        var session = new FakeSession();
        using var c = Make(() => session);
        var faulted = new ManualResetEventSlim();
        c.StateChanged += s => { if (s == CollectorState.Faulted) faulted.Set(); };
        c.Start();
        _ = session.Sink;

        session.EndUnexpectedly();

        Assert.True(faulted.Wait(TimeSpan.FromSeconds(5)));
        Assert.Single(_scheduler.Scheduled);
    }

    [Fact]
    public void Session_Run_throwing_faults_with_reason()
    {
        using var c = Make(() => new FakeSession { ThrowOnRun = new InvalidOperationException("kernel logger busy") });
        var faulted = new ManualResetEventSlim();
        c.StateChanged += s => { if (s == CollectorState.Faulted) faulted.Set(); };
        c.Start();
        Assert.True(faulted.Wait(TimeSpan.FromSeconds(5)));
        Assert.Contains("kernel logger busy", c.FaultReason);
    }

    [Fact]
    public async Task FileIO_write_maps_to_logical_IoEvent_with_file()
    {
        var session = new FakeSession();
        using var c = Make(() => session);
        var got = new TaskCompletionSource<IoEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        c.Io += e => got.TrySetResult(e);
        c.Start();

        session.Sink.ProcessStart(42, @"C:\razer\RzAppEngine.exe", T0);
        session.Sink.FileIo(42, IoDirection.Write, 4096, @"C:\logs\x.log", T0);

        var e = await Await(got);
        Assert.Equal(new IoEvent(T0, 42, @"C:\razer\RzAppEngine.exe", IoDirection.Write, IoLayer.Logical, 4096, @"C:\logs\x.log", null), e);
    }

    [Fact]
    public async Task DiskIO_maps_to_physical_IoEvent_with_disk_number()
    {
        var session = new FakeSession();
        using var c = Make(() => session);
        var got = new TaskCompletionSource<IoEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        c.Io += e => got.TrySetResult(e);
        c.Start();

        session.Sink.DiskIo(4, IoDirection.Read, 65536, 1, T0);

        var e = await Await(got);
        Assert.Equal(IoLayer.Physical, e.Layer);
        Assert.Equal(1, e.DiskNumber);
        Assert.Equal("System", e.ExePath);
        Assert.Equal(65536, e.Bytes);
    }

    [Fact]
    public async Task Unknown_pid_uses_resolver_then_placeholder()
    {
        var session = new FakeSession();
        using var c = new KernelIoCollector(() => session, SystemClock.Instance, _scheduler,
            pid => pid == 7 ? @"C:\resolved.exe" : null, new CollectorOptions());
        var events = new List<IoEvent>();
        var two = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        c.Io += e => { lock (events) { events.Add(e); if (events.Count == 2) two.TrySetResult(true); } };
        c.Start();

        session.Sink.FileIo(7, IoDirection.Write, 1, null, T0);
        session.Sink.FileIo(8, IoDirection.Write, 1, null, T0);

        await Await(two);
        Assert.Equal(@"C:\resolved.exe", events[0].ExePath);
        Assert.Equal("<pid 8>", events[1].ExePath);
    }

    [Fact]
    public async Task Process_start_and_stop_are_forwarded_in_order()
    {
        var session = new FakeSession();
        using var c = Make(() => session);
        var started = new TaskCompletionSource<ProcessInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        c.Started += p => started.TrySetResult(p);
        c.Stopped += p => stopped.TrySetResult(p);
        c.Start();

        session.Sink.ProcessStart(9, @"C:\a.exe", T0);
        session.Sink.ProcessStop(9);

        Assert.Equal(new ProcessInfo(9, @"C:\a.exe", T0), await Await(started));
        Assert.Equal(9, await Await(stopped));
    }

    [Fact]
    public void Overflow_drops_oldest_and_increments_DroppedEvents()
    {
        var session = new FakeSession();
        using var c = Make(() => session, capacity: 10);
        using var gate = new ManualResetEventSlim();
        var entered = new ManualResetEventSlim();
        c.Io += _ => { entered.Set(); gate.Wait(TimeSpan.FromSeconds(5)); };
        c.Start();

        session.Sink.FileIo(1, IoDirection.Write, 1, null, T0);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));   // consumer now blocked
        for (int i = 0; i < 25; i++) session.Sink.FileIo(1, IoDirection.Write, 1, null, T0);

        Assert.Equal(15, c.DroppedEvents);
        gate.Set();
    }

    private const long MB = 1024 * 1024;

    private (KernelIoCollector C, Func<int> Sessions) MakeWithSpill(Func<long> spillBytes)
    {
        int sessions = 0;
        var c = new KernelIoCollector(() => { sessions++; return new FakeSession(); }, SystemClock.Instance, _scheduler, pid => null,
            new CollectorOptions(SpillBytes: spillBytes));
        return (c, () => sessions);
    }

    private Action NextSpillCheck()
    {
        var check = _scheduler.Scheduled.Last(x => x.Delay == TimeSpan.FromSeconds(10));
        _scheduler.Scheduled.Remove(check);
        return check.Action;
    }

    [Fact]
    public void Spill_file_growing_fast_restarts_session()
    {
        long size = 5 * MB;
        var (c, sessions) = MakeWithSpill(() => size);
        using var _ = c;
        long restarts = 0;
        c.SpillRestarted += () => restarts++;
        c.Start();

        NextSpillCheck()();               // baseline
        Assert.Equal(1, sessions());
        size += 40 * MB;
        NextSpillCheck()();               // grew 40 MB in one interval

        Assert.Equal(2, sessions());
        Assert.Equal(1, c.SpillRestarts);
        Assert.Equal(1, restarts);
        Assert.Equal(CollectorState.Running, c.State);
    }

    [Fact]
    public void Small_or_no_spill_growth_keeps_session()
    {
        long size = 0;
        var (c, sessions) = MakeWithSpill(() => size);
        using var _ = c;
        c.Start();
        NextSpillCheck()();
        size += 4 * MB;
        NextSpillCheck()();
        NextSpillCheck()();
        Assert.Equal(1, sessions());
        Assert.Equal(0, c.SpillRestarts);
    }

    [Fact]
    public void No_spill_probe_means_no_spill_checks()
    {
        using var c = Make(() => new FakeSession());
        c.Start();
        Assert.DoesNotContain(_scheduler.Scheduled, x => x.Delay == TimeSpan.FromSeconds(10));
    }
}
