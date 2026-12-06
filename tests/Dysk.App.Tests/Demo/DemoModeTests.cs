using Dysk.App.Demo;
using Dysk.Core.Collection;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.App.Tests.Demo;

public sealed class DemoModeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 30, TimeSpan.Zero);

    [Fact]
    public void Demo_source_emits_process_starts_then_logical_and_physical_io()
    {
        using var src = new DemoSource();
        var started = new List<ProcessInfo>();
        var io = new List<IoEvent>();
        src.Started += started.Add;
        src.Io += io.Add;

        src.Announce(Now);
        src.Emit(Now, TimeSpan.FromSeconds(1));

        Assert.Equal(CollectorState.Running, src.State);
        Assert.Equal(DemoData.Apps.Count, started.Count);
        Assert.Contains(io, e => e.Layer == IoLayer.Physical);
        Assert.Contains(io, e => e.ExePath.EndsWith("RzAppEngine.exe") && e.Direction == IoDirection.Write && e.FilePath is not null);
        Assert.Contains(io, e => e.ExePath == "System" && e.FilePath!.Contains(@"\AMD\MmdDumps\"));
    }

    [Fact]
    public void Demo_history_covers_24h_and_alerts_use_shipped_rule_ids()
    {
        var rollups = DemoData.History(Now);
        Assert.True(rollups.Min(r => r.Minute) <= Now.AddHours(-23));
        Assert.All(rollups, r => Assert.True(r.Minute < Now));

        var ids = PresetFactory.Build(PresetKind.Balanced).Rules.Select(r => r.Id).ToHashSet();
        Assert.All(DemoData.Alerts(Now), a => Assert.Contains(a.RuleId, ids));
    }

    [Fact]
    public void Demo_data_contains_no_real_user_paths()
    {
        var paths = DemoData.Apps.SelectMany(a => new[] { a.Exe, a.File });
        Assert.All(paths, p => Assert.DoesNotContain(Environment.UserName, p, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Fresh_data_dir_does_not_crash_when_old_demo_files_are_in_use()
    {
        var first = DemoMode.FreshDataDir();
        Directory.CreateDirectory(first);
        using (new FileStream(Path.Combine(first, "dysk.db"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            var second = DemoMode.FreshDataDir();
            Assert.False(File.Exists(Path.Combine(second, "dysk.db")));
        }
    }
}
