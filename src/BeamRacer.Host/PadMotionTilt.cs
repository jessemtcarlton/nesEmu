using NesCore.Sensors;

namespace NesEmu;

/// <summary>
/// Tilt from player 1's controller motion sensor (a DualSense or DualShock 4 sending full reports): the controller is the
/// cartridge. Plugged into <see cref="TiltInput.Extra"/>, so keys, a stick and the mouse still add to it. The first motion
/// sample after <see cref="RequestLevel"/> (and after the controller appears) becomes level: hold the controller the way you
/// want to play and choose Set level. Read on the emulation thread.
/// </summary>
public sealed class PadMotionTilt(Input input) : ITiltSource
{
    readonly PadTilt _tilt = new();
    volatile bool _levelRequested = true;
    /// <summary>Tilt at a full tilt of the controller (sin 90° = 1), in g: the same sensitivity as the keys and stick.</summary>
    public volatile float Gain = 1f;
    /// <summary>Off: the controller's motion is ignored.</summary>
    public volatile bool Enabled = true;
    /// <summary>True while a controller with motion feeds the tilt (for the Tilt controls dialog).</summary>
    public bool Active { get; private set; }

    /// <summary>Takes the controller's next pose as level.</summary>
    public void RequestLevel() => _levelRequested = true;

    public TiltReading Read()
    {
        if (!Enabled || !input.Player1Motion(out var m)) { Active = false; return default; }
        if (!Active) _levelRequested = true; // a controller that just started sending motion: its pose now is level
        Active = true;
        if (_levelRequested && _tilt.SetLevel(m)) _levelRequested = false;
        if (!_tilt.Read(m, out float x, out float y)) return default;
        // PadTilt: y > 0 = the far edge dips; a tilt cartridge's y < 0 = the top edge down (TiltInput's "Tilt up")
        return new TiltReading(x * Gain, -y * Gain);
    }
}
