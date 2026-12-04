using System.Diagnostics;

namespace Dysk.App.Services;

/// <summary>Start with Windows via a scheduled task (at logon, highest privileges) so there is no UAC prompt each login.</summary>
public static class Autostart
{
    private const string TaskName = "Dysk";

    public static IReadOnlyList<string> BuildCreateArgs(string exePath) =>
        ["/Create", "/TN", TaskName, "/TR", $"\"{exePath}\" --tray", "/SC", "ONLOGON", "/RL", "HIGHEST", "/F"];

    public static IReadOnlyList<string> BuildDeleteArgs() => ["/Delete", "/TN", TaskName, "/F"];

    public static bool Enable(string exePath) => Run(BuildCreateArgs(exePath)) == 0;
    public static bool Disable() => Run(BuildDeleteArgs()) == 0;
    public static bool IsEnabled() => Run(["/Query", "/TN", TaskName]) == 0;

    private static int Run(IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo("schtasks.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.WaitForExit(10_000);
        return p.HasExited ? p.ExitCode : -1;
    }
}
