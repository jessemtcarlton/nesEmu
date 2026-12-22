namespace NesCore.Systems;

/// <summary>
/// A console that can show a picture to each eye: the Virtual Boy (two displays, both eyes every frame) and the consoles with
/// shutter glasses (the Famicom 3D System, the Master System's 3-D glasses), whose games show the eyes on alternate frames.
/// Hosts use it for the 3-D views (anaglyph, one eye, side by side, cross-eye: <see cref="Display.StereoComposer"/>), the VR
/// headset and the Cardboard viewer. The eye pictures are presentation, not emulated state: <see cref="IConsoleCore.FrameBuffer"/>
/// stays what the console sends to its screen, so movies, netplay and recordings do not depend on the 3-D view.
/// Same threading as <see cref="IConsoleCore"/>: read between frames under the host's emulation lock.
/// </summary>
public interface IStereoCore
{
    /// <summary>The game shows two eye pictures now: the Virtual Boy whenever a game is loaded; a shutter-glasses game while it
    /// drives the glasses (it alternated the shutters within the last <see cref="ShutterGlasses.ActiveFrames"/> frames).</summary>
    bool StereoActive { get; }

    /// <summary>The eye the last frame was for (<see cref="StereoEye.None"/> when the game does not drive glasses).</summary>
    StereoEye LastFrameEye { get; }

    /// <summary>Width and height of one eye's picture.</summary>
    int EyeWidth { get; }
    int EyeHeight { get; }

    /// <summary>The last picture <paramref name="eye"/> (<see cref="StereoEye.Left"/> or <see cref="StereoEye.Right"/>) saw:
    /// 0xAARRGGBB, <see cref="EyeWidth"/> x <see cref="EyeHeight"/>, rows of <see cref="EyeWidth"/>. Black before the first frame for
    /// that eye.</summary>
    ReadOnlySpan<uint> EyePicture(StereoEye eye);

    /// <summary>The eye pictures are one colour's brightness in the red channel (the Virtual Boy's red LEDs): an anaglyph takes
    /// the red channel as each eye's brightness instead of the colour picture's luma.</summary>
    bool EyesAreRedMonochrome { get; }
}
