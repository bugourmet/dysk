// CollectorProbe: elevated console that prints top writers every 5 s. Manual check for the ETW collector.
// Usage: CollectorProbe [--seconds N]
using System.Globalization;
using Dysk.Core.Collection;
using Dysk.Core.Common;
using Dysk.Core.Rules;

int seconds = args.Length == 2 && args[0] == "--seconds" ? int.Parse(args[1]) : 60;
var agg = new IoAggregator(SystemClock.Instance);
using var collector = KernelIoCollector.CreateDefault();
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
    Console.WriteLine($"--- {DateTime.Now:T}  dropped={collector.DroppedEvents}");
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
