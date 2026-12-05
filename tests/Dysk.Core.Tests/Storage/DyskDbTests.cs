using Dysk.Tests.Support;
using Dysk.Core.Collection;
using Dysk.Core.Rules;
using Dysk.Core.Storage;
using Xunit;

namespace Dysk.Core.Tests.Storage;

public sealed class DyskDbTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dysk-db-" + Guid.NewGuid().ToString("N"));
    private readonly DyskDb _db;

    public DyskDbTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new DyskDb(Path.Combine(_dir, "dysk.db"));
        _db.Migrate();
    }

    public void Dispose()
    {
        _db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TempDir.Delete(_dir);
    }

    private static MinuteRollup Roll(DateTimeOffset m, string exe, long r, long w, params (string, long)[] files) => new(m, exe, r, w, files);

    [Fact]
    public void WriteBatch_then_Rollups_roundtrip()
    {
        _db.WriteBatch([Roll(T0, @"C:\a.exe", 1, 2), Roll(T0.AddMinutes(1), @"C:\a.exe", 3, 4), Roll(T0, @"C:\b.exe", 5, 6)], [], []);

        var a = _db.Rollups(@"C:\A.EXE", T0, T0.AddHours(1));
        Assert.Equal([(T0, 1L, 2L), (T0.AddMinutes(1), 3L, 4L)], a.Select(x => (x.Minute, x.LogicalRead, x.LogicalWrite)));
        Assert.All(a, x => Assert.Equal(@"C:\a.exe", x.ExePath));
        Assert.Equal(3, _db.Rollups(null, T0, T0.AddHours(1)).Count);
    }

    [Fact]
    public void Same_minute_written_twice_is_summed()
    {
        _db.WriteBatch([Roll(T0, @"C:\a.exe", 1, 2)], [], []);
        _db.WriteBatch([Roll(T0, @"C:\a.exe", 10, 20)], [], []);
        var r = Assert.Single(_db.Rollups(@"C:\a.exe", T0, T0.AddMinutes(1)));
        Assert.Equal((11L, 22L), (r.LogicalRead, r.LogicalWrite));
    }

    [Fact]
    public void Rollups_range_is_from_inclusive_to_exclusive()
    {
        _db.WriteBatch([Roll(T0, "x", 1, 1), Roll(T0.AddMinutes(1), "x", 1, 1)], [], []);
        Assert.Single(_db.Rollups("x", T0, T0.AddMinutes(1)));
    }

    [Fact]
    public void Hour_files_keeps_top10_by_bytes()
    {
        var files = Enumerable.Range(0, 8).Select(i => ($"f{i}", (long)(i + 1))).ToArray();
        var more = Enumerable.Range(8, 6).Select(i => ($"f{i}", (long)(i + 1))).ToArray();
        _db.WriteBatch([Roll(T0, "x", 0, 1, files)], [], []);
        _db.WriteBatch([Roll(T0.AddMinutes(5), "x", 0, 1, more), Roll(T0.AddMinutes(6), "x", 0, 1, ("f0", 100L))], [], []);

        var top = _db.TopFiles("x", T0, T0.AddHours(1), 20);
        Assert.Equal(10, top.Count);
        Assert.Equal(("f0", 101L), top[0]);
        Assert.Equal("f13", top[1].File);
        Assert.DoesNotContain(top, t => t.File == "f1");
    }

    [Fact]
    public void Totals_sums_over_range()
    {
        _db.WriteBatch([Roll(T0, "a", 1, 10), Roll(T0.AddMinutes(30), "a", 2, 20), Roll(T0, "b", 0, 5), Roll(T0.AddHours(3), "a", 100, 100)], [], []);
        var totals = _db.Totals(T0, T0.AddHours(1)).OrderBy(t => t.ExePath).ToList();
        Assert.Equal([("a", 3L, 30L), ("b", 0L, 5L)], totals);
    }

    [Fact]
    public void Alerts_roundtrip_newest_first_with_limit()
    {
        var a1 = new AlertRecord(0, T0, "r1", "Rule 1", @"C:\a.exe", ActionKind.Alert, "wrote a lot", null);
        var a2 = a1 with { At = T0.AddMinutes(1), RuleId = "r2", Action = ActionKind.Kill, Result = "Access denied" };
        _db.WriteBatch([], [a1, a2], []);
        var got = _db.Alerts(1);
        var only = Assert.Single(got);
        Assert.Equal(a2 with { Id = only.Id }, only);
        Assert.True(only.Id > 0);
    }

    [Fact]
    public void Wear_roundtrip()
    {
        var w = new DriveWearSample(T0, "disk0", "Samsung 990", 12.5);
        _db.WriteBatch([], [], [w, w with { At = T0.AddHours(1), TotalWrittenTB = 12.6 }]);
        Assert.Equal([12.5, 12.6], _db.Wear("disk0", T0).Select(x => x.TotalWrittenTB));
        Assert.Empty(_db.Wear("disk1", T0));
    }

    [Fact]
    public void Prune_removes_rows_older_than_cutoff_only()
    {
        _db.WriteBatch([Roll(T0, "a", 1, 1, ("f", 1L)), Roll(T0.AddDays(2), "a", 1, 1, ("g", 1L))],
            [new AlertRecord(0, T0, "r", "r", "a", ActionKind.Alert, "x", null)],
            [new DriveWearSample(T0, "d", "m", 1)]);
        _db.PruneOlderThan(T0.AddDays(1));
        Assert.Single(_db.Rollups("a", T0, T0.AddDays(3)));
        Assert.Equal("g", Assert.Single(_db.TopFiles("a", T0, T0.AddDays(3), 10)).File);
        Assert.Empty(_db.Alerts(10));
        Assert.Empty(_db.Wear("d", T0));
    }

    [Fact]
    public void Migrate_is_idempotent()
    {
        _db.WriteBatch([Roll(T0, "a", 1, 1)], [], []);
        _db.Migrate();
        using var again = new DyskDb(Path.Combine(_dir, "dysk.db"));
        again.Migrate();
        Assert.Single(again.Rollups("a", T0, T0.AddMinutes(1)));
    }

    [Fact]
    public void Uses_wal_journal()
    {
        Assert.Equal("wal", _db.JournalMode());
    }
}
