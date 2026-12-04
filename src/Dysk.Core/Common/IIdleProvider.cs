using System.Runtime.InteropServices;

namespace Dysk.Core.Common;

public interface IIdleProvider
{
    TimeSpan SinceLastInput { get; }
}

/// <summary>Time since last keyboard/mouse input in the interactive session (GetLastInputInfo).</summary>
public sealed partial class Win32IdleProvider : IIdleProvider
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    public TimeSpan SinceLastInput
    {
        get
        {
            var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
            uint idleMs = unchecked((uint)Environment.TickCount - info.Time);
            return TimeSpan.FromMilliseconds(idleMs);
        }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInputInfo info);
}
