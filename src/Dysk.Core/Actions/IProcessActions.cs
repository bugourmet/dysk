using Dysk.Core.Collection;

namespace Dysk.Core.Actions;

public sealed record ActionResult(bool Ok, string? Error)
{
    public static readonly ActionResult Success = new(true, null);
    public static ActionResult Failed(string error) => new(false, error);
}

/// <summary>Windows I/O priority levels (ProcessIoPriority).</summary>
public enum IoPriority { VeryLow = 0, Low = 1, Normal = 2, High = 3, Critical = 4 }

/// <summary>Native process operations. Every call verifies pid + start time first, so a reused PID is never touched.</summary>
public interface IProcessActions
{
    ActionResult LowerIoPriority(ProcessInfo p);
    ActionResult RestoreIoPriority(ProcessInfo p);
    ActionResult CapRate(ProcessInfo p, double mbps);
    ActionResult RemoveCap(ProcessInfo p);
    ActionResult Suspend(ProcessInfo p);
    ActionResult Resume(ProcessInfo p);
    ActionResult Kill(ProcessInfo p);
    bool CapRateSupported { get; }
    IoPriority? GetIoPriority(ProcessInfo p);
}
