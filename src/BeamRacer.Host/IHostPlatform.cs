namespace NesEmu;

/// <summary>
/// What the emulation host needs from the operating system and the window toolkit: the keyboard and mouse, whether one of the
/// app's windows is in front, and the controllers. The Windows app implements it with Win32 and XInput / Raw Input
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
}
