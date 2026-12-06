using Dysk.App.Alerts;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.App.Tests.Alerts;

public sealed class ToastButtonsTests
{
    private static string[] Actions(ActionKind effective, MatchKind match = MatchKind.Name, bool critical = false) =>
        ToastService.Buttons(effective, match, critical).Select(b => b.Action).ToArray();

    [Theory]
    [InlineData(ActionKind.Kill, "kill")]
    [InlineData(ActionKind.Suspend, "suspend")]
    public void Kill_or_suspend_rule_asks_with_a_confirm_button(ActionKind kind, string confirm)
    {
        Assert.Equal([confirm, "ignore", "allow"], Actions(kind));
        Assert.DoesNotContain("undo", Actions(kind));
    }

    [Fact]
    public void Automatic_priority_or_cap_offers_undo() =>
        Assert.Equal(["undo", "allow"], Actions(ActionKind.LowerIoPriority));

    [Fact]
    public void Plain_alert_offers_throttle_and_kill_unless_critical()
    {
        Assert.Equal(["ignore", "allow", "throttle", "kill", "makerule"], Actions(ActionKind.Alert));
        Assert.Equal(["ignore", "allow", "makerule"], Actions(ActionKind.Alert, critical: true));
    }

    [Fact]
    public void Folder_alert_only_ignores_or_allows() =>
        Assert.Equal(["ignore", "allow"], Actions(ActionKind.Alert, MatchKind.Folder));
}
