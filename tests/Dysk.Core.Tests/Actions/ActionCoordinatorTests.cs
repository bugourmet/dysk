using Dysk.Core.Actions;
using Dysk.Core.Collection;
using Dysk.Core.Rules;
using Dysk.Core.Tests.Rules;
using Xunit;

namespace Dysk.Core.Tests.Actions;

internal sealed class FakeActions : IProcessActions
{
    public List<string> Calls { get; } = [];
    public Func<ProcessInfo, ActionResult> Result { get; set; } = _ => ActionResult.Success;
    public bool CapRateSupported { get; set; } = true;

    private ActionResult Do(string name, ProcessInfo p) { Calls.Add($"{name}:{p.Pid}"); return Result(p); }
    public ActionResult LowerIoPriority(ProcessInfo p) => Do("lower", p);
    public ActionResult RestoreIoPriority(ProcessInfo p) => Do("restore", p);
    public ActionResult CapRate(ProcessInfo p, double mbps) => Do($"cap{mbps}", p);
    public ActionResult RemoveCap(ProcessInfo p) => Do("uncap", p);
    public ActionResult Suspend(ProcessInfo p) => Do("suspend", p);
    public ActionResult Resume(ProcessInfo p) => Do("resume", p);
    public ActionResult Kill(ProcessInfo p) => Do("kill", p);
    public IoPriority? GetIoPriority(ProcessInfo p) => IoPriority.Normal;
}

public sealed class ActionCoordinatorTests
{
    private const string Exe = @"C:\razer\RzAppEngine.exe";
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    private readonly FakeActions _native = new();
    private readonly Dictionary<int, DateTimeOffset> _startTimes = new() { [10] = Start, [11] = Start };
    private readonly ActionCoordinator _c;

    public ActionCoordinatorTests() => _c = new ActionCoordinator(_native, pid => _startTimes.TryGetValue(pid, out var t) ? t : null);

    private static ProcessInfo P(int pid) => new(pid, Exe, Start);

    private static RuleHit Hit(ActionKind kind, params int[] pids)
    {
        var stats = new FakeStats(Exe);
        stats.Live.Clear();
        stats.Live.AddRange(pids.Select(P));
        var rule = new Rule("r", "r", true, new RuleMatch(MatchKind.Any, null), new RuleCondition(IoDirection.Write, null, null, 1, false), new RuleAction(kind, kind == ActionKind.CapRate ? 2 : null), TimeSpan.FromHours(1));
        return new RuleHit(rule, stats, rule.Action, "x", Start);
    }

    [Fact]
    public async Task Alert_action_calls_no_native_method()
    {
        var results = await _c.ApplyAsync(Hit(ActionKind.Alert, 10));
        Assert.Empty(results);
        Assert.Empty(_native.Calls);
    }

    [Fact]
    public async Task LowerIoPriority_applies_to_all_live_pids_and_becomes_persistent()
    {
        var results = await _c.ApplyAsync(Hit(ActionKind.LowerIoPriority, 10, 11));
        Assert.All(results, r => Assert.True(r.R.Ok));
        Assert.Equal(["lower:10", "lower:11"], _native.Calls);
        Assert.Equal(ActionKind.LowerIoPriority, _c.Persistent[Exe].Kind);
    }

    [Fact]
    public async Task ApplyAsync_skips_pid_whose_start_time_changed()
    {
        _startTimes[11] = Start.AddMinutes(5); // pid reused by another process
        var results = await _c.ApplyAsync(Hit(ActionKind.Kill, 10, 11));
        Assert.Equal(["kill:10"], _native.Calls);
        var failed = results.Single(r => r.P.Pid == 11).R;
        Assert.False(failed.Ok);
        Assert.Contains("exited", failed.Error);
    }

    [Fact]
    public async Task Dead_pid_fails_without_native_call()
    {
        _startTimes.Remove(10);
        var results = await _c.ApplyAsync(Hit(ActionKind.Suspend, 10));
        Assert.False(Assert.Single(results).R.Ok);
        Assert.Empty(_native.Calls);
    }

    [Fact]
    public async Task OnProcessStarted_reapplies_persistent_LowerIoPriority()
    {
        await _c.ApplyAsync(Hit(ActionKind.LowerIoPriority, 10));
        _startTimes[12] = Start;
        _c.OnProcessStarted(new ProcessInfo(12, Exe.ToUpperInvariant(), Start));
        Assert.Equal(["lower:10", "lower:12"], _native.Calls);
    }

    [Fact]
    public async Task OnProcessStarted_reapplies_persistent_cap_with_value()
    {
        await _c.ApplyAsync(Hit(ActionKind.CapRate, 10));
        _startTimes[12] = Start;
        _c.OnProcessStarted(new ProcessInfo(12, Exe, Start));
        Assert.Equal(["cap2:10", "cap2:12"], _native.Calls);
    }

    [Fact]
    public void OnProcessStarted_other_exe_does_nothing()
    {
        _startTimes[12] = Start;
        _c.OnProcessStarted(new ProcessInfo(12, @"C:\other.exe", Start));
        Assert.Empty(_native.Calls);
    }

    [Fact]
    public async Task Persistent_action_failure_is_not_retried_until_restart()
    {
        _native.Result = _ => ActionResult.Failed("Access denied");
        var first = await _c.ApplyAsync(Hit(ActionKind.LowerIoPriority, 10));
        Assert.False(Assert.Single(first).R.Ok);

        await _c.ApplyAsync(Hit(ActionKind.LowerIoPriority, 10));
        Assert.Equal(["lower:10"], _native.Calls); // not retried for same process

        _native.Result = _ => ActionResult.Success;
        _startTimes[13] = Start;
        _c.OnProcessStarted(new ProcessInfo(13, Exe, Start));
        Assert.Equal(["lower:10", "lower:13"], _native.Calls); // new process gets a fresh attempt
    }

    [Fact]
    public async Task Suspend_tracks_and_Resume_untracks()
    {
        await _c.ApplyAsync(Hit(ActionKind.Suspend, 10));
        Assert.Equal([10], _c.Suspended.Select(p => p.Pid));
        Assert.True(_c.Resume(P(10)).Ok);
        Assert.Empty(_c.Suspended);
        Assert.Equal(["suspend:10", "resume:10"], _native.Calls);
    }

    [Fact]
    public async Task ClearPersistent_restores_priority_and_stops_reapply()
    {
        await _c.ApplyAsync(Hit(ActionKind.LowerIoPriority, 10));
        _c.ClearPersistent(Exe);
        Assert.False(_c.Persistent.ContainsKey(Exe));
        Assert.Contains("restore:10", _native.Calls);

        _startTimes[12] = Start;
        _c.OnProcessStarted(new ProcessInfo(12, Exe, Start));
        Assert.DoesNotContain("lower:12", _native.Calls);
    }

    [Fact]
    public async Task Critical_process_is_refused()
    {
        var results = await _c.ApplyAsync(@"C:\Windows\System32\lsass.exe", [new ProcessInfo(10, @"C:\Windows\System32\lsass.exe", Start)], new RuleAction(ActionKind.Kill));
        Assert.False(Assert.Single(results).R.Ok);
        Assert.Empty(_native.Calls);
    }

    [Fact]
    public async Task CapRate_unsupported_fails_cleanly()
    {
        _native.CapRateSupported = false;
        var results = await _c.ApplyAsync(Hit(ActionKind.CapRate, 10));
        Assert.Contains("not supported", Assert.Single(results).R.Error);
        Assert.Empty(_native.Calls);
    }

    [Fact]
    public async Task ResumeAll_resumes_every_process_Dysk_suspended()
    {
        await _c.ApplyAsync(Hit(ActionKind.Suspend, 10, 11));
        _c.ResumeAll();
        Assert.Contains("resume:10", _native.Calls);
        Assert.Contains("resume:11", _native.Calls);
        Assert.Empty(_c.Suspended);
    }
}
