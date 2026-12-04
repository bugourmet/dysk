using Dysk.Core.Collection;
using Dysk.Core.Common;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.Core.Tests.Collection;

public sealed class FakeClock(DateTimeOffset start) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = start;
    public void Advance(TimeSpan by) => UtcNow += by;
}

public sealed class IoAggregatorTests
{
    private const long MB = 1024 * 1024;
    private const string Hog = @"C:\Tools\hog.exe";
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
    private readonly FakeClock _clock = new(T0);
    private readonly IoAggregator _agg;

    public IoAggregatorTests() => _agg = new IoAggregator(_clock);

    private void Write(long bytes, int pid = 100, string exe = Hog, string? file = @"C:\log.txt") =>
        _agg.Add(new IoEvent(_clock.UtcNow, pid, exe, IoDirection.Write, IoLayer.Logical, bytes, file, null));

    private IExeStats Stats(string exe = Hog) => _agg.Snapshot().Single(s => s.ExePath == exe);

    [Fact]
    public void AverageMBps_over_window_divides_bytes_by_window_seconds()
    {
        for (int i = 0; i < 300; i++) { Write(5 * MB); _clock.Advance(TimeSpan.FromSeconds(1)); }
        var avg = Stats().AverageMBps(IoDirection.Write, TimeSpan.FromMinutes(5), _clock.UtcNow);
        Assert.InRange(avg, 4.99, 5.01);
    }

    [Fact]
    public void AverageMBps_counts_missing_seconds_as_zero()
    {
        for (int i = 0; i < 60; i++) { Write(10 * MB); _clock.Advance(TimeSpan.FromSeconds(1)); }
        var avg = Stats().AverageMBps(IoDirection.Write, TimeSpan.FromMinutes(2), _clock.UtcNow);
        Assert.InRange(avg, 4.99, 5.01);
    }

    [Fact]
    public void Physical_events_do_not_count_toward_exe_rates()
    {
        _agg.Add(new IoEvent(_clock.UtcNow, 100, Hog, IoDirection.Write, IoLayer.Physical, 50 * MB, null, 0));
        Write(1 * MB);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.InRange(Stats().AverageMBps(IoDirection.Write, TimeSpan.FromSeconds(10), _clock.UtcNow), 0.099, 0.101);
        Assert.InRange(_agg.PhysicalMBps(0, IoDirection.Write, TimeSpan.FromSeconds(10)), 4.99, 5.01);
    }

    [Fact]
    public void TotalGB_24h_includes_seeded_minutes_and_live_events()
    {
        _agg.Seed(Hog, T0.AddHours(-2), readBytes: 0, writeBytes: 3L * 1024 * MB);
        Write(1024 * MB);
        Assert.InRange(Stats().TotalGB(IoDirection.Write, TimeSpan.FromHours(24), _clock.UtcNow), 3.99, 4.01);
    }

    [Fact]
    public void Two_pids_same_exe_aggregate_together()
    {
        Write(1 * MB, pid: 1);
        Write(1 * MB, pid: 2, exe: Hog.ToUpperInvariant());
        Assert.Single(_agg.Snapshot());
        Assert.InRange(Stats().TotalGB(IoDirection.Write, TimeSpan.FromHours(1), _clock.UtcNow) * 1024, 1.99, 2.01);
    }

    [Fact]
    public void Events_older_than_24h_drop_out()
    {
        Write(1024 * MB);
        _agg.ProcessStarted(new ProcessInfo(100, Hog, T0));
        _clock.Advance(TimeSpan.FromHours(23));
        Assert.InRange(Stats().TotalGB(IoDirection.Write, TimeSpan.FromHours(24), _clock.UtcNow), 0.99, 1.01);
        _clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));
        Assert.Equal(0, Stats().TotalGB(IoDirection.Write, TimeSpan.FromHours(24), _clock.UtcNow));
    }

    [Fact]
    public void Read_and_write_tracked_separately()
    {
        _agg.Add(new IoEvent(_clock.UtcNow, 100, Hog, IoDirection.Read, IoLayer.Logical, 2 * MB, null, null));
        Write(1 * MB);
        _clock.Advance(TimeSpan.FromSeconds(1));
        var s = Stats();
        Assert.InRange(s.AverageMBps(IoDirection.Read, TimeSpan.FromSeconds(1), _clock.UtcNow), 1.99, 2.01);
        Assert.InRange(s.AverageMBps(IoDirection.Write, TimeSpan.FromSeconds(1), _clock.UtcNow), 0.99, 1.01);
    }

    [Fact]
    public void ObservedFor_counts_from_first_event_or_seed()
    {
        Write(1);
        _clock.Advance(TimeSpan.FromMinutes(7));
        Assert.Equal(TimeSpan.FromMinutes(7), Stats().ObservedFor(_clock.UtcNow));

        _agg.Seed(@"C:\other.exe", T0.AddHours(-1), 0, 1);
        Assert.Equal(TimeSpan.FromMinutes(67), Stats(@"C:\other.exe").ObservedFor(_clock.UtcNow));
    }

    [Fact]
    public void LiveProcesses_follow_start_and_stop()
    {
        _agg.ProcessStarted(new ProcessInfo(1, Hog, T0));
        _agg.ProcessStarted(new ProcessInfo(2, Hog, T0));
        _agg.ProcessStopped(1);
        Assert.Equal([2], Stats().LiveProcesses.Select(p => p.Pid));
    }

    [Fact]
    public void DrainRollups_returns_each_completed_minute_once_with_top10_files()
    {
        for (int f = 0; f < 12; f++) Write((f + 1) * MB, file: $@"C:\f{f}.log");
        _agg.Add(new IoEvent(_clock.UtcNow, 100, Hog, IoDirection.Read, IoLayer.Logical, 7, @"C:\r.dat", null));

        Assert.Empty(_agg.DrainRollups()); // minute still open

        _clock.Advance(TimeSpan.FromMinutes(1));
        var rollups = _agg.DrainRollups();
        var r = Assert.Single(rollups);
        Assert.Equal(T0, r.Minute);
        Assert.Equal(Hog, r.ExePath);
        Assert.Equal(78 * MB, r.LogicalWrite);
        Assert.Equal(7, r.LogicalRead);
        Assert.Equal(10, r.TopFiles.Count);
        Assert.Equal(@"C:\f11.log", r.TopFiles[0].File);
        Assert.DoesNotContain(r.TopFiles, x => x.File == @"C:\f0.log");

        Assert.Empty(_agg.DrainRollups());
    }

    [Fact]
    public void TopFiles_since_last_drain_sorted_by_bytes()
    {
        Write(1 * MB, file: "a");
        Write(3 * MB, file: "b");
        Write(1 * MB, file: "a");
        var top = Stats().TopFiles(IoDirection.Write, 5);
        Assert.Equal([("b", 3 * MB), ("a", 2 * MB)], top);
    }

    [Fact]
    public void Idle_exe_evicted_after_24h_without_live_process()
    {
        Write(1);
        _agg.ProcessStarted(new ProcessInfo(5, @"C:\alive.exe", T0));
        _clock.Advance(TimeSpan.FromHours(25));
        var snap = _agg.Snapshot();
        Assert.DoesNotContain(snap, s => s.ExePath == Hog);
        Assert.Contains(snap, s => s.ExePath == @"C:\alive.exe");
    }

    [Fact]
    public void Live_exe_with_no_io_appears_in_snapshot()
    {
        _agg.ProcessStarted(new ProcessInfo(5, @"C:\quiet.exe", T0));
        Assert.Equal(0, Stats(@"C:\quiet.exe").AverageMBps(IoDirection.Write, TimeSpan.FromMinutes(1), _clock.UtcNow));
    }
}
