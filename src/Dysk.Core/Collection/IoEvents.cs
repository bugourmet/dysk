using Dysk.Core.Rules;

namespace Dysk.Core.Collection;

/// <summary>Logical = requested by a process (FileIO, attributable, has file). Physical = reached the disk (DiskIO).</summary>
public enum IoLayer { Logical, Physical }

public sealed record IoEvent(
    DateTimeOffset At,
    int Pid,
    string ExePath,
    IoDirection Direction,
    IoLayer Layer,
    long Bytes,
    string? FilePath,
    int? DiskNumber);

public sealed record ProcessInfo(int Pid, string ExePath, DateTimeOffset StartTime);

/// <summary>Writes into a watched folder (glob on file path). ExePath is the process that wrote the most there.</summary>
public interface IFolderStats : IExeStats
{
    string Pattern { get; }
}

public interface IExeStats
{
    string ExePath { get; }
    IReadOnlyCollection<ProcessInfo> LiveProcesses { get; }

    /// <summary>Average logical MB/s over [now - window, now). Seconds without data count as zero. Window ≤ 1 h.</summary>
    double AverageMBps(IoDirection direction, TimeSpan window, DateTimeOffset now);

    /// <summary>Logical GB over the window (minute resolution). Window ≤ 24 h.</summary>
    double TotalGB(IoDirection direction, TimeSpan window, DateTimeOffset now);

    TimeSpan ObservedFor(DateTimeOffset now);

    /// <summary>Files with most bytes since the last DrainRollups, descending.</summary>
    IReadOnlyList<(string File, long Bytes)> TopFiles(IoDirection direction, int n);
}

/// <summary>TopFiles are by write bytes (spec: wear is about writes).</summary>
public sealed record MinuteRollup(
    DateTimeOffset Minute,
    string ExePath,
    long LogicalRead,
    long LogicalWrite,
    IReadOnlyList<(string File, long Bytes)> TopFiles);
