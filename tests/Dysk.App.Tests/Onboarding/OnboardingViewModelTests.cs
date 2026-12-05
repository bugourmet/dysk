using Dysk.Tests.Support;
using Dysk.App.Onboarding;
using Dysk.App.Services;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.App.Tests.Onboarding;

public sealed class OnboardingViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dysk-onb-" + Guid.NewGuid().ToString("N"));
    private readonly RuleStore _rules;
    private readonly SettingsStore _store;
    private readonly AppSettings _settings = new();
    private readonly List<bool> _autostartCalls = [];
    private readonly OnboardingViewModel _vm;

    public OnboardingViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _rules = new RuleStore(Path.Combine(_dir, "rules.json"));
        _store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        _vm = new OnboardingViewModel(_rules, _store, _settings, on => { _autostartCalls.Add(on); return true; });
    }

    public void Dispose() => TempDir.Delete(_dir);

    [Fact]
    public void Default_selection_is_Balanced_and_autostart_on()
    {
        Assert.Equal(PresetKind.Balanced, _vm.Selected);
        Assert.True(_vm.Autostart);
    }

    [Fact]
    public void Offers_four_presets_with_descriptions()
    {
        Assert.Equal([PresetKind.Relaxed, PresetKind.Balanced, PresetKind.Strict, PresetKind.Custom], _vm.Presets.Select(p => p.Kind));
        Assert.All(_vm.Presets, p => { Assert.False(string.IsNullOrWhiteSpace(p.Description)); Assert.False(string.IsNullOrWhiteSpace(p.Details)); });
    }

    [Fact]
    public void Finish_saves_selected_preset()
    {
        _vm.Selected = PresetKind.Strict;
        _vm.Finish();
        Assert.Equal(PresetFactory.Build(PresetKind.Strict).Rules, _rules.Current!.Rules);
        Assert.True(_settings.OnboardingDone);
        Assert.True(_store.Load().OnboardingDone);
        Assert.False(_vm.OpenRulesAfter);
    }

    [Fact]
    public void Finish_custom_saves_balanced_copy_and_opens_rules_page_flag()
    {
        _vm.Selected = PresetKind.Custom;
        _vm.Finish();
        Assert.Equal(PresetKind.Custom, _rules.Current!.Preset);
        Assert.Equal(PresetFactory.Build(PresetKind.Balanced).Rules, _rules.Current.Rules);
        Assert.True(_vm.OpenRulesAfter);
    }

    [Fact]
    public void Finish_applies_autostart_choice()
    {
        _vm.Autostart = false;
        _vm.Finish();
        Assert.Equal([false], _autostartCalls);
        Assert.False(_settings.Autostart);
    }

    [Fact]
    public void Next_and_Back_move_between_three_steps()
    {
        Assert.Equal(0, _vm.Step);
        _vm.Next(); _vm.Next(); _vm.Next();
        Assert.Equal(2, _vm.Step);
        Assert.True(_vm.IsLastStep);
        _vm.Back(); _vm.Back(); _vm.Back();
        Assert.Equal(0, _vm.Step);
    }
}
