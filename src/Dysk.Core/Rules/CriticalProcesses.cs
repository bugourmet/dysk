namespace Dysk.Core.Rules;

/// <summary>Processes Dysk must never act on (alerts only): Windows core processes and Dysk itself.</summary>
public static class CriticalProcesses
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Memory Compression", "Secure System",
        "csrss.exe", "wininit.exe", "smss.exe", "services.exe", "lsass.exe", "winlogon.exe", "lsaiso.exe",
    };

    public static bool IsCritical(string exePath, int pid) =>
        pid is 0 or 4 || pid == Environment.ProcessId || Names.Contains(Path.GetFileName(exePath));

    public static bool IsCritical(string exePath, IEnumerable<int> pids) =>
        Names.Contains(Path.GetFileName(exePath)) || pids.Any(p => IsCritical(exePath, p));
}
