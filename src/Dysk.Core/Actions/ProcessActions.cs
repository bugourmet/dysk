using System.ComponentModel;
using System.Runtime.InteropServices;
using Dysk.Core.Collection;
using Dysk.Core.Common;
using static Dysk.Core.Actions.Native;

namespace Dysk.Core.Actions;

public sealed class ProcessActions : IProcessActions, IDisposable
{
    private const string AccessDenied = "Access denied: Windows protects this process (system, anti-cheat or another admin tool).";
    private readonly Dictionary<int, nint> _jobs = new();
    private readonly object _lock = new();

    public bool CapRateSupported { get; } = HasExport("kernel32.dll", "SetIoRateControlInformationJobObject");

    public ActionResult LowerIoPriority(ProcessInfo p) => SetIoPriority(p, IoPriority.VeryLow);
    public ActionResult RestoreIoPriority(ProcessInfo p) => SetIoPriority(p, IoPriority.Normal);

    public IoPriority? GetIoPriority(ProcessInfo p) => With(p, ProcessQueryInformation, h =>
        NtQueryInformationProcess(h, ProcessIoPriorityClass, out var v, sizeof(int), out _) == 0 ? (IoPriority?)v : null, out _);

    public ActionResult Suspend(ProcessInfo p) => Nt(p, ProcessSuspendResume, NtSuspendProcess);
    public ActionResult Resume(ProcessInfo p) => Nt(p, ProcessSuspendResume, NtResumeProcess);

    public ActionResult Kill(ProcessInfo p) => Win32(p, ProcessTerminate, h => TerminateProcess(h, 1));

    public ActionResult CapRate(ProcessInfo p, double mbps) => SetCap(p, (long)(mbps * 1024 * 1024), JobObjectIoRateControlEnable);
    public ActionResult RemoveCap(ProcessInfo p) => SetCap(p, 0, 0);

    /// <summary>Bytes written by the process so far (all I/O, incl. network); used by elevated tests.</summary>
    public static long GetWriteTransferBytes(int pid)
    {
        var h = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (h == 0) return 0;
        try { return GetProcessIoCounters(h, out var c) ? (long)c.WriteTransferCount : 0; }
        finally { CloseHandle(h); }
    }

    private ActionResult SetIoPriority(ProcessInfo p, IoPriority priority) => Nt(p, ProcessSetInformation, h =>
    {
        int v = (int)priority;
        return NtSetInformationProcess(h, ProcessIoPriorityClass, ref v, sizeof(int));
    });

    private ActionResult SetCap(ProcessInfo p, long bytesPerSec, uint flags)
    {
        if (!CapRateSupported) return ActionResult.Failed("Rate cap is not supported on this Windows version.");
        return Win32(p, ProcessSetQuota | ProcessTerminate, h =>
        {
            lock (_lock)
            {
                if (!_jobs.TryGetValue(p.Pid, out var job))
                {
                    if (flags == 0) return true; // nothing to remove
                    job = CreateJobObjectW(0, null);
                    if (job == 0) return false;
                    if (!AssignProcessToJobObject(job, h)) { var e = Marshal.GetLastPInvokeError(); CloseHandle(job); Marshal.SetLastPInvokeError(e); return false; }
                    _jobs[p.Pid] = job;
                }
                var info = new JobIoRateControl { MaxBandwidth = bytesPerSec, ControlFlags = flags };
                // Returns ERROR_SUCCESS (0) on success per Windows SDK behaviour; nonzero is a Win32 error code.
                var rc = SetIoRateControlInformationJobObject(job, ref info);
                if (rc != 0 && rc != 1) { Marshal.SetLastPInvokeError((int)rc); return false; }
                return true;
            }
        });
    }

    private static ActionResult Nt(ProcessInfo p, uint access, Func<nint, int> call)
    {
        var status = With(p, access, call, out var error);
        if (error is not null) return ActionResult.Failed(error);
        return status switch
        {
            0 => ActionResult.Success,
            unchecked((int)0xC0000022) => ActionResult.Failed(AccessDenied),
            _ => ActionResult.Failed($"Windows returned status 0x{status:X8}."),
        };
    }

    private static ActionResult Win32(ProcessInfo p, uint access, Func<nint, bool> call)
    {
        var ok = With(p, access, h => call(h) ? 0 : Marshal.GetLastPInvokeError(), out var error);
        if (error is not null) return ActionResult.Failed(error);
        return ok == 0 ? ActionResult.Success : ActionResult.Failed(Describe(ok));
    }

    /// <summary>Opens the process after verifying it is still the same process (pid + start time).</summary>
    private static T With<T>(ProcessInfo p, uint access, Func<nint, T> call, out string? error)
    {
        error = null;
        var start = ProcessQuery.TryGetStartTime(p.Pid);
        if (start is null || start.Value != p.StartTime) { error = "The process has exited."; return default!; }

        var h = OpenProcess(access, false, (uint)p.Pid);
        if (h == 0) { error = Describe(Marshal.GetLastPInvokeError()); return default!; }
        try { return call(h); }
        finally { CloseHandle(h); }
    }

    private static string Describe(int win32) => win32 == 5 ? AccessDenied : new Win32Exception(win32).Message;

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var job in _jobs.Values) CloseHandle(job);
            _jobs.Clear();
        }
    }
}
