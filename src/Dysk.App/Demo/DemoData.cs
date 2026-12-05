using Dysk.Core.Collection;
using Dysk.Core.Rules;
using Dysk.Core.Smart;
using Dysk.Core.Storage;

namespace Dysk.App.Demo;

/// <summary>One synthetic app for demo mode. Rates in MB/s.</summary>
public sealed record DemoApp(int Pid, string Exe, double WriteMBps, double ReadMBps, string File);

/// <summary>
/// Synthetic, neutral data for screenshots and UI work (DYSK_DEMO=1). No real machine data: user folder is "demo".
/// </summary>
public static class DemoData
{
    private const double MB = 1024 * 1024;

    public static IReadOnlyList<DemoApp> Apps { get; } =
    [
        new(4120, @"C:\Program Files (x86)\Razer\Razer Audio\RzAppEngine.exe", 0.62, 0.02, @"C:\ProgramData\Razer\Audio\Logs\RzAppEngine.log"),
        new(4, "System", 1.35, 0.05, @"C:\Windows\System32\AMD\MmdDumps\R-gpu-0-g4-c199.log"),
        new(7312, @"C:\Program Files\Mozilla Firefox\firefox.exe", 0.31, 0.9, @"C:\Users\demo\AppData\Roaming\Mozilla\Firefox\Profiles\demo.default\sessionstore-backups\recovery.jsonlz4"),
        new(2264, @"C:\Windows\System32\DriverStore\FileRepository\nv_dispi.inf_amd64\Display.NvContainer\NVDisplay.Container.exe", 0.09, 0.01, @"C:\ProgramData\NVIDIA Corporation\NvContainer\logs\NvContainer.log"),
        new(9020, @"C:\Program Files (x86)\Steam\steam.exe", 0.05, 6.4, @"D:\SteamLibrary\steamapps\downloading\game.vpk"),
        new(5508, @"C:\Users\demo\AppData\Local\Programs\Microsoft VS Code\Code.exe", 0.04, 0.3, @"C:\Users\demo\AppData\Roaming\Code\User\globalStorage\state.vscdb"),
        new(1880, @"C:\Windows\System32\SearchIndexer.exe", 0.02, 1.1, @"C:\ProgramData\Microsoft\Search\Data\Applications\Windows\Windows.edb"),
    ];

    /// <summary>Per-minute history for the last 24 h, with a gentle daily curve so charts aren't flat.</summary>
    public static IReadOnlyList<MinuteRollup> History(DateTimeOffset now)
    {
        var start = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, TimeSpan.Zero).AddHours(-24);
        var list = new List<MinuteRollup>();
        for (int m = 0; m < 24 * 60; m++)
        {
            var minute = start.AddMinutes(m);
            double curve = 0.75 + 0.35 * Math.Sin(m / 1440.0 * 2 * Math.PI) + 0.1 * Math.Sin(m / 37.0);
            foreach (var a in Apps.Where(a => a.Exe != "System" || m > 18 * 60)) // driver dumps started 6 h ago
            {
                long w = (long)(a.WriteMBps * curve * 60 * MB), r = (long)(a.ReadMBps * curve * 60 * MB);
                list.Add(new MinuteRollup(minute, a.Exe, r, w, [(a.File, w)]));
            }
        }
        return list;
    }

    public static IReadOnlyList<AlertRecord> Alerts(DateTimeOffset now) =>
    [
        new(0, now.AddHours(-5).AddMinutes(-12), "balanced-rzappengine.exe-24h", "Razer RzAppEngine.exe: alert over 2 GB in 24 h",
            Apps[0].Exe, ActionKind.Alert, "wrote 2 GB in 24 h (limit 2 GB)", null),
        new(0, now.AddHours(-3).AddMinutes(-40), "balanced-folder-amd-driver-dumps-rate", "AMD driver dumps: alert over 2 MB/s for 3 min",
            "System", ActionKind.Alert, @"wrote 2.4 MB/s for 3 min (limit 2 MB/s) into C:\Windows\System32\AMD\MmdDumps", null),
        new(0, now.AddMinutes(-55), "balanced-folder-amd-driver-dumps-24h", "AMD driver dumps: alert over 1 GB written in 24 h",
            "System", ActionKind.Alert, @"wrote 1.1 GB in 24 h (limit 1 GB) into C:\Windows\System32\AMD\MmdDumps", null),
    ];

    public static IReadOnlyList<DriveWear> Drives { get; } =
    [
        new("disk0", "Samsung SSD 990 PRO 2TB", true, 48.214, null),
        new("disk1", "Samsung SSD 870 EVO 1TB", false, 12.402, null),
        new("disk2", "WDC WD20EZBX-00AYRA0", false, null, DriveWearReader.NoTotalMessage(true, true, [])),
    ];

    public static Dictionary<string, double> RatedTbw { get; } = new() { ["disk0"] = 1200, ["disk1"] = 600 };

    /// <summary>Wear a day ago, so the drive cards show a 24 h delta.</summary>
    public static IReadOnlyList<DriveWearSample> WearHistory(DateTimeOffset now) =>
    [
        new(now.AddHours(-25), "disk0", Drives[0].Model, 48.214 - 0.061),
        new(now.AddHours(-25), "disk1", Drives[1].Model, 12.402 - 0.004),
    ];
}

public sealed class DemoWear : IDriveWearReader
{
    public IReadOnlyList<DriveWear> ReadAll() => DemoData.Drives;
}
