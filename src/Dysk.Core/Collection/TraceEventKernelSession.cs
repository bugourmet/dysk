using Dysk.Core.Common;
using Dysk.Core.Rules;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;

namespace Dysk.Core.Collection;

/// <summary>
/// Real kernel ETW session (needs admin). FileIO read/write → logical, attributed to the requesting process with file name.
/// DiskIO → physical (often attributed to System for lazy-writer flushes). Process start/stop + rundown for existing processes.
/// Not unit-tested: exercised manually via tools/CollectorProbe.
/// </summary>
public sealed class TraceEventKernelSession : ITraceSession
{
    public const string DefaultName = "Dysk-Kernel";
    private readonly string _name;
    private TraceEventSession? _session;

    /// <param name="name">Session name; the probe tool uses its own so it never stops the app's session.</param>
    public TraceEventKernelSession(string name = DefaultName)
    {
        _name = name;
        if (TraceEventSession.IsElevated() != true)
            throw new UnauthorizedAccessException("Dysk needs to run as administrator to read disk activity.");
    }

    public void Run(ITraceSink sink)
    {
        using var s = new TraceEventSession(_name) { StopOnDispose = true };
        _session = s;
        s.EnableKernelProvider(
            KernelTraceEventParser.Keywords.Process |
            KernelTraceEventParser.Keywords.DiskIO |
            KernelTraceEventParser.Keywords.FileIOInit |   // read/write requests (+ create, for file names)
            KernelTraceEventParser.Keywords.DiskFileIO);   // file name rundown; low volume. No FileIO: completion events double the volume and aren't used.

        var k = s.Source.Kernel;
        void Started(ProcessTraceData d)
        {
            var info = ProcessQuery.TryGet(d.ProcessID, d.ImageFileName);
            sink.ProcessStart(d.ProcessID, info?.ExePath ?? d.ImageFileName, info?.StartTime ?? new DateTimeOffset(d.TimeStamp));
        }
        k.ProcessStart += Started;
        k.ProcessDCStart += Started;
        k.ProcessStop += d => sink.ProcessStop(d.ProcessID);
        k.FileIORead += d => sink.FileIo(d.ProcessID, IoDirection.Read, d.IoSize, d.FileName, new DateTimeOffset(d.TimeStamp));
        k.FileIOWrite += d => sink.FileIo(d.ProcessID, IoDirection.Write, d.IoSize, d.FileName, new DateTimeOffset(d.TimeStamp));
        k.DiskIORead += d => sink.DiskIo(d.ProcessID, IoDirection.Read, d.TransferSize, d.DiskNumber, new DateTimeOffset(d.TimeStamp));
        k.DiskIOWrite += d => sink.DiskIo(d.ProcessID, IoDirection.Write, d.TransferSize, d.DiskNumber, new DateTimeOffset(d.TimeStamp));

        s.Source.Process();
    }

    public void Dispose() => _session?.Dispose();

    /// <summary>Size of %windir%\System32\LogFiles\WMI\RtBackup\EtwRT&lt;name&gt;.etl, 0 if absent.</summary>
    public static long SpillFileBytes(string name)
    {
        try
        {
            var f = new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "LogFiles", "WMI", "RtBackup", $"EtwRT{name}.etl"));
            return f.Exists ? f.Length : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }
}
