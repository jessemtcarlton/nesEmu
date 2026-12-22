namespace NesEmu;

/// <summary>
/// What the emulation host needs from the operating system and the window toolkit: the keyboard and mouse, whether one of the
/// app's windows is in front, the controllers, the sound device, the webcam, the video encoder and the compositor's clock. The Windows app implements it with Win32 and XInput / Raw Input
/// (src/NesEmu/WindowsPlatform.cs), the cross-platform app with Avalonia and SDL (src/BeamRacer.Avalonia). Members are called
/// on the emulation thread unless they say otherwise, so they must not block.
/// </summary>
public interface IHostPlatform
{
    /// <summary>The keyboard and mouse buttons by Windows virtual-key code (<see cref="Vk"/>), as they are now.</summary>
    KeyReader Keys { get; }

    /// <summary>One of the app's windows is in front: keys and the mouse count only then (controllers may also count in the
    /// background, a setting).</summary>
    bool AppActive();

    /// <summary>The mouse pointer in screen pixels (MBC7 tilt by mouse); false when it is not known.</summary>
    bool CursorPosition(out int x, out int y);

    /// <summary>The controllers.</summary>
    IPadBackend Pads { get; }

    /// <summary>The keyboard by key position, for emulated computer keyboards.</summary>
    IPositionalKeys PositionalKeys { get; }

    /// <summary>Opens the sound device near <paramref name="preferredRate"/> (the device may choose its own rate). Throws when
    /// there is none; the host then runs silent. Called once, at start.</summary>
    IHostAudio OpenAudio(int preferredRate);

    /// <summary>The webcam for the Game Boy Camera, closed until it is first read.</summary>
    IHostCamera CreateCamera(int width, int height);

    /// <summary>An H.264 + AAC MP4 writer for video recording (NesCore.Video.VideoRecorder feeds it). Throws
    /// <see cref="NotSupportedException"/> when the platform has no encoder.</summary>
    NesCore.Video.IVideoSink CreateVideoWriter(string path);

    /// <summary>The desktop compositor's refresh rate now (Windows: DWM's timing), for variable-refresh detection; false when
    /// it is not known.</summary>
    bool CompositorRefresh(out double hz);
}
