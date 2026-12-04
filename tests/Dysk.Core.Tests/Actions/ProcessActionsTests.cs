using System.Diagnostics;
using Dysk.Core.Actions;
using Dysk.Core.Collection;
using Dysk.Core.Common;
using Xunit;

namespace Dysk.Core.Tests.Actions;

/// <summary>Runs only in an elevated test run (dotnet test from an admin terminal).</summary>
public sealed class ElevatedFactAttribute : FactAttribute
{
    public ElevatedFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("DYSK_FORCE_ELEVATED_TESTS") == "1") return;
        using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
        if (!new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
            Skip = "Needs an elevated (administrator) test run.";
    }
}

[Trait("Category", "Elevated")]
public sealed class ProcessActionsTests : IDisposable
{
    private readonly Process _hog;
    private readonly ProcessInfo _info;
    private readonly ProcessActions _actions = new();

    public ProcessActionsTests()
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "DiskHog.dll");
        _hog = Process.Start(new ProcessStartInfo("dotnet", $"\"{dll}\" --rate 50 --duration 60 --file \"{Path.GetTempFileName()}\"")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        })!;
        _hog.StandardOutput.ReadLine(); // pid line: process is up
        _info = ProcessQuery.TryGet(_hog.Id)!;
    }

    public void Dispose()
    {
        try { if (!_hog.HasExited) _hog.Kill(); } catch { }
        _hog.Dispose();
    }

    private static double WriteMBps(Process p, TimeSpan over)
    {
        var a = ProcessActions.GetWriteTransferBytes(p.Id);
        Thread.Sleep(over);
        var b = ProcessActions.GetWriteTransferBytes(p.Id);
        return (b - a) / (1024d * 1024) / over.TotalSeconds;
    }

    [ElevatedFact]
    public void LowerIoPriority_sets_VeryLow_on_DiskHog()
    {
        Assert.True(_actions.LowerIoPriority(_info).Ok);
        Assert.Equal(IoPriority.VeryLow, _actions.GetIoPriority(_info));
        Assert.True(_actions.RestoreIoPriority(_info).Ok);
        Assert.Equal(IoPriority.Normal, _actions.GetIoPriority(_info));
    }

    [ElevatedFact]
    public void Suspend_then_Resume_DiskHog()
    {
        Assert.True(_actions.Suspend(_info).Ok);
        Assert.InRange(WriteMBps(_hog, TimeSpan.FromSeconds(2)), 0, 0.5);
        Assert.True(_actions.Resume(_info).Ok);
        Assert.True(WriteMBps(_hog, TimeSpan.FromSeconds(2)) > 5);
    }

    [ElevatedFact]
    public void Kill_DiskHog_exits()
    {
        Assert.True(_actions.Kill(_info).Ok);
        Assert.True(_hog.WaitForExit(5000));
    }

    [ElevatedFact]
    public void CapRate_limits_DiskHog_to_cap()
    {
        Assert.True(_actions.CapRateSupported);
        var r = _actions.CapRate(_info, 5);
        Assert.True(r.Ok, r.Error);
        Thread.Sleep(1000);
        Assert.InRange(WriteMBps(_hog, TimeSpan.FromSeconds(10)), 0, 6);
    }

    [ElevatedFact]
    public void LowerIoPriority_on_protected_process_returns_Failed_not_throw()
    {
        var csrss = Process.GetProcessesByName("csrss").First();
        var info = new ProcessInfo(csrss.Id, "csrss.exe", ProcessQuery.TryGetStartTime(csrss.Id) ?? DateTimeOffset.UnixEpoch);
        var r = _actions.LowerIoPriority(info);
        Assert.False(r.Ok);
        Assert.False(string.IsNullOrEmpty(r.Error));
    }

    [Fact]
    public void Action_on_exited_process_fails_cleanly()
    {
        var r = new ProcessActions().Kill(new ProcessInfo(int.MaxValue - 1, "gone.exe", DateTimeOffset.UnixEpoch));
        Assert.False(r.Ok);
        Assert.Contains("exited", r.Error);
    }
}
