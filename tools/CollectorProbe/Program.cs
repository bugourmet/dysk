// CollectorProbe: elevated console that prints top writers every 5 s. Manual check for the ETW collector.
// Usage: CollectorProbe [--seconds N] | --smart
using System.Globalization;
using Dysk.Core.Collection;
using Dysk.Core.Common;
using Dysk.Core.Rules;

if (args.Length == 1 && args[0] == "--smart")
{
    foreach (var d in new Dysk.Core.Smart.DriveWearReader().ReadAll())
        Console.WriteLine($"{d.DriveId}  {d.Model}  nvme={d.IsNvme}  written={(d.TotalWrittenTB is { } tb ? tb.ToString("0.000", CultureInfo.InvariantCulture) + " TB" : "-")}  {d.Unavailable}");
    return;
}

int seconds = args.Length == 2 && args[0] == "--seconds" ? int.Parse(args[1]) : 60;
var agg = new IoAggregator(SystemClock.Instance);
const string Session = "Dysk-Probe"; // own name: never stops a running Dysk's session
using var collector = KernelIoCollector.CreateDefault(Session);
collector.SpillRestarted += () => Console.WriteLine("!! ETW was spilling to disk; session restarted");
collector.Io += agg.Add;
collector.Started += agg.ProcessStarted;
collector.Stopped += agg.ProcessStopped;
collector.StateChanged += s => Console.WriteLine($"collector: {s} {collector.FaultReason}");
collector.Start();

var window = TimeSpan.FromSeconds(5);
for (int t = 0; t < seconds; t += 5)
{
    Thread.Sleep(window);
    var now = SystemClock.Instance.UtcNow;
    Console.WriteLine($"--- {DateTime.Now:T}  dropped={collector.DroppedEvents}  spill={F(TraceEventKernelSession.SpillFileBytes(Session) / 1048576.0)} MB  restarts={collector.SpillRestarts}");
    foreach (var d in agg.PhysicalDisks())
        Console.WriteLine($"  disk {d}: physical write {F(agg.PhysicalMBps(d, IoDirection.Write, window))} MB/s, read {F(agg.PhysicalMBps(d, IoDirection.Read, window))} MB/s");
    foreach (var s in agg.Snapshot().OrderByDescending(s => s.AverageMBps(IoDirection.Write, window, now)).Take(10))
    {
        var top = s.TopFiles(IoDirection.Write, 1).FirstOrDefault();
        Console.WriteLine($"  {F(s.AverageMBps(IoDirection.Write, window, now)),8} MB/s w  {F(s.AverageMBps(IoDirection.Read, window, now)),8} MB/s r  {s.ExePath}  {top.File}");
    }
    agg.DrainRollups();
}

static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
