namespace NesAndroid;

/// <summary>Merges touch, keyboard/gamepad-button and gamepad-axis button masks (the running console's pad bits: NesCore.Controller
/// for the NES and the Game Boy, the Super NES's 12 and the GBA's 10 for those; see InputSettings.ActionBit).</summary>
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
    /// <summary>The PlayStation's sticks of players 1 and 2 (InputOutput.Sticks1 / Sticks2).</summary>
    public volatile int Sticks1, Sticks2;
    /// <summary>Players 5-8's buttons (index 0 = player 5), for the multitaps.</summary>
    public readonly int[] MorePads = new int[4];
    /// <summary>The Jissen Mahjong controller's held buttons (NesCore.JissenMahjong.Buttons bits), from player 1's bindings while it is plugged in.</summary>
    public volatile int Mahjong;
    /// <summary>Held turbo buttons: on-screen (player 1, bit0 = A, bit1 = B) and gamepad (2 bits per player slot).</summary>
    public volatile int TurboTouch, TurboPad;
    /// <summary>On-screen microphone button held.</summary>
    public volatile bool Mic;
    /// <summary>Microphone hotkey held on a controller / keyboard.</summary>
    public volatile bool PadMic;
    /// <summary>Fast-forward toggled on by the "Fast-forward (toggle)" hotkey.</summary>
    public volatile bool FastForwardLatched;
    /// <summary>Power Pad mat buttons held on the on-screen grid (bit n = button n+1).</summary>
    public volatile int PowerPad;
    /// <summary>Arkanoid: finger position 0-255 (consumed by the emulation thread, -1 = none) and tap button.</summary>
    public int PaddleTouch = -1;
    public volatile bool PaddleButtonTouch;
    /// <summary>On-screen fast-forward / rewind button locked on by sliding the finger up off it (TouchControlsView, TouchLatch).
    /// Cleared by <see cref="ReleaseLocks"/>: pause, menu, game / state load, netplay.</summary>
    public volatile bool FastForwardLock, RewindLock;
    /// <summary>Called (on the thread that released) when a lock was cleared outside the overlay, so it redraws the button.</summary>
    public Action? LocksReleased;
    public int Turbo => TurboTouch | TurboPad;
    public bool FastForwardHeld => FastForward || PadFastForward || FastForwardLatched || FastForwardLock;
    public bool RewindHeld => Rewind || PadRewind || RewindLock;

    /// <summary>Releases locked on-screen fast-forward / rewind (any thread).</summary>
    public void ReleaseLocks()
    {
        if (!FastForwardLock && !RewindLock) return;
        FastForwardLock = RewindLock = false;
        LocksReleased?.Invoke();
    }

    /// <summary>Releases a locked on-screen rewind button only (rewind not available right now).</summary>
    public void ReleaseRewindLock()
    {
        if (!RewindLock) return;
        RewindLock = false;
        LocksReleased?.Invoke();
    }
    public int Combined => Touch | Keys | Axes;
}
