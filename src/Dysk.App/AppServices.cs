using Dysk.App.Services;
using Dysk.App.Tray;
using Dysk.Core;

namespace Dysk.App;

/// <summary>Tiny service locator: the app has one monitor, one settings store, one tray.</summary>
internal static class AppServices
{
    public static DyskMonitor Monitor { get; set; } = null!;
    public static SettingsStore SettingsStore { get; set; } = null!;
    public static AppSettings Settings { get; set; } = new();
    public static TrayIcon? Tray { get; set; }
    public static MainWindow? Main { get; set; }

    /// <summary>Alert bookkeeping for the tray colour.</summary>
    public static DateTimeOffset? LastAlertAt { get; set; }
    public static DateTimeOffset? AcknowledgedAt { get; set; }

    public static void SaveSettings() => SettingsStore.Save(Settings);
}
