namespace NesAndroid;

/// <summary>Merges touch, keyboard/gamepad-button and gamepad-axis button masks (bits as in NesCore.Controller).</summary>
public sealed class InputState
{
    public volatile int Touch;
    public volatile int Keys;
    public volatile int Axes;
    public byte Combined => (byte)(Touch | Keys | Axes);
}
