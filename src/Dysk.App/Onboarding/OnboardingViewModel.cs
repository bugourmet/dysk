using CommunityToolkit.Mvvm.ComponentModel;
using Dysk.App.Services;
using Dysk.Core.Rules;

namespace Dysk.App.Onboarding;

public sealed record PresetCard(PresetKind Kind, string Title, string Description, string Details, bool Recommended);

public sealed partial class OnboardingViewModel(RuleStore rules, SettingsStore store, AppSettings settings, Func<bool, bool> applyAutostart) : ObservableObject
{
    public const int StepCount = 3;

    public IReadOnlyList<PresetCard> Presets { get; } =
    [
        new(PresetKind.Relaxed, "Relaxed", "Only flags extreme cases. Good if you just want to hear about runaway apps.",
            "Alerts when an app writes over 50 GB in a day, or over 20 MB/s for 10 minutes. Never acts on its own.", false),
        new(PresetKind.Balanced, "Balanced", "Catches silent background writers like the Razer and GPU-driver bugs without nagging you.",
            "Alerts over 10 GB a day, or over 5 MB/s for 5 minutes while you're away. Known offenders are flagged early (2 GB a day).", true),
        new(PresetKind.Strict, "Strict — SSD guardian", "For squeezing every terabyte of life out of an SSD.",
            "Alerts over 3 GB a day. Known offenders automatically get their disk priority lowered, and you're told.", false),
        new(PresetKind.Custom, "Custom", "Start from Balanced and edit every rule yourself.",
            "Opens the rule editor after setup.", false),
    ];

    [ObservableProperty]
    private PresetKind _selected = PresetKind.Balanced;

    [ObservableProperty]
    private bool _autostart = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLastStep), nameof(IsFirstStep))]
    private int _step;

    public bool IsFirstStep => Step == 0;
    public bool IsLastStep => Step == StepCount - 1;

    /// <summary>True after Finish when the user chose Custom: the app should open the Rules page.</summary>
    public bool OpenRulesAfter { get; private set; }

    public void Next() => Step = Math.Min(Step + 1, StepCount - 1);
    public void Back() => Step = Math.Max(Step - 1, 0);

    public void Finish()
    {
        rules.Save(PresetFactory.Build(Selected));
        applyAutostart(Autostart);
        settings.Autostart = Autostart;
        settings.OnboardingDone = true;
        store.Save(settings);
        OpenRulesAfter = Selected == PresetKind.Custom;
    }
}
