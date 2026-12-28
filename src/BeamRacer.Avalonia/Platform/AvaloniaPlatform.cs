using NesCore.Video;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The emulation host's view of the machine in the cross-platform app (<see cref="IHostPlatform"/>): keys as the window saw
/// them (<see cref="KeyState"/>, with the pointer's place for mouse tilt), SDL controllers (<see cref="SdlPads"/>) and sound
/// (<see cref="SdlAudio"/>), and on Windows Media Foundation's video encoder. No webcam or compositor clock yet (docs/AVALONIA.md, parity checklist).
/// </summary>
sealed class AvaloniaPlatform : IHostPlatform, IDisposable
{
    readonly Func<int, IHostAudio>? _audio;

    /// <summary>Keys and the window's focus, fed by the main window.</summary>
    public KeyState KeyBoard { get; } = new();
    public SdlPads Controllers { get; }

    public AvaloniaPlatform(bool allowDeviceOutput, Func<int, IHostAudio>? audio)
    {
        _audio = audio;
        Controllers = new SdlPads(allowDeviceOutput);
    }

    public KeyReader Keys => KeyBoard;
    public bool AppActive() => KeyBoard.WindowActive;
    public bool CursorPosition(out int x, out int y) => KeyBoard.Cursor(out x, out y); // mouse tilt: moves from where the hold key went down
    public IPadBackend Pads => Controllers;
    public IPositionalKeys PositionalKeys => KeyBoard;
    public IHostAudio OpenAudio(int preferredRate) => _audio != null ? _audio(preferredRate) : new SdlAudio(preferredRate);
    public IHostCamera CreateCamera(int width, int height) => new NoCamera();
    public IVideoSink CreateVideoWriter(string path) => OperatingSystem.IsWindows()
        ? new NesEmu.Video.MfVideoWriter(path) // Media Foundation's H.264 / AAC encoders, shared with the Windows app
        : throw new NotSupportedException("This app has no video encoder on Linux or macOS yet; video recording works on Windows.");
    public bool CompositorRefresh(out double hz) { hz = 0; return false; }

    public void Dispose() => Controllers.Dispose();
}
