using Dysk.App.Pages;
using Dysk.Core.Collection;
using Xunit;

namespace Dysk.App.Tests.Pages;

public sealed class ProcessDetailViewModelTests
{
    private const long MB = 1024 * 1024;
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
    private readonly List<MinuteRollup> _rows = [];
    private (DateTimeOffset From, DateTimeOffset To)? _asked;

    private ProcessDetailViewModel Make() => new(@"C:\hog.exe",
        (exe, f, t) => { _asked = (f, t); return _rows; },
        (exe, f, t, n) => [(@"C:\log.txt", 5 * MB)],
        () => Now);

    [Fact]
    public void One_hour_range_has_60_minute_buckets()
    {
        _rows.Add(new(Now.AddMinutes(-60), @"C:\hog.exe", 0, 3 * MB, []));
        _rows.Add(new(Now.AddMinutes(-30), @"C:\hog.exe", 0, 7 * MB, []));
        var vm = Make();
        vm.Range = DetailRange.Hour;
        vm.Load();
        Assert.Equal(60, vm.WritePoints.Count);
        Assert.Equal(3, vm.WritePoints[0], 6);
        Assert.Equal(7, vm.WritePoints[30], 6);
        Assert.Equal(10 * MB, vm.TotalWriteBytes);
        Assert.Equal((Now.AddHours(-1), Now), _asked);
    }

    [Fact]
    public void Thirty_day_range_uses_6h_buckets()
    {
        _rows.Add(new(Now.AddHours(-13), @"C:\hog.exe", 0, 1 * MB, []));
        var vm = Make();
        vm.Range = DetailRange.Month;
        vm.Load();
        Assert.Equal(120, vm.WritePoints.Count);
        Assert.Equal(1, vm.WritePoints[117], 6);
    }

    [Fact]
    public void Load_fills_top_files()
    {
        var vm = Make();
        vm.Load();
        var f = Assert.Single(vm.TopFiles);
        Assert.Equal(@"C:\log.txt", f.File);
        Assert.Equal("5 MB", f.Size);
    }

    [Fact]
    public void Default_range_is_24h()
    {
        Assert.Equal(DetailRange.Day, Make().Range);
    }
}
