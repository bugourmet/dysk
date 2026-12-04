using Dysk.Core.Rules;
using Xunit;

namespace Dysk.Core.Tests.Rules;

public sealed class PresetFactoryTests
{
    public static TheoryData<PresetKind> AllPresets => [PresetKind.Relaxed, PresetKind.Balanced, PresetKind.Strict, PresetKind.Custom];

    [Theory, MemberData(nameof(AllPresets))]
    public void Every_preset_passes_Validate(PresetKind kind)
    {
        var set = PresetFactory.Build(kind);
        Assert.Equal(kind, set.Preset);
        Assert.Empty(RuleStore.Validate(set));
        Assert.All(set.Rules, r => Assert.Equal(TimeSpan.FromHours(1), r.Cooldown));
        Assert.All(set.Rules, r => Assert.Equal(IoDirection.Write, r.Condition.Direction));
        Assert.Equal(set.Rules.Count, set.Rules.Select(r => r.Id).Distinct().Count());
    }

    [Fact]
    public void Relaxed_has_no_non_alert_actions()
    {
        var set = PresetFactory.Build(PresetKind.Relaxed);
        Assert.All(set.Rules, r => Assert.Equal(ActionKind.Alert, r.Action.Kind));
        Assert.All(set.Rules, r => Assert.Equal(MatchKind.Any, r.Match.Kind));
        Assert.Contains(set.Rules, r => r.Condition.WindowGB == 50);
        Assert.Contains(set.Rules, r => r.Condition.RateMBps == 20 && r.Condition.SustainedFor == TimeSpan.FromMinutes(10));
    }

    [Fact]
    public void Balanced_any_rate_rule_is_5MBps_5min_idle_only()
    {
        var any = PresetFactory.Build(PresetKind.Balanced).Rules.Where(r => r.Match.Kind == MatchKind.Any).ToList();
        Assert.Contains(any, r => r.Condition is { RateMBps: 5, OnlyWhenIdle: true } && r.Condition.SustainedFor == TimeSpan.FromMinutes(5));
        Assert.Contains(any, r => r.Condition is { WindowGB: 10, RateMBps: null });
        Assert.All(any, r => Assert.Equal(ActionKind.Alert, r.Action.Kind));
    }

    [Fact]
    public void Balanced_has_alert_rules_per_offender_at_lower_thresholds()
    {
        var rules = PresetFactory.Build(PresetKind.Balanced).Rules;
        foreach (var o in KnownOffenders.All)
        {
            var mine = rules.Where(r => r.Match.Kind == MatchKind.Name && string.Equals(r.Match.Pattern, o.ExeName, StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Equal(2, mine.Count);
            Assert.All(mine, r => Assert.Equal(ActionKind.Alert, r.Action.Kind));
            Assert.Contains(mine, r => r.Condition.WindowGB == 2);
            Assert.Contains(mine, r => r.Condition.RateMBps == 2 && r.Condition.SustainedFor == TimeSpan.FromMinutes(3));
        }
    }

    [Fact]
    public void Strict_offender_rules_use_LowerIoPriority()
    {
        var set = PresetFactory.Build(PresetKind.Strict);
        var offenderRules = set.Rules.Where(r => r.Match.Kind == MatchKind.Name).ToList();
        Assert.Equal(KnownOffenders.All.Count * 2, offenderRules.Count);
        Assert.All(offenderRules, r => Assert.Equal(ActionKind.LowerIoPriority, r.Action.Kind));
        Assert.Contains(offenderRules, r => r.Condition.WindowGB == 1);
        Assert.Contains(offenderRules, r => r.Condition.RateMBps == 1 && r.Condition.SustainedFor == TimeSpan.FromMinutes(1));
        Assert.Contains(set.Rules, r => r.Match.Kind == MatchKind.Any && r.Condition.WindowGB == 3);
        Assert.Contains(set.Rules, r => r.Match.Kind == MatchKind.Any && r.Condition is { RateMBps: 2, OnlyWhenIdle: true });
    }

    [Fact]
    public void Custom_equals_Balanced_except_preset_kind()
    {
        var b = PresetFactory.Build(PresetKind.Balanced);
        var c = PresetFactory.Build(PresetKind.Custom);
        Assert.Equal(PresetKind.Custom, c.Preset);
        Assert.Equal(b.Rules, c.Rules);
    }

    [Fact]
    public void Build_is_deterministic()
    {
        Assert.Equal(PresetFactory.Build(PresetKind.Strict).Rules, PresetFactory.Build(PresetKind.Strict).Rules);
    }

    [Fact]
    public void Known_offenders_json_loads_and_names_end_with_exe()
    {
        Assert.NotEmpty(KnownOffenders.All);
        Assert.All(KnownOffenders.All, o =>
        {
            Assert.EndsWith(".exe", o.ExeName, StringComparison.OrdinalIgnoreCase);
            Assert.False(string.IsNullOrWhiteSpace(o.Vendor));
            Assert.False(string.IsNullOrWhiteSpace(o.Notes));
        });
        Assert.Contains(KnownOffenders.All, o => o.ExeName.Equals("RzAppEngine.exe", StringComparison.OrdinalIgnoreCase));
    }
}
