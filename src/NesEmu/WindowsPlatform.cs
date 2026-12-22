using System.Runtime.InteropServices;

namespace NesEmu;

/// <summary>The emulation host's view of Windows (<see cref="IHostPlatform"/>): GetAsyncKeyState keys, the foreground window,
/// the cursor position, XInput / Raw Input controllers (<see cref="InputDevices"/>), keys by position (<see cref="HidKeyboard"/>),
/// WASAPI / waveOut sound (<see cref="AudioOutput"/>), the Media Foundation webcam and video writer, and DWM's clock.</summary>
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
    public IPositionalKeys PositionalKeys { get; } = new HidPositions();
    public IHostAudio OpenAudio(int preferredRate) => new AudioOutput(preferredRate);
    public IHostCamera CreateCamera(int width, int height) => new Video.MfCamera(width, height);
    public NesCore.Video.IVideoSink CreateVideoWriter(string path) => new Video.MfVideoWriter(path);
    public bool CompositorRefresh(out double hz) => DisplayTiming.DwmVBlank(out _, out _, out hz);

    sealed class HidPositions : IPositionalKeys
    {
        public int[] Ids => HidKeyboard.Ids;
        public bool Down(int id) => HidKeyboard.Down(id);
        public int VirtualKey(int id) => HidKeyboard.VirtualKey(id);
    }
}
