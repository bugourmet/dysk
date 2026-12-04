using Dysk.Core.Collection;
using Dysk.Core.Rules;
using Microsoft.Data.Sqlite;

namespace Dysk.Core.Storage;

public sealed record AlertRecord(long Id, DateTimeOffset At, string RuleId, string RuleName, string ExePath, ActionKind Action, string Reason, string? Result);

public sealed record DriveWearSample(DateTimeOffset At, string DriveId, string Model, double TotalWrittenTB);

/// <summary>SQLite history store. One connection, WAL, all writes in WriteBatch transactions (called every 60 s).</summary>
public sealed class DyskDb : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly object _lock = new();

    public DyskDb(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _conn.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;");
    }

    public void Migrate()
    {
        using var s = typeof(DyskDb).Assembly.GetManifestResourceStream("Dysk.Core.Schema.sql")!;
        lock (_lock) Exec(new StreamReader(s).ReadToEnd());
    }

    public string JournalMode()
    {
        lock (_lock) return (string)Cmd("PRAGMA journal_mode;").ExecuteScalar()!;
    }

    public void WriteBatch(IReadOnlyList<MinuteRollup> rollups, IReadOnlyList<AlertRecord> alerts, IReadOnlyList<DriveWearSample> wear)
    {
        if (rollups.Count == 0 && alerts.Count == 0 && wear.Count == 0) return;
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            var exeIds = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var touchedHours = new HashSet<(long Hour, long Exe)>();

            foreach (var r in rollups)
            {
                if (!exeIds.TryGetValue(r.ExePath, out var exeId)) exeIds[r.ExePath] = exeId = ExeId(r.ExePath, tx);
                long minute = r.Minute.ToUnixTimeSeconds();
                Cmd("INSERT INTO minute_io(minute, exe_id, lr, lw) VALUES($m,$e,$r,$w) ON CONFLICT(minute, exe_id) DO UPDATE SET lr = lr + $r, lw = lw + $w;", tx,
                    ("$m", minute), ("$e", exeId), ("$r", r.LogicalRead), ("$w", r.LogicalWrite)).ExecuteNonQuery();

                long hour = minute - minute % 3600;
                foreach (var (file, bytes) in r.TopFiles)
                {
                    Cmd("INSERT INTO hour_files(hour, exe_id, file, bytes) VALUES($h,$e,$f,$b) ON CONFLICT(hour, exe_id, file) DO UPDATE SET bytes = bytes + $b;", tx,
                        ("$h", hour), ("$e", exeId), ("$f", file), ("$b", bytes)).ExecuteNonQuery();
                    touchedHours.Add((hour, exeId));
                }
            }

            foreach (var (hour, exeId) in touchedHours)
                Cmd("""
                    DELETE FROM hour_files WHERE hour = $h AND exe_id = $e AND file NOT IN
                      (SELECT file FROM hour_files WHERE hour = $h AND exe_id = $e ORDER BY bytes DESC, file LIMIT 10);
                    """, tx, ("$h", hour), ("$e", exeId)).ExecuteNonQuery();

            foreach (var a in alerts)
                Cmd("INSERT INTO alert(at, rule_id, rule_name, exe_path, action, reason, result) VALUES($at,$ri,$rn,$x,$a,$re,$res);", tx,
                    ("$at", a.At.ToUnixTimeMilliseconds()), ("$ri", a.RuleId), ("$rn", a.RuleName), ("$x", a.ExePath),
                    ("$a", a.Action.ToString()), ("$re", a.Reason), ("$res", a.Result)).ExecuteNonQuery();

            foreach (var w in wear)
                Cmd("INSERT INTO drive_wear(at, drive_id, model, tb) VALUES($at,$d,$m,$tb);", tx,
                    ("$at", w.At.ToUnixTimeSeconds()), ("$d", w.DriveId), ("$m", w.Model), ("$tb", w.TotalWrittenTB)).ExecuteNonQuery();

            tx.Commit();
        }
    }

    /// <summary>Minute rollups in [from, to). TopFiles is empty here; use TopFiles().</summary>
    public IReadOnlyList<MinuteRollup> Rollups(string? exePath, DateTimeOffset from, DateTimeOffset to)
    {
        lock (_lock)
        {
            using var r = Cmd($"""
                SELECT m.minute, e.path, m.lr, m.lw FROM minute_io m JOIN exe e ON e.id = m.exe_id
                WHERE m.minute >= $f AND m.minute < $t {(exePath is null ? "" : "AND e.path = $p")}
                ORDER BY m.minute, e.path;
                """, null, ("$f", from.ToUnixTimeSeconds()), ("$t", to.ToUnixTimeSeconds()), ("$p", exePath)).ExecuteReader();
            var list = new List<MinuteRollup>();
            while (r.Read())
                list.Add(new MinuteRollup(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)), r.GetString(1), r.GetInt64(2), r.GetInt64(3), []));
            return list;
        }
    }

    public IReadOnlyList<(string File, long Bytes)> TopFiles(string exePath, DateTimeOffset from, DateTimeOffset to, int n)
    {
        lock (_lock)
        {
            using var r = Cmd("""
                SELECT f.file, SUM(f.bytes) b FROM hour_files f JOIN exe e ON e.id = f.exe_id
                WHERE e.path = $p AND f.hour >= $f AND f.hour < $t GROUP BY f.file ORDER BY b DESC, f.file LIMIT $n;
                """, null, ("$p", exePath), ("$f", from.ToUnixTimeSeconds() - from.ToUnixTimeSeconds() % 3600), ("$t", to.ToUnixTimeSeconds()), ("$n", n)).ExecuteReader();
            var list = new List<(string, long)>();
            while (r.Read()) list.Add((r.GetString(0), r.GetInt64(1)));
            return list;
        }
    }

    public IReadOnlyList<(string ExePath, long Read, long Write)> Totals(DateTimeOffset from, DateTimeOffset to)
    {
        lock (_lock)
        {
            using var r = Cmd("""
                SELECT e.path, SUM(m.lr), SUM(m.lw) FROM minute_io m JOIN exe e ON e.id = m.exe_id
                WHERE m.minute >= $f AND m.minute < $t GROUP BY e.path;
                """, null, ("$f", from.ToUnixTimeSeconds()), ("$t", to.ToUnixTimeSeconds())).ExecuteReader();
            var list = new List<(string, long, long)>();
            while (r.Read()) list.Add((r.GetString(0), r.GetInt64(1), r.GetInt64(2)));
            return list;
        }
    }

    public IReadOnlyList<AlertRecord> Alerts(int limit)
    {
        lock (_lock)
        {
            using var r = Cmd("SELECT id, at, rule_id, rule_name, exe_path, action, reason, result FROM alert ORDER BY at DESC, id DESC LIMIT $n;", null, ("$n", limit)).ExecuteReader();
            var list = new List<AlertRecord>();
            while (r.Read())
                list.Add(new AlertRecord(r.GetInt64(0), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)), r.GetString(2), r.GetString(3),
                    r.GetString(4), Enum.Parse<ActionKind>(r.GetString(5)), r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7)));
            return list;
        }
    }

    public IReadOnlyList<DriveWearSample> Wear(string driveId, DateTimeOffset from)
    {
        lock (_lock)
        {
            using var r = Cmd("SELECT at, drive_id, model, tb FROM drive_wear WHERE drive_id = $d AND at >= $f ORDER BY at;", null,
                ("$d", driveId), ("$f", from.ToUnixTimeSeconds())).ExecuteReader();
            var list = new List<DriveWearSample>();
            while (r.Read()) list.Add(new DriveWearSample(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)), r.GetString(1), r.GetString(2), r.GetDouble(3)));
            return list;
        }
    }

    public void PruneOlderThan(DateTimeOffset cutoff)
    {
        long s = cutoff.ToUnixTimeSeconds();
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            Cmd("DELETE FROM minute_io WHERE minute < $c;", tx, ("$c", s)).ExecuteNonQuery();
            Cmd("DELETE FROM hour_files WHERE hour < $c;", tx, ("$c", s - s % 3600)).ExecuteNonQuery();
            Cmd("DELETE FROM alert WHERE at < $c;", tx, ("$c", cutoff.ToUnixTimeMilliseconds())).ExecuteNonQuery();
            Cmd("DELETE FROM drive_wear WHERE at < $c;", tx, ("$c", s)).ExecuteNonQuery();
            tx.Commit();
        }
    }

    private long ExeId(string path, SqliteTransaction tx)
    {
        Cmd("INSERT INTO exe(path) VALUES($p) ON CONFLICT(path) DO NOTHING;", tx, ("$p", path)).ExecuteNonQuery();
        return (long)Cmd("SELECT id FROM exe WHERE path = $p;", tx, ("$p", path)).ExecuteScalar()!;
    }

    private void Exec(string sql) => Cmd(sql).ExecuteNonQuery();

    private SqliteCommand Cmd(string sql, SqliteTransaction? tx = null, params (string Name, object? Value)[] ps)
    {
        var c = _conn.CreateCommand();
        c.CommandText = sql;
        c.Transaction = tx;
        foreach (var (n, v) in ps) c.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return c;
    }

    public void Dispose()
    {
        lock (_lock) _conn.Dispose();
    }
}
