using System.Runtime.InteropServices;
using Dysk.Core.Collection;

namespace Dysk.Core.Common;

/// <summary>Cheap process lookups that work for most processes when elevated (PROCESS_QUERY_LIMITED_INFORMATION).</summary>
public static partial class ProcessQuery
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    public static string? TryGetImagePath(int pid)
    {
        if (pid is 0 or 4) return null;
        var h = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (h == 0) return null;
        try
        {
            var buf = new char[1024];
            uint size = (uint)buf.Length;
            return QueryFullProcessImageNameW(h, 0, buf, ref size) ? new string(buf, 0, (int)size) : null;
        }
        finally { CloseHandle(h); }
    }

    public static DateTimeOffset? TryGetStartTime(int pid)
    {
        if (pid is 0 or 4) return DateTimeOffset.UnixEpoch;
        var h = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (h == 0) return null;
        try
        {
            return GetProcessTimes(h, out var creation, out _, out _, out _)
                ? DateTimeOffset.FromFileTime(creation).ToUniversalTime()
                : null;
        }
        finally { CloseHandle(h); }
    }

    /// <summary>Snapshot of a running process, or null if it is gone / inaccessible.</summary>
    public static ProcessInfo? TryGet(int pid, string? fallbackName = null)
    {
        var start = TryGetStartTime(pid);
        if (start is null) return null;
        var path = pid switch { 0 => "Idle", 4 => "System", _ => TryGetImagePath(pid) ?? fallbackName };
        return path is null ? null : new ProcessInfo(pid, path, start.Value);
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(nint process, uint flags, [Out] char[] buffer, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(nint process, out long creation, out long exit, out long kernel, out long user);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint handle);
}
