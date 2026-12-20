using GbCore;
using NesCore.Sensors;
using NesCore.Systems;

namespace NesAndroid;

// Game Boy cartridges with sensors: the Game Boy Camera's picture source (the phone's camera, a chosen picture or the test pattern,
// through the shared NesCore.Sensors.CameraFeed rules for netplay and movies) and the MBC7's tilt from the gravity sensor, put
// into each frame's input so movies and netplay carry it. The activity makes the camera and sensor objects (they need a Context).
public sealed partial class EmulatorHost
{
    /// <summary>The picture source camera games get (fields set by the activity from the settings).</summary>
    public readonly CameraFeed CameraFeed = new();
    /// <summary>The phone's camera (opened when a camera game first takes a picture).</summary>
    public volatile AndroidCamera? Camera;
    /// <summary>The gravity sensor (listened to while a tilt game runs).</summary>
    public volatile AndroidTilt? TiltSensor;
    bool _feedHooked;

    /// <summary>The camera is open (the "camera in use" mark).</summary>
    public bool CameraInUse => Camera?.Running == true;

    /// <summary>Connects the camera feed to the Game Boy for a newly loaded game (EmuLock).</summary>
    void AttachSensors()
    {
        CameraFeed.Device = Camera;
        CameraFeed.Movies = Movies;
        CameraFeed.Core = Gb;
        CameraFeed.ResetNotices();
        if (!_feedHooked) { CameraFeed.Notice += m => Notice?.Invoke(m); _feedHooked = true; }
        Gb.CameraSource = CameraFeed;
    }

    /// <summary>Releases the camera and the tilt sensor (another game, the app in the background); a game that needs them again
    /// opens them again.</summary>
    public void ReleaseSensors()
    {
        Camera?.Close();
        TiltSensor?.Stop();
        Motion?.Stop(); // the Pokémon Mini's shake sensor and vibrator (EmulatorHost.PokemonMini.cs)
    }

    /// <summary>The frame's tilt for a tilt cartridge, level otherwise (emulation thread).</summary>
    void AddTilt(ref InputFrame frame)
    {
        if (GbActive && Gb.HasTilt && TiltSensor is { } t) GbInputLayout.SetTilt(ref frame, t.Read());
        CameraFeed.Netplay = Netplay != null;
    }
}
