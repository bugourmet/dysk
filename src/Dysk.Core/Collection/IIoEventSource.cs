using Dysk.Core.Rules;

namespace Dysk.Core.Collection;

public enum CollectorState { Stopped, Running, Faulted }

public interface IIoEventSource : IDisposable
{
    CollectorState State { get; }
    string? FaultReason { get; }
    long DroppedEvents { get; }

    /// <summary>Raised on a dedicated consumer thread, in order. Handlers must be fast.</summary>
    event Action<IoEvent>? Io;
    event Action<ProcessInfo>? Started;
    event Action<int>? Stopped;
    event Action<CollectorState>? StateChanged;

    void Start();
}

/// <summary>Raw callbacks from a trace session, on the session's thread.</summary>
public interface ITraceSink
{
    void FileIo(int pid, IoDirection direction, long bytes, string? file, DateTimeOffset at);
    void DiskIo(int pid, IoDirection direction, long bytes, int disk, DateTimeOffset at);
    void ProcessStart(int pid, string exePath, DateTimeOffset startTime);
    void ProcessStop(int pid);
}

/// <summary>Thin seam over an ETW session. Run blocks until Dispose or failure.</summary>
public interface ITraceSession : IDisposable
{
    void Run(ITraceSink sink);
}
