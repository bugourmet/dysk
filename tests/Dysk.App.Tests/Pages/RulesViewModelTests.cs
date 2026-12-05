using Dysk.Tests.Support;
using Dysk.App.Pages;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.App.Tests.Pages;

public sealed class RulesViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dysk-rvm-" + Guid.NewGuid().ToString("N"));
    private readonly RuleStore _store;
    private readonly RulesViewModel _vm;

    public RulesViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new RuleStore(Path.Combine(_dir, "rules.json"));
        _store.Save(PresetFactory.Build(PresetKind.Balanced));
        _vm = new RulesViewModel(_store);
    }

    public void Dispose() => TempDir.Delete(_dir);

    [Fact]
    public void Editing_balanced_rule_switches_to_custom()
    {
        var r = _vm.Rules[0] with { Name = "edited" };
        _vm.Upsert(r);
        Assert.Equal(PresetKind.Custom, _store.Current!.Preset);
        Assert.Equal("edited", _store.Current.Rules[0].Name);
        Assert.Equal(PresetKind.Custom, _vm.Preset);
    }

    [Fact]
    public void Upsert_new_rule_appends()
    {
        var count = _vm.Rules.Count;
        _vm.Upsert(_vm.Rules[0] with { Id = "new-id", Name = "new" });
        Assert.Equal(count + 1, _store.Current!.Rules.Count);
        Assert.Equal("new", _vm.Rules[^1].Name);
    }

    [Fact]
    public void Upsert_invalid_rule_sets_Error_and_keeps_rules()
    {
        var before = _store.Current!.Rules;
        _vm.Upsert(_vm.Rules[0] with { Action = new RuleAction(ActionKind.CapRate) });
        Assert.NotNull(_vm.Error);
        Assert.Equal(before, _store.Current!.Rules);
    }

    [Fact]
    public void SwitchPreset_replaces_rules()
    {
        _vm.SwitchPreset(PresetKind.Strict);
        Assert.Equal(PresetFactory.Build(PresetKind.Strict).Rules, _store.Current!.Rules);
        Assert.Equal(PresetKind.Strict, _vm.Preset);
    }

    [Fact]
    public void Delete_removes_rule_and_switches_to_custom()
    {
        var id = _vm.Rules[0].Id;
        _vm.Delete(id);
        Assert.DoesNotContain(_store.Current!.Rules, r => r.Id == id);
        Assert.Equal(PresetKind.Custom, _vm.Preset);
    }

    [Fact]
    public void Import_invalid_file_sets_Error_and_keeps_rules()
    {
        var bad = Path.Combine(_dir, "bad.json");
        File.WriteAllText(bad, "{nope");
        var before = _store.Current!.Rules;
        _vm.Import(bad);
        Assert.NotNull(_vm.Error);
        Assert.Equal(before, _store.Current!.Rules);
        Assert.True(File.Exists(bad)); // never moves the user's import file
    }

    [Fact]
    public void Export_then_Import_roundtrips()
    {
        _vm.SwitchPreset(PresetKind.Relaxed);
        var path = Path.Combine(_dir, "export.json");
        _vm.Export(path);
        _vm.SwitchPreset(PresetKind.Strict);
        _vm.Import(path);
        Assert.Null(_vm.Error);
        Assert.Equal(PresetFactory.Build(PresetKind.Relaxed).Rules, _store.Current!.Rules);
    }

    [Fact]
    public void Toggle_enabled_flips_rule()
    {
        var r = _vm.Rules[0];
        _vm.SetEnabled(r.Id, false);
        Assert.False(_store.Current!.Rules.Single(x => x.Id == r.Id).Enabled);
    }

    [Fact]
    public void MarkCustom_keeps_rules_even_when_empty()
    {
        foreach (var r in _vm.Rules.ToList()) _vm.Delete(r.Id);
        _vm.MarkCustom();
        Assert.Equal(PresetKind.Custom, _vm.Preset);
        Assert.Empty(_store.Current!.Rules);
    }
}
