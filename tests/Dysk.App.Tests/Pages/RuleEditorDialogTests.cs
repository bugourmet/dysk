using Dysk.App.Pages;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.App.Tests.Pages;

public sealed class RuleEditorDialogTests
{
    internal static void OnSta(Action a)
    {
        Exception? error = null;
        var t = new Thread(() => { try { a(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Exception("STA action failed", error);
    }

    [Fact]
    public void New_rule_dialog_opens()
    {
        OnSta(() => _ = new RuleEditorDialog(new RuleEditorModel(), true));
    }

    [Fact]
    public void Edit_dialog_opens_for_every_preset_rule()
    {
        OnSta(() =>
        {
            foreach (var kind in new[] { PresetKind.Relaxed, PresetKind.Balanced, PresetKind.Strict })
                foreach (var r in PresetFactory.Build(kind).Rules)
                    _ = new RuleEditorDialog(RuleEditorModel.FromRule(r), true);
        });
    }
}
