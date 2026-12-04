using System.Runtime.InteropServices;

namespace Dysk.Core.Actions;

internal static partial class Native
{
    public const uint ProcessTerminate = 0x0001;
    public const uint ProcessSetQuota = 0x0100;
    public const uint ProcessSetInformation = 0x0200;
    public const uint ProcessQueryInformation = 0x0400;
    public const uint ProcessSuspendResume = 0x0800;
    public const uint ProcessQueryLimitedInformation = 0x1000;
    public const int ProcessIoPriorityClass = 33;
    public const uint JobObjectIoRateControlEnable = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    public struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct JobIoRateControl
    {
        public long MaxIops;
        public long MaxBandwidth;
        public long ReservationIops;
        public nint VolumeName;
        public uint BaseIoSize;
        public uint ControlFlags;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool TerminateProcess(nint process, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetProcessIoCounters(nint process, out IoCounters counters);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateJobObjectW(nint attributes, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AssignProcessToJobObject(nint job, nint process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial uint SetIoRateControlInformationJobObject(nint job, ref JobIoRateControl info);

    [LibraryImport("ntdll.dll")]
    public static partial int NtSetInformationProcess(nint process, int infoClass, ref int info, int length);

    [LibraryImport("ntdll.dll")]
    public static partial int NtQueryInformationProcess(nint process, int infoClass, out int info, int length, out int returnLength);

    [LibraryImport("ntdll.dll")]
    public static partial int NtSuspendProcess(nint process);

    [LibraryImport("ntdll.dll")]
    public static partial int NtResumeProcess(nint process);

    public static bool HasExport(string dll, string name) =>
        NativeLibrary.TryLoad(dll, out var h) && NativeLibrary.TryGetExport(h, name, out _);
}
