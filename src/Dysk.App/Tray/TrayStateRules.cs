using System.Globalization;

namespace Dysk.App.Tray;

public enum TrayState { Ok, Warning, Alert }

public static class TrayStateRules
{
    /// <summary>Red: unacknowledged alert in the last hour. Amber: collector faulted. Else green.</summary>
    public static TrayState Compute(bool collectorFaulted, DateTimeOffset? lastAlert, DateTimeOffset? acknowledged, DateTimeOffset now)
    {
        if (lastAlert is { } a && now - a <= TimeSpan.FromHours(1) && (acknowledged is null || acknowledged < a)) return TrayState.Alert;
        return collectorFaulted ? TrayState.Warning : TrayState.Ok;
    }

    /// <summary>NotifyIcon.Text is limited to 127 characters.</summary>
    public static string Tooltip(TrayState state, string? topExe, double topMBps)
    {
        var prefix = state switch { TrayState.Alert => "Dysk — alert", TrayState.Warning => "Dysk — not monitoring", _ => "Dysk" };
        var text = topExe is null ? prefix : $"{prefix} — top writer: {Path.GetFileName(topExe)} {topMBps.ToString("0.#", CultureInfo.InvariantCulture)} MB/s";
        return text.Length <= 127 ? text : text[..124] + "...";
    }
}
