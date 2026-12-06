using Dysk.Core.Collection;
using Dysk.Core.Rules;
using Dysk.Core.Tests.Collection;
using Xunit;

namespace Dysk.Core.Tests.Rules;

internal sealed class FakeStats(string exePath) : IExeStats
{
    public string ExePath { get; } = exePath;
    public List<ProcessInfo> Live { get; } = [new(1234, exePath, DateTimeOffset.UnixEpoch)];
    public IReadOnlyCollection<ProcessInfo> LiveProcesses => Live;
    public double Rate { get; set; }
    public double Gb { get; set; }
    public TimeSpan Observed { get; set; } = TimeSpan.FromHours(2);
    public double AverageMBps(IoDirection d, TimeSpan window, DateTimeOffset now) => d == IoDirection.Write ? Rate : 0;
    public double TotalGB(IoDirection d, TimeSpan window, DateTimeOffset now) => d == IoDirection.Write ? Gb : 0;
    public TimeSpan ObservedFor(DateTimeOffset now) => Observed;
    public IReadOnlyList<(string File, long Bytes)> TopFiles(IoDirection d, int n) => [];
}

public sealed class RuleEngineTests
{
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));
    private readonly RuleEngine _engine;

    public RuleEngineTests() => _engine = new RuleEngine(_clock);

    private static Rule R(string id, RuleMatch match, RuleCondition cond, ActionKind action = ActionKind.Alert, bool enabled = true) =>
        new(id, id, enabled, match, cond, new RuleAction(action), TimeSpan.FromHours(1));

    private static readonly RuleMatch AnyMatch = new(MatchKind.Any, null);
    private static RuleCondition Rate(double mbps, int minutes, bool idle = false) => new(IoDirection.Write, mbps, TimeSpan.FromMinutes(minutes), null, idle);
    private static RuleCondition Gb(double gb) => new(IoDirection.Write, null, null, gb, false);

    private IReadOnlyList<RuleHit> Eval(bool idle, IExeStats exe, params Rule[] rules) =>
        _engine.Evaluate(new RuleSet(PresetKind.Custom, rules), [exe], idle);

    [Fact]
    public void Rate_rule_trips_only_after_sustained_window()
    {
        var exe = new FakeStats(@"C:\a\hog.exe") { Rate = 6, Observed = TimeSpan.FromMinutes(4) };
        var rule = R("rate", AnyMatch, Rate(5, 5));
        Assert.Empty(Eval(false, exe, rule));
        exe.Observed = TimeSpan.FromMinutes(5);
        Assert.Single(Eval(false, exe, rule));
    }

    [Fact]
    public void Rate_below_threshold_does_not_trip()
    {
        var exe = new FakeStats(@"C:\a\hog.exe") { Rate = 4.9 };
        Assert.Empty(Eval(false, exe, R("rate", AnyMatch, Rate(5, 5))));
    }

    [Fact]
    public void WindowGB_rule_trips_at_threshold()
    {
        var exe = new FakeStats(@"C:\a\hog.exe") { Gb = 9.99 };
        var rule = R("gb", AnyMatch, Gb(10));
        Assert.Empty(Eval(false, exe, rule));
        exe.Gb = 10;
        Assert.Single(Eval(false, exe, rule));
    }

    [Fact]
    public void Both_conditions_set_require_both()
    {
        var rule = R("both", AnyMatch, new RuleCondition(IoDirection.Write, 5, TimeSpan.FromMinutes(1), 10, false));
        Assert.Empty(Eval(false, new FakeStats(@"C:\x.exe") { Rate = 9, Gb = 1 }, rule));
        Assert.Empty(Eval(false, new FakeStats(@"C:\y.exe") { Rate = 1, Gb = 20 }, rule));
        Assert.Single(Eval(false, new FakeStats(@"C:\z.exe") { Rate = 9, Gb = 20 }, rule));
    }

    [Fact]
    public void OnlyWhenIdle_rule_ignored_when_user_active()
    {
        var exe = new FakeStats(@"C:\a\hog.exe") { Rate = 50 };
        var rule = R("idle", AnyMatch, Rate(5, 5, idle: true));
        Assert.Empty(Eval(false, exe, rule));
        Assert.Single(Eval(true, exe, rule));
    }

    [Fact]
    public void Ignore_rule_suppresses_all_other_rules_for_exe()
    {
        var exe = new FakeStats(@"C:\a\hog.exe") { Gb = 100 };
        var ignore = new Rule("ign", "ign", true, new RuleMatch(MatchKind.Glob, "*.exe"), new RuleCondition(IoDirection.Write, null, null, null, false), new RuleAction(ActionKind.Ignore), TimeSpan.Zero);
        var exact = R("exact", new RuleMatch(MatchKind.ExactPath, @"C:\a\hog.exe"), Gb(1));
        Assert.Empty(Eval(false, exe, ignore, exact));
    }

    [Fact]
    public void Name_rule_shadows_Any_rule_for_same_exe()
    {
        var exe = new FakeStats(@"C:\a\Hog.exe") { Gb = 5 };
        var any = R("any", AnyMatch, Gb(1));
        var name = R("name", new RuleMatch(MatchKind.Name, "hog.exe"), Gb(10));
        Assert.Empty(Eval(false, exe, any, name));

        var other = new FakeStats(@"C:\b\other.exe") { Gb = 5 };
        Assert.Equal("any", Assert.Single(Eval(false, other, any, name)).Rule.Id);
    }

    [Fact]
    public void ExactPath_shadows_Name()
    {
        var exe = new FakeStats(@"C:\a\hog.exe") { Gb = 5 };
        var name = R("name", new RuleMatch(MatchKind.Name, "hog.exe"), Gb(1));
        var exact = R("exact", new RuleMatch(MatchKind.ExactPath, @"c:\A\HOG.EXE"), Gb(2));
        Assert.Equal("exact", Assert.Single(Eval(false, exe, name, exact)).Rule.Id);
    }

    [Fact]
    public void Glob_matches_case_insensitive()
    {
        var rule = R("glob", new RuleMatch(MatchKind.Glob, "razer*.EXE"), Gb(1));
        Assert.Single(Eval(false, new FakeStats(@"C:\P\RazerCentral.exe") { Gb = 2 }, rule));
        Assert.Empty(Eval(false, new FakeStats(@"C:\P\notrazer.exe") { Gb = 2 }, rule));
    }

    [Fact]
    public void Glob_with_backslash_matches_full_path()
    {
        var rule = R("glob", new RuleMatch(MatchKind.Glob, @"C:\Program Files\Razer\*"), Gb(1));
        Assert.Single(Eval(false, new FakeStats(@"C:\Program Files\Razer\sub\x.exe") { Gb = 2 }, rule));
        Assert.Empty(Eval(false, new FakeStats(@"D:\Razer\x.exe") { Gb = 2 }, rule));
    }

    [Fact]
    public void Glob_question_mark_matches_single_char()
    {
        var rule = R("glob", new RuleMatch(MatchKind.Glob, "a?c.exe"), Gb(1));
        Assert.Single(Eval(false, new FakeStats(@"C:\abc.exe") { Gb = 2 }, rule));
        Assert.Empty(Eval(false, new FakeStats(@"C:\abbc.exe") { Gb = 2 }, rule));
    }

    [Fact]
    public void Cooldown_blocks_repeat_hit_for_1h_then_allows()
    {
        var exe = new FakeStats(@"C:\a\hog.exe") { Gb = 20 };
        var rule = R("gb", AnyMatch, Gb(10));
        Assert.Single(Eval(false, exe, rule));
        _clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Empty(Eval(false, exe, rule));
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Single(Eval(false, exe, rule));
    }

    [Fact]
    public void Cooldown_is_per_exe()
    {
        var rule = R("gb", AnyMatch, Gb(10));
        Assert.Single(Eval(false, new FakeStats(@"C:\a.exe") { Gb = 20 }, rule));
        Assert.Single(Eval(false, new FakeStats(@"C:\b.exe") { Gb = 20 }, rule));
    }

    [Fact]
    public void ResetCooldown_allows_immediate_hit()
    {
        var exe = new FakeStats(@"C:\a\hog.exe") { Gb = 20 };
        var rule = R("gb", AnyMatch, Gb(10));
        Eval(false, exe, rule);
        _engine.ResetCooldown("gb", @"C:\a\hog.exe");
        Assert.Single(Eval(false, exe, rule));
    }

    [Fact]
    public void Disabled_rule_never_hits()
    {
        Assert.Empty(Eval(false, new FakeStats(@"C:\a.exe") { Gb = 99 }, R("off", AnyMatch, Gb(1), enabled: false)));
    }

    [Theory]
    [InlineData(ActionKind.Kill)]
    [InlineData(ActionKind.Suspend)]
    public void Critical_process_kill_rule_downgrades_to_alert(ActionKind action)
    {
        var exe = new FakeStats(@"C:\Windows\System32\csrss.exe") { Gb = 99 };
        var hit = Assert.Single(Eval(false, exe, R("k", AnyMatch, Gb(1), action)));
        Assert.Equal(ActionKind.Alert, hit.EffectiveAction.Kind);
    }

    [Fact]
    public void LowerIoPriority_on_critical_also_downgrades()
    {
        var exe = new FakeStats("System") { Gb = 99 };
        exe.Live[0] = new ProcessInfo(4, "System", DateTimeOffset.UnixEpoch);
        Assert.Equal(ActionKind.Alert, Assert.Single(Eval(false, exe, R("p", AnyMatch, Gb(1), ActionKind.LowerIoPriority))).EffectiveAction.Kind);
    }

    [Fact]
    public void Non_critical_keeps_action()
    {
        var hit = Assert.Single(Eval(false, new FakeStats(@"C:\a.exe") { Gb = 99 }, R("k", new RuleMatch(MatchKind.Name, "a.exe"), Gb(1), ActionKind.Kill)));
        Assert.Equal(ActionKind.Kill, hit.EffectiveAction.Kind);
    }

    [Fact]
    public void Own_process_is_critical()
    {
        Assert.True(CriticalProcesses.IsCritical(@"C:\whatever.exe", Environment.ProcessId));
        Assert.False(CriticalProcesses.IsCritical(@"C:\whatever.exe", 99999));
    }

    [Fact]
    public void Reason_text_contains_measured_and_limit_values()
    {
        var exe = new FakeStats(@"C:\a.exe") { Gb = 12.44, Rate = 6.25 };
        var both = R("b", AnyMatch, new RuleCondition(IoDirection.Write, 5, TimeSpan.FromMinutes(5), 10, false));
        var reason = Assert.Single(Eval(false, exe, both)).Reason;
        Assert.Contains("12.4 GB", reason);
        Assert.Contains("10 GB", reason);
        Assert.Contains("6.3 MB/s", reason);
        Assert.Contains("5 MB/s", reason);
        Assert.Contains("5 min", reason);
    }

    [Theory]
    [InlineData(ActionKind.Kill)]
    [InlineData(ActionKind.Suspend)]
    public void Kill_or_suspend_on_a_broad_rule_only_alerts(ActionKind action)
    {
        var exe = new FakeStats(@"C:\a.exe") { Gb = 99 };
        Assert.Equal(ActionKind.Alert, Assert.Single(Eval(false, exe, R("any", AnyMatch, Gb(1), action))).EffectiveAction.Kind);
        Assert.Equal(ActionKind.Alert, Assert.Single(Eval(false, exe, R("glob", new RuleMatch(MatchKind.Glob, "*.exe"), Gb(1), action))).EffectiveAction.Kind);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\svchost.exe")]
    [InlineData(@"C:\Windows\System32\dwm.exe")]
    [InlineData(@"C:\Windows\explorer.exe")]
    [InlineData(@"C:\Windows\System32\audiodg.exe")]
    [InlineData(@"C:\Windows\servicing\TrustedInstaller.exe")]
    [InlineData(@"C:\Windows\WinSxS\amd64_x\TiWorker.exe")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MsMpEng.exe")]
    public void Windows_hosts_shell_and_antivirus_are_protected(string exe) =>
        Assert.True(CriticalProcesses.IsCritical(exe, 99999));
}
