using NesCore.Video;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The emulation host's view of the machine in the cross-platform app (<see cref="IHostPlatform"/>): keys as the window saw
/// them (<see cref="KeyState"/>, with the pointer's place for mouse tilt), SDL controllers (<see cref="SdlPads"/>) and sound
/// (<see cref="SdlAudio"/>), and on Windows Media Foundation's video encoder and webcam. No compositor clock (docs/AVALONIA.md, parity checklist).
/// </summary>
sealed class AvaloniaPlatform : IHostPlatform, IDisposable
{
    readonly Func<int, IHostAudio>? _audio;
    readonly bool _allowDevices;

    /// <summary>Keys and the window's focus, fed by the main window.</summary>
    public KeyState KeyBoard { get; } = new();
    public SdlPads Controllers { get; }

    public AvaloniaPlatform(bool allowDeviceOutput, Func<int, IHostAudio>? audio)
    {
        _audio = audio;
        _allowDevices = allowDeviceOutput;
        Controllers = new SdlPads(allowDeviceOutput);
    }

    /// <summary>A sound output of its own for the chip studio and the chip debugger's loop; null in a test run (no device).</summary>
    public Func<int, IHostAudio>? ToolAudio => _allowDevices ? rate => new SdlAudio(rate) : null;

    public KeyReader Keys => KeyBoard;
    public bool AppActive() => KeyBoard.WindowActive;
    public bool CursorPosition(out int x, out int y) => KeyBoard.Cursor(out x, out y); // mouse tilt: moves from where the hold key went down
    public IPadBackend Pads => Controllers;
    public IPositionalKeys PositionalKeys => KeyBoard;
    public IHostAudio OpenAudio(int preferredRate) => _audio != null ? _audio(preferredRate) : new SdlAudio(preferredRate);
    /// <summary>Windows: Media Foundation's webcam reader, shared with the Windows app (it opens only when a camera game takes a
    /// picture; a test run never opens it). Linux and macOS: no webcam yet (a picture file or the test pattern).</summary>
    public IHostCamera CreateCamera(int width, int height) => OperatingSystem.IsWindows() && _allowDevices ? new NesEmu.Video.MfCamera(width, height) : new NoCamera();
    public IVideoSink CreateVideoWriter(string path) => OperatingSystem.IsWindows()
        ? new NesEmu.Video.MfVideoWriter(path) // Media Foundation's H.264 / AAC encoders, shared with the Windows app
        : throw new NotSupportedException("This app has no video encoder on Linux or macOS yet; video recording works on Windows.");
    public bool CompositorRefresh(out double hz) { hz = 0; return false; }

    public void Dispose() => Controllers.Dispose();
}
