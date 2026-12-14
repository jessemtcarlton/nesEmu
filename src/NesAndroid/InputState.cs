namespace NesAndroid;

/// <summary>Merges touch, keyboard/gamepad-button and gamepad-axis button masks (bits as in NesCore.Controller).</summary>
public sealed class InputState
{
    public volatile int Touch;
    public volatile int Keys;
    public volatile int Axes;
    /// <summary>On-screen rewind button held.</summary>
    public volatile bool Rewind;
    /// <summary>Player 2 button mask (gamepad assigned to P2).</summary>
    public volatile int Pad2;
    /// <summary>Rewind held on a gamepad.</summary>
    public volatile bool PadRewind;
    /// <summary>On-screen / gamepad fast-forward (hold).</summary>
    public volatile bool FastForward, PadFastForward;
    public bool FastForwardHeld => FastForward || PadFastForward;
    public bool RewindHeld => Rewind || PadRewind;
    public byte Combined => (byte)(Touch | Keys | Axes);
}
