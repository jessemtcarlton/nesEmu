using GbCore;
using NesCore.Sensors;
using NesEmu.Video;

namespace NesEmu;

// Game Boy cartridges with sensors: the Game Boy Camera's picture source (webcam, picture file or test pattern, through the shared
// NesCore.Sensors.CameraFeed rules for netplay and movies) and the MBC7's tilt (keys, a stick or the mouse, put into each frame's
// input so movies and netplay carry it).
public sealed partial class EmulatorHost
{
    /// <summary>The picture source camera games get (fields set by the window from the settings).</summary>
    public readonly CameraFeed CameraFeed = new();
    /// <summary>The webcam (opened when a camera game first takes a picture).</summary>
    public readonly MfCamera Webcam = new(PocketCameraSize.Width, PocketCameraSize.Height);
    TiltInput? _tilt;
    /// <summary>Tilt from keys, a stick or the mouse (MBC7 games).</summary>
    public TiltInput Tilt => _tilt ??= new TiltInput(_input) { Extra = PadMotion };
    PadMotionTilt? _padMotion;
    /// <summary>Tilt from player 1's controller motion sensor (PlayStation pads), added to <see cref="Tilt"/>.</summary>
    public PadMotionTilt PadMotion => _padMotion ??= new PadMotionTilt(_input);

    /// <summary>The webcam is open (status bar indicator).</summary>
    public bool CameraInUse => Webcam.Running;

    /// <summary>Connects the camera feed to the Game Boy for a newly loaded game (EmuLock).</summary>
    void AttachSensors()
    {
        CameraFeed.Device = Webcam;
        CameraFeed.Movies = Movies;
        CameraFeed.Core = Gb;
        CameraFeed.ResetNotices();
        if (!_feedHooked) { CameraFeed.Notice += m => Notice?.Invoke(m); _feedHooked = true; }
        Gb.CameraSource = CameraFeed;
    }
    bool _feedHooked;

    /// <summary>Closes the webcam (another game, window minimised, exit). The next picture a camera game takes opens it again.</summary>
    public void ReleaseCamera() => Webcam.Stop();

    /// <summary>The frame's tilt for a tilt cartridge, level otherwise (emulation thread).</summary>
    void AddTilt(ref NesCore.Systems.InputFrame frame)
    {
        if (GbActive && Gb.HasTilt) GbInputLayout.SetTilt(ref frame, Tilt.Read());
        CameraFeed.Netplay = Netplay != null;
    }
}

/// <summary>The Game Boy Camera's picture size.</summary>
static class PocketCameraSize
{
    public const int Width = GbCore.Mbcs.PocketCamera.Width, Height = GbCore.Mbcs.PocketCamera.Height;
}
