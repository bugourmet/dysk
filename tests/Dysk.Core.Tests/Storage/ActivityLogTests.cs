using Dysk.Core.Collection;
using Dysk.Core.Storage;
using Xunit;

namespace Dysk.Core.Tests.Storage;

public sealed class ActivityLogTests : IDisposable
{
    private const long MB = 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dysk-act-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static MinuteRollup R(DateTimeOffset minute, string exe, long read, long write, params (string, long)[] files) =>
        new(minute, exe, read, write, files);

    [Fact]
    public void Writes_header_once_and_one_row_per_rollup_in_daily_file()
    {
        var log = new ActivityLog(_dir);
        var t = new DateTimeOffset(2026, 12, 5, 9, 30, 0, TimeSpan.Zero);
        log.Append([R(t, @"C:\a\a.exe", 2 * MB, 3 * MB, (@"C:\a\log.txt", 3 * MB))]);
        log.Append([R(t.AddMinutes(1), @"C:\b\b.exe", 0, MB)]);

        var lines = File.ReadAllLines(Path.Combine(_dir, "activity-2026-12-05.csv"));
        Assert.Equal("minute_utc,app,path,read_mb,write_mb,top_file", lines[0]);
        Assert.Equal(@"2026-12-05T09:30:00Z,a.exe,C:\a\a.exe,2.00,3.00,C:\a\log.txt", lines[1]);
        Assert.Equal(@"2026-12-05T09:31:00Z,b.exe,C:\b\b.exe,0.00,1.00,", lines[2]);
        Assert.Equal(3, lines.Length);
    }

    [Fact]
    public void Fields_with_commas_or_quotes_are_quoted()
    {
        var log = new ActivityLog(_dir);
        var t = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
        log.Append([R(t, @"C:\x, y\q""z.exe", 0, MB)]);
        var row = File.ReadAllLines(Path.Combine(_dir, "activity-2026-12-05.csv"))[1];
        Assert.Equal(@"2026-12-05T00:00:00Z,""q""""z.exe"",""C:\x, y\q""""z.exe"",0.00,1.00,", row);
    }

    [Fact]
    public void Rollups_are_split_by_utc_day()
    {
        var log = new ActivityLog(_dir);
        var t = new DateTimeOffset(2026, 12, 5, 23, 59, 0, TimeSpan.Zero);
        log.Append([R(t, @"C:\a.exe", 0, MB), R(t.AddMinutes(1), @"C:\a.exe", 0, MB)]);
        Assert.True(File.Exists(Path.Combine(_dir, "activity-2026-12-05.csv")));
        Assert.True(File.Exists(Path.Combine(_dir, "activity-2026-12-06.csv")));
    }
}
