using Dysk.Core.Common;
using Dysk.Core.Rules;

namespace Dysk.Core.Collection;

/// <summary>
/// In-memory per-exe I/O accounting. 1 s buckets for the last hour (rates), 1 min buckets for 24 h (totals).
/// Thread-safe: one lock guards all state, including reads through IExeStats.
/// </summary>
public sealed class IoAggregator(IClock clock)
{
    public const double BytesPerMB = 1024d * 1024;
    public const double BytesPerGB = 1024d * 1024 * 1024;
    private const int SecondSlots = 3600;
    private const int MinuteSlots = 1440;
    private static readonly TimeSpan EvictAfter = TimeSpan.FromHours(24);

    private readonly object _lock = new();
    private readonly Dictionary<string, ExeState> _exes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, ProcessInfo> _pids = new();
    private readonly Dictionary<int, Ring> _disks = new();
    private readonly Dictionary<string, FolderState> _folders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Sets the folder globs (on file path) whose writes are counted separately, e.g. *\AMD\MmdDumps\*.</summary>
    public void WatchFolders(IEnumerable<string> patterns)
    {
        var wanted = patterns.ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            foreach (var gone in _folders.Keys.Where(k => !wanted.Contains(k)).ToList()) _folders.Remove(gone);
            foreach (var p in wanted.Where(p => !_folders.ContainsKey(p))) _folders[p] = new FolderState(p);
        }
    }

    /// <summary>Watched folders that saw any I/O.</summary>
    public IReadOnlyCollection<IFolderStats> FolderSnapshot()
    {
        lock (_lock)
            return _folders.Values.Where(f => f.State.FirstSeen is not null).Select(f => (IFolderStats)new FolderView(this, f)).ToList();
    }

    public void Add(IoEvent e)
    {
        if (e.Bytes <= 0) return;
        long sec = e.At.ToUnixTimeSeconds();
        lock (_lock)
        {
            if (e.Layer == IoLayer.Physical)
            {
                int disk = e.DiskNumber ?? -1;
                if (!_disks.TryGetValue(disk, out var ring)) _disks[disk] = ring = new Ring(SecondSlots);
                ring.Add(sec, e.Direction, e.Bytes);
                return;
            }

            var x = Get(e.ExePath, e.At);
            x.Seconds.Add(sec, e.Direction, e.Bytes);
            x.Minutes.Add(sec / 60, e.Direction, e.Bytes);
            x.LastActivity = Max(x.LastActivity, e.At);

            long minute = sec / 60;
            if (!x.Pending.TryGetValue(minute, out var acc)) x.Pending[minute] = acc = new MinuteAcc();
            if (e.Direction == IoDirection.Write) acc.Write += e.Bytes; else acc.Read += e.Bytes;
            if (e.FilePath is { } f)
            {
                var files = e.Direction == IoDirection.Write ? acc.WriteFiles : acc.ReadFiles;
                files[f] = files.GetValueOrDefault(f) + e.Bytes;
                if (_folders.Count > 0) AddToFolders(e, f, sec);
            }
        }
    }

    private void AddToFolders(IoEvent e, string file, long sec)
    {
        foreach (var folder in _folders.Values)
        {
            if (folder.Literal is { } lit && !file.Contains(lit, StringComparison.OrdinalIgnoreCase)) continue;
            if (!folder.Regex.IsMatch(file)) continue;

            var x = folder.State;
            x.FirstSeen ??= e.At;
            x.LastActivity = Max(x.LastActivity, e.At);
            x.Seconds.Add(sec, e.Direction, e.Bytes);
            x.Minutes.Add(sec / 60, e.Direction, e.Bytes);
            long minute = sec / 60;
            if (!x.Pending.TryGetValue(minute, out var acc))
            {
                x.Pending[minute] = acc = new MinuteAcc();
                foreach (var old in x.Pending.Keys.Where(m => m < minute - 60).ToList()) x.Pending.Remove(old); // top files: last hour
            }
            var files = e.Direction == IoDirection.Write ? acc.WriteFiles : acc.ReadFiles;
            files[file] = files.GetValueOrDefault(file) + e.Bytes;
            if (e.Direction == IoDirection.Write) folder.Writers[e.ExePath] = folder.Writers.GetValueOrDefault(e.ExePath) + e.Bytes;
        }
    }

    public void ProcessStarted(ProcessInfo p)
    {
        lock (_lock)
        {
            if (_pids.Remove(p.Pid, out var old)) Find(old.ExePath)?.Live.Remove(old.Pid);
            _pids[p.Pid] = p;
            var x = Get(p.ExePath, clock.UtcNow, observe: false);
            x.Live[p.Pid] = p;
        }
    }

    public void ProcessStopped(int pid)
    {
        lock (_lock)
        {
            if (!_pids.Remove(pid, out var p)) return;
            if (Find(p.ExePath) is { } x)
            {
                x.Live.Remove(pid);
                x.LastActivity = Max(x.LastActivity, clock.UtcNow);
            }
        }
    }

    public ProcessInfo? GetProcess(int pid)
    {
        lock (_lock) return _pids.GetValueOrDefault(pid);
    }

    public IReadOnlyCollection<IExeStats> Snapshot()
    {
        var now = clock.UtcNow;
        lock (_lock)
        {
            var dead = _exes.Where(kv => kv.Value.Live.Count == 0 && now - kv.Value.LastActivity > EvictAfter)
                            .Select(kv => kv.Key).ToList();
            foreach (var k in dead) _exes.Remove(k);
            return _exes.Values.Select(x => (IExeStats)new Stats(this, x)).ToList();
        }
    }

    public double PhysicalMBps(int diskNumber, IoDirection direction, TimeSpan window)
    {
        lock (_lock)
        {
            if (!_disks.TryGetValue(diskNumber, out var ring)) return 0;
            return ring.SumRange(clock.UtcNow.ToUnixTimeSeconds(), (long)window.TotalSeconds, direction) / BytesPerMB / window.TotalSeconds;
        }
    }

    public IReadOnlyCollection<int> PhysicalDisks()
    {
        lock (_lock) return _disks.Keys.ToList();
    }

    public void Seed(string exePath, DateTimeOffset minute, long readBytes, long writeBytes)
    {
        lock (_lock)
        {
            var x = Get(exePath, minute);
            long m = minute.ToUnixTimeSeconds() / 60;
            x.Minutes.Add(m, IoDirection.Read, readBytes);
            x.Minutes.Add(m, IoDirection.Write, writeBytes);
            x.LastActivity = Max(x.LastActivity, minute);
        }
    }

    public IReadOnlyList<MinuteRollup> DrainRollups()
    {
        long current = clock.UtcNow.ToUnixTimeSeconds() / 60;
        var result = new List<MinuteRollup>();
        lock (_lock)
        {
            foreach (var x in _exes.Values)
            {
                foreach (var m in x.Pending.Keys.Where(m => m < current).Order().ToList())
                {
                    var acc = x.Pending[m];
                    x.Pending.Remove(m);
                    result.Add(new MinuteRollup(DateTimeOffset.FromUnixTimeSeconds(m * 60), x.ExePath, acc.Read, acc.Write, Top(acc.WriteFiles, 10)));
                }
            }
        }
        return result;
    }

    private static IReadOnlyList<(string, long)> Top(Dictionary<string, long> files, int n) =>
        files.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(n).Select(kv => (kv.Key, kv.Value)).ToList();

    private ExeState Get(string exePath, DateTimeOffset at, bool observe = true)
    {
        if (!_exes.TryGetValue(exePath, out var x))
        {
            _exes[exePath] = x = new ExeState(exePath) { FirstSeen = observe ? at : null, LastActivity = at };
        }
        else if (observe && (x.FirstSeen is null || at < x.FirstSeen)) x.FirstSeen = at;
        return x;
    }

    private ExeState? Find(string exePath) => _exes.GetValueOrDefault(exePath);

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private sealed class ExeState(string exePath)
    {
        public string ExePath { get; } = exePath;
        public Ring Seconds { get; } = new(SecondSlots);
        public Ring Minutes { get; } = new(MinuteSlots);
        public Dictionary<int, ProcessInfo> Live { get; } = new();
        public Dictionary<long, MinuteAcc> Pending { get; } = new();
        public DateTimeOffset? FirstSeen { get; set; }
        public DateTimeOffset LastActivity { get; set; }
    }

    private sealed class FolderState(string pattern)
    {
        public string Pattern { get; } = pattern;
        public System.Text.RegularExpressions.Regex Regex { get; } = Glob.ToRegex(pattern);
        public string? Literal { get; } = Glob.LongestLiteral(pattern);
        public ExeState State { get; } = new(pattern);
        public Dictionary<string, long> Writers { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class FolderView(IoAggregator owner, FolderState f) : IFolderStats
    {
        private readonly Stats _stats = new(owner, f.State);
        public string Pattern => f.Pattern;

        public string ExePath
        {
            get { lock (owner._lock) return f.Writers.Count == 0 ? "System" : f.Writers.MaxBy(kv => kv.Value).Key; }
        }

        public IReadOnlyCollection<ProcessInfo> LiveProcesses
        {
            get { var exe = ExePath; lock (owner._lock) return owner.Find(exe)?.Live.Values.ToList() ?? []; }
        }

        public double AverageMBps(IoDirection d, TimeSpan w, DateTimeOffset now) => _stats.AverageMBps(d, w, now);
        public double TotalGB(IoDirection d, TimeSpan w, DateTimeOffset now) => _stats.TotalGB(d, w, now);
        public TimeSpan ObservedFor(DateTimeOffset now) => _stats.ObservedFor(now);
        public IReadOnlyList<(string File, long Bytes)> TopFiles(IoDirection d, int n) => _stats.TopFiles(d, n);
    }

    private sealed class MinuteAcc
    {
        public long Read, Write;
        public Dictionary<string, long> WriteFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, long> ReadFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Fixed ring of buckets indexed by absolute unit (second or minute); stale slots detected by stored index.</summary>
    private sealed class Ring(int size)
    {
        private readonly long[] _index = Enumerable.Repeat(long.MinValue, size).ToArray();
        private readonly long[] _read = new long[size];
        private readonly long[] _write = new long[size];

        public void Add(long unit, IoDirection d, long bytes)
        {
            int i = (int)(((unit % size) + size) % size);
            if (_index[i] != unit) { _index[i] = unit; _read[i] = 0; _write[i] = 0; }
            if (d == IoDirection.Write) _write[i] += bytes; else _read[i] += bytes;
        }

        /// <summary>Sum of units in [end - count, end).</summary>
        public long SumRange(long end, long count, IoDirection d)
        {
            count = Math.Min(count, size);
            long sum = 0;
            var arr = d == IoDirection.Write ? _write : _read;
            for (long u = end - count; u < end; u++)
            {
                int i = (int)(((u % size) + size) % size);
                if (_index[i] == u) sum += arr[i];
            }
            return sum;
        }
    }

    private sealed class Stats(IoAggregator owner, ExeState x) : IExeStats
    {
        public string ExePath => x.ExePath;

        public IReadOnlyCollection<ProcessInfo> LiveProcesses
        {
            get { lock (owner._lock) return x.Live.Values.ToList(); }
        }

        public double AverageMBps(IoDirection direction, TimeSpan window, DateTimeOffset now)
        {
            if (window <= TimeSpan.Zero) return 0;
            lock (owner._lock)
                return x.Seconds.SumRange(now.ToUnixTimeSeconds(), (long)window.TotalSeconds, direction) / BytesPerMB / window.TotalSeconds;
        }

        public double TotalGB(IoDirection direction, TimeSpan window, DateTimeOffset now)
        {
            // Minutes whose end is after the window start: [floor((now - window)/60) + 1 .. current minute].
            long nowSec = now.ToUnixTimeSeconds();
            long first = (long)Math.Floor((nowSec - window.TotalSeconds) / 60) + 1;
            long endExclusive = nowSec / 60 + 1;
            lock (owner._lock)
                return x.Minutes.SumRange(endExclusive, endExclusive - first, direction) / BytesPerGB;
        }

        public TimeSpan ObservedFor(DateTimeOffset now)
        {
            lock (owner._lock) return x.FirstSeen is { } f && now > f ? now - f : TimeSpan.Zero;
        }

        public IReadOnlyList<(string File, long Bytes)> TopFiles(IoDirection direction, int n)
        {
            lock (owner._lock)
            {
                var merged = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                foreach (var acc in x.Pending.Values)
                    foreach (var (f, b) in direction == IoDirection.Write ? acc.WriteFiles : acc.ReadFiles)
                        merged[f] = merged.GetValueOrDefault(f) + b;
                return Top(merged, n);
            }
        }
    }
}
