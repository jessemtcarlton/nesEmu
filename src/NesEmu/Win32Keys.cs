using System.Runtime.InteropServices;

namespace NesEmu;

/// <summary>Keyboard and mouse buttons through GetAsyncKeyState, and which window is in front.</summary>
public sealed class Win32Keys : KeyReader
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    public static readonly Win32Keys Instance = new();
    public override bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>One of this process's windows is in front.</summary>
    public static bool AppActive()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return false;
        _ = GetWindowThreadProcessId(h, out uint pid); // returns the thread id; pid is 0 on failure, which never matches
        return pid == (uint)Environment.ProcessId;
    }
}
