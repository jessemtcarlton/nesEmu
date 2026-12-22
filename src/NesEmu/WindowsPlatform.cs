using System.Runtime.InteropServices;

namespace NesEmu;

/// <summary>The emulation host's view of Windows (<see cref="IHostPlatform"/>): GetAsyncKeyState keys, the foreground window,
/// the cursor position, and XInput / Raw Input controllers (<see cref="InputDevices"/>).</summary>
public sealed class WindowsPlatform : IHostPlatform
{
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point pt);
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }

    /// <summary>The controllers (started by the main window, MainForm.InitInput).</summary>
    public readonly InputDevices Devices = new();

    public KeyReader Keys => Win32Keys.Instance;
    public bool AppActive() => Win32Keys.AppActive();
    public bool CursorPosition(out int x, out int y)
    {
        bool ok = GetCursorPos(out var p);
        x = p.X; y = p.Y;
        return ok;
    }
    public IPadBackend Pads => Devices;
}
