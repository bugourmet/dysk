using Dysk.App.Tray;
using Xunit;

namespace Dysk.App.Tests.Services;

public sealed class TrayStateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Green_when_nothing_happening() =>
        Assert.Equal(TrayState.Ok, TrayStateRules.Compute(false, null, null, Now));

    [Fact]
    public void Amber_when_collector_faulted() =>
        Assert.Equal(TrayState.Warning, TrayStateRules.Compute(true, null, null, Now));

    [Fact]
    public void Red_for_unacknowledged_alert_within_1h_even_if_faulted() =>
        Assert.Equal(TrayState.Alert, TrayStateRules.Compute(true, Now.AddMinutes(-59), null, Now));

    [Fact]
    public void Alert_older_than_1h_is_not_red() =>
        Assert.Equal(TrayState.Ok, TrayStateRules.Compute(false, Now.AddMinutes(-61), null, Now));

    [Fact]
    public void Acknowledged_alert_is_not_red() =>
        Assert.Equal(TrayState.Ok, TrayStateRules.Compute(false, Now.AddMinutes(-5), Now.AddMinutes(-1), Now));

    [Fact]
    public void Tooltip_is_trimmed_to_127_chars()
    {
        var text = TrayStateRules.Tooltip(TrayState.Ok, new string('x', 300) + ".exe", 3.14159);
        Assert.True(text.Length <= 127);
        Assert.StartsWith("Dysk", text);
    }

    [Fact]
    public void Tooltip_names_top_writer_and_rate()
    {
        Assert.Equal("Dysk — top writer: hog.exe 3.1 MB/s", TrayStateRules.Tooltip(TrayState.Ok, @"C:\x\hog.exe", 3.14159));
    }
}
