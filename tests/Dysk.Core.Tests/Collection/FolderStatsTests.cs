using Dysk.Core.Collection;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.Core.Tests.Collection;

public sealed class FolderStatsTests
{
    private const long MB = 1024 * 1024;
    private const string Amd = @"*\AMD\MmdDumps\*";
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 2, 0, 0, TimeSpan.Zero);
    private readonly FakeClock _clock = new(T0);
    private readonly IoAggregator _agg;

    public FolderStatsTests() => _agg = new IoAggregator(_clock);

    private void Write(string exe, string file, long bytes) =>
        _agg.Add(new IoEvent(_clock.UtcNow, 4, exe, IoDirection.Write, IoLayer.Logical, bytes, file, null));

    [Fact]
    public void Writes_into_watched_folder_are_counted_and_credited_to_top_writer()
    {
        _agg.WatchFolders([Amd]);
        Write("System", @"C:\Windows\System32\AMD\MmdDumps\R-gpu-0.log", 8 * MB);
        Write(@"C:\x\other.exe", @"C:\Windows\System32\amd\mmddumps\b.log", 2 * MB);
        Write("System", @"C:\Users\me\elsewhere.log", 50 * MB);

        var f = Assert.Single(_agg.FolderSnapshot());
        Assert.Equal(Amd, f.Pattern);
        Assert.Equal("System", f.ExePath);
        Assert.Equal(10.0 / 1024, f.TotalGB(IoDirection.Write, TimeSpan.FromHours(24), _clock.UtcNow), 9);
        Assert.Equal(@"C:\Windows\System32\AMD\MmdDumps\R-gpu-0.log", f.TopFiles(IoDirection.Write, 1)[0].File);
    }

    [Fact]
    public void Unwatched_writes_and_events_without_file_are_ignored()
    {
        _agg.WatchFolders([Amd]);
        Write("System", @"C:\Windows\Temp\a.log", MB);
        _agg.Add(new IoEvent(_clock.UtcNow, 4, "System", IoDirection.Write, IoLayer.Logical, MB, null, null));
        Assert.Empty(_agg.FolderSnapshot());
    }

    [Fact]
    public void Watching_a_new_set_drops_folders_no_longer_watched()
    {
        _agg.WatchFolders([Amd]);
        Write("System", @"C:\Windows\System32\AMD\MmdDumps\a.log", MB);
        _agg.WatchFolders([]);
        Assert.Empty(_agg.FolderSnapshot());
    }

    [Fact]
    public void Folder_stats_do_not_appear_as_apps()
    {
        _agg.WatchFolders([Amd]);
        Write("System", @"C:\Windows\System32\AMD\MmdDumps\a.log", MB);
        Assert.Equal(["System"], _agg.Snapshot().Select(s => s.ExePath));
    }
}
