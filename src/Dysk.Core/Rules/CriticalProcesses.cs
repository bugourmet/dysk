namespace Dysk.Core.Rules;

/// <summary>
/// Processes Dysk must never act on (alerts only): Windows core and service hosts, the shell, audio, servicing,
/// Microsoft Defender, and Dysk itself. Acting on these can hang or break Windows.
/// </summary>
public static class CriticalProcesses
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Memory Compression", "Secure System",
        "csrss.exe", "wininit.exe", "smss.exe", "services.exe", "lsass.exe", "winlogon.exe", "lsaiso.exe",
        "svchost.exe", "dwm.exe", "explorer.exe", "sihost.exe", "fontdrvhost.exe", "audiodg.exe", "spoolsv.exe",
        "TrustedInstaller.exe", "TiWorker.exe", "MsMpEng.exe", "NisSrv.exe", "MpDefenderCoreService.exe",
        "SecurityHealthService.exe",
    };

    public static bool IsCritical(string exePath, int pid) =>
        pid is 0 or 4 || pid == Environment.ProcessId || Names.Contains(Path.GetFileName(exePath));

    public static bool IsCritical(string exePath, IEnumerable<int> pids) =>
        Names.Contains(Path.GetFileName(exePath)) || pids.Any(p => IsCritical(exePath, p));
}
