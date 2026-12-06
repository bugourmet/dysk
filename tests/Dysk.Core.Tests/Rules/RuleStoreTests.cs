using Dysk.Tests.Support;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.Core.Tests.Rules;

public sealed class RuleStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dysk-tests-" + Guid.NewGuid().ToString("N"));
    private string RulesPath => Path.Combine(_dir, "rules.json");

    public RuleStoreTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => TempDir.Delete(_dir);

    internal static Rule SampleRule(string name = "r1") => new(
        Id: Guid.NewGuid().ToString("N"),
        Name: name,
        Enabled: true,
        Match: new RuleMatch(MatchKind.Glob, "razer*.exe"),
        Condition: new RuleCondition(IoDirection.Write, RateMBps: 5, SustainedFor: TimeSpan.FromMinutes(5), WindowGB: 10, OnlyWhenIdle: true),
        Action: new RuleAction(ActionKind.CapRate, CapMBps: 2.5),
        Cooldown: TimeSpan.FromHours(1));

    [Fact]
    public void Save_then_Load_roundtrips_all_fields()
    {
        var rule = SampleRule();
        var set = new RuleSet(PresetKind.Custom, [rule]);
        new RuleStore(RulesPath).Save(set);

        var store = new RuleStore(RulesPath);
        var result = store.Load();

        Assert.True(result.Ok);
        Assert.Equal(PresetKind.Custom, store.Current!.Preset);
        Assert.Equal(rule, store.Current.Rules.Single());
    }

    [Fact]
    public void Saved_json_uses_string_enums_and_camelCase()
    {
        new RuleStore(RulesPath).Save(new RuleSet(PresetKind.Strict, [SampleRule()]));
        var json = File.ReadAllText(RulesPath);
        Assert.Contains("\"preset\": \"Strict\"", json);
        Assert.Contains("\"kind\": \"CapRate\"", json);
        Assert.Contains("\"sustainedFor\": \"00:05:00\"", json);
    }

    [Fact]
    public void Validate_rejects_rule_without_rate_or_windowGB()
    {
        var bad = SampleRule("nolimits") with
        {
            Condition = new RuleCondition(IoDirection.Write, null, null, null, false),
            Action = new RuleAction(ActionKind.Alert),
        };
        var errors = RuleStore.Validate(new RuleSet(PresetKind.Custom, [bad]));
        Assert.Contains(errors, e => e.Contains("nolimits"));
    }

    [Fact]
    public void Validate_rejects_CapRate_without_CapMBps()
    {
        var bad = SampleRule("cap") with { Action = new RuleAction(ActionKind.CapRate) };
        Assert.Contains(RuleStore.Validate(new RuleSet(PresetKind.Custom, [bad])), e => e.Contains("cap"));
    }

    [Fact]
    public void Validate_rejects_rate_without_SustainedFor()
    {
        var bad = SampleRule("rate") with { Condition = new RuleCondition(IoDirection.Write, 5, null, null, false) };
        Assert.Contains(RuleStore.Validate(new RuleSet(PresetKind.Custom, [bad])), e => e.Contains("rate"));
    }

    [Fact]
    public void Validate_rejects_pattern_missing_for_non_Any_match()
    {
        var bad = SampleRule("nopattern") with { Match = new RuleMatch(MatchKind.Name, null) };
        Assert.Contains(RuleStore.Validate(new RuleSet(PresetKind.Custom, [bad])), e => e.Contains("nopattern"));
    }

    [Fact]
    public void Validate_accepts_valid_rule()
    {
        Assert.Empty(RuleStore.Validate(new RuleSet(PresetKind.Custom, [SampleRule()])));
    }

    [Fact]
    public void Load_missing_file_returns_Ok_with_Current_null()
    {
        var store = new RuleStore(RulesPath);
        var result = store.Load();
        Assert.True(result.Ok);
        Assert.Null(store.Current);
    }

    [Fact]
    public void Load_invalid_json_keeps_previous_and_quarantines_file()
    {
        var store = new RuleStore(RulesPath);
        var good = new RuleSet(PresetKind.Balanced, [SampleRule()]);
        store.Save(good);
        store.Load();

        File.WriteAllText(RulesPath, "{ this is not json");
        var result = store.Load();

        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
        Assert.Equal(good.Rules.Single(), store.Current!.Rules.Single());
        Assert.False(File.Exists(RulesPath));
        Assert.NotNull(result.QuarantinedPath);
        Assert.StartsWith("rules.invalid-", Path.GetFileName(result.QuarantinedPath));
        Assert.Equal("{ this is not json", File.ReadAllText(result.QuarantinedPath!));
    }

    [Fact]
    public void Load_semantically_invalid_rules_is_rejected_and_quarantined()
    {
        var store = new RuleStore(RulesPath);
        new RuleStore(RulesPath).Save(new RuleSet(PresetKind.Custom, [SampleRule("bad")]));
        File.WriteAllText(RulesPath, File.ReadAllText(RulesPath).Replace("\"capMBps\": 2.5", "\"capMBps\": null"));
        var result = store.Load();
        Assert.False(result.Ok);
        Assert.Contains("bad", result.Error);
        Assert.Null(store.Current);
    }

    [Fact]
    public void Save_raises_Changed_and_updates_Current()
    {
        var store = new RuleStore(RulesPath);
        RuleSet? seen = null;
        store.Changed += s => seen = s;
        var set = new RuleSet(PresetKind.Relaxed, [SampleRule()]);
        store.Save(set);
        Assert.Same(set, seen);
        Assert.Same(set, store.Current);
    }

    [Fact]
    public void Save_invalid_set_throws_and_does_not_touch_file()
    {
        var store = new RuleStore(RulesPath);
        var bad = SampleRule("bad") with { Action = new RuleAction(ActionKind.CapRate) };
        Assert.Throws<ArgumentException>(() => store.Save(new RuleSet(PresetKind.Custom, [bad])));
        Assert.False(File.Exists(RulesPath));
    }

    [Theory]
    [InlineData(MatchKind.Any, null, ActionKind.Kill)]
    [InlineData(MatchKind.Glob, "*.exe", ActionKind.Kill)]
    [InlineData(MatchKind.Glob, "razer*.exe", ActionKind.Suspend)]
    public void Kill_and_suspend_need_one_specific_app(MatchKind kind, string? pattern, ActionKind action)
    {
        var rule = SampleRule() with { Match = new RuleMatch(kind, pattern), Action = new RuleAction(action) };
        Assert.Contains(RuleStore.Validate(new RuleSet(PresetKind.Custom, [rule])), e => e.Contains("one specific app"));
    }

    [Theory]
    [InlineData(MatchKind.Name, "RzAppEngine.exe")]
    [InlineData(MatchKind.ExactPath, @"C:\razer\RzAppEngine.exe")]
    public void Kill_is_allowed_for_one_named_app(MatchKind kind, string pattern)
    {
        var rule = SampleRule() with { Match = new RuleMatch(kind, pattern), Action = new RuleAction(ActionKind.Kill) };
        Assert.Empty(RuleStore.Validate(new RuleSet(PresetKind.Custom, [rule])));
    }

    [Fact]
    public void MoveLegacy_moves_old_rules_once()
    {
        var legacy = Path.Combine(_dir, "old", "rules.json");
        var target = Path.Combine(_dir, "new", "rules.json");
        Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(legacy, "old");

        Assert.True(RuleStore.MoveLegacy(legacy, target));
        Assert.Equal("old", File.ReadAllText(target));
        Assert.False(File.Exists(legacy));

        File.WriteAllText(legacy, "stale");
        Assert.False(RuleStore.MoveLegacy(legacy, target)); // never overwrites the secured file
        Assert.Equal("old", File.ReadAllText(target));
    }

    [Fact]
    public void MoveLegacy_without_old_file_does_nothing() =>
        Assert.False(RuleStore.MoveLegacy(Path.Combine(_dir, "none.json"), Path.Combine(_dir, "rules.json")));
}
