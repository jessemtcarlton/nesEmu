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
    /// <summary>Players 3 and 4 (gamepads assigned to those slots; only used with a Four Score / Famicom 4-player adapter).</summary>
    public volatile int Pad3, Pad4;
    /// <summary>Held turbo buttons: on-screen (player 1, bit0 = A, bit1 = B) and gamepad (2 bits per player slot).</summary>
    public volatile int TurboTouch, TurboPad;
    /// <summary>On-screen microphone button held.</summary>
    public volatile bool Mic;
    /// <summary>Microphone hotkey held on a controller / keyboard.</summary>
    public volatile bool PadMic;
    /// <summary>Fast-forward toggled on by the "Fast forward (toggle)" hotkey.</summary>
    public volatile bool FastForwardLatched;
    /// <summary>Power Pad mat buttons held on the on-screen grid (bit n = button n+1).</summary>
    public volatile int PowerPad;
    /// <summary>Arkanoid: finger position 0-255 (consumed by the emulation thread, -1 = none) and tap button.</summary>
    public int PaddleTouch = -1;
    public volatile bool PaddleButtonTouch;
    public int Turbo => TurboTouch | TurboPad;
    public bool FastForwardHeld => FastForward || PadFastForward || FastForwardLatched;
    public bool RewindHeld => Rewind || PadRewind;
    public byte Combined => (byte)(Touch | Keys | Axes);
}
