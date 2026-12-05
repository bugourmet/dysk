using Dysk.App.Pages;
using Dysk.Core.Collection;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.App.Tests.Pages;

internal sealed class StubStats(string exe, double rate, double gb, double readGb = 0) : IExeStats
{
    public string ExePath => exe;
    public IReadOnlyCollection<ProcessInfo> LiveProcesses { get; } = [new(1, exe, DateTimeOffset.UnixEpoch)];
    public double AverageMBps(IoDirection d, TimeSpan w, DateTimeOffset now) => d == IoDirection.Write ? rate : rate / 2;
    public double TotalGB(IoDirection d, TimeSpan w, DateTimeOffset now) => d == IoDirection.Write ? gb : readGb;
    public TimeSpan ObservedFor(DateTimeOffset now) => TimeSpan.FromHours(1);
    public IReadOnlyList<(string File, long Bytes)> TopFiles(IoDirection d, int n) => [];
}

public sealed class DashboardViewModelTests
{
    private static DashboardViewModel Make(params IExeStats[] stats) =>
        new(() => stats, () => DateTimeOffset.UnixEpoch, () => 0);

    [Fact]
    public void Dashboard_sorts_by_today_write_desc_by_default()
    {
        var vm = Make(new StubStats(@"C:\a.exe", 9, 1), new StubStats(@"C:\b.exe", 1, 5), new StubStats(@"C:\c.exe", 0, 3));
        vm.Refresh();
        Assert.Equal(["b.exe", "c.exe", "a.exe"], vm.Rows.Select(r => r.Name));
    }

    [Fact]
    public void Sort_by_rate_reorders()
    {
        var vm = Make(new StubStats(@"C:\a.exe", 9, 1), new StubStats(@"C:\b.exe", 1, 5));
        vm.SortBy = DashboardSort.WriteRate;
        vm.Refresh();
        Assert.Equal("a.exe", vm.Rows[0].Name);
    }

    [Fact]
    public void Rows_compute_projection_and_hide_idle_noise()
    {
        var vm = Make(new StubStats(@"C:\a.exe", 0, 10), new StubStats(@"C:\idle.exe", 0, 0));
        vm.Refresh();
        var row = Assert.Single(vm.Rows);
        Assert.Equal(3.65, row.ProjectedTBPerYear, 6);
    }

    [Fact]
    public void Physical_history_keeps_last_600_samples()
    {
        var vm = Make();
        for (int i = 0; i < 700; i++) vm.Refresh();
        Assert.Equal(600, vm.DiskHistory.Count);
    }

    [Fact]
    public void Rows_mark_critical_processes()
    {
        var vm = Make(new StubStats(@"C:\Windows\System32\csrss.exe", 1, 1));
        vm.Refresh();
        Assert.True(vm.Rows[0].IsCritical);
    }

    [Fact]
    public void App_that_only_read_in_last_24h_stays_listed()
    {
        var vm = Make(new StubStats(Path.Combine("C:", "apps", "reader.exe"), 0, 0, readGb: 2));
        vm.Refresh();
        Assert.Equal("reader.exe", Assert.Single(vm.Rows).Name);
    }

    [Fact]
    public void History_length_follows_chart_span_and_refresh_interval()
    {
        var vm = Make();
        vm.SampleInterval = TimeSpan.FromSeconds(2);
        vm.ChartSpan = TimeSpan.FromMinutes(1);
        for (int i = 0; i < 100; i++) vm.Refresh();
        Assert.Equal(30, vm.DiskHistory.Count);
    }

    [Fact]
    public void Shrinking_chart_span_trims_history_immediately()
    {
        var vm = Make();
        for (int i = 0; i < 100; i++) vm.Refresh();
        vm.ChartSpan = TimeSpan.FromSeconds(20);
        Assert.Equal(20, vm.DiskHistory.Count);
    }
}
