namespace NesCore.Sensors;

/// <summary>
/// Where a tilt cartridge's accelerometer reading comes from (a phone's gravity sensor, a gamepad stick, the mouse, keys).
/// The host samples it once per frame and puts the result in the frame's input (<see cref="TiltReading"/>), so movies,
/// netplay and rollback carry it like a button.
/// </summary>
public interface ITiltSource
{
    /// <summary>The acceleration the console feels now, in g, along the screen's axes (see <see cref="TiltReading"/>).</summary>
    TiltReading Read();
}
