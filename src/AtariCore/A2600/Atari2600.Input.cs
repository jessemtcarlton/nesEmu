using NesCore;

namespace AtariCore;

// The 2600's controllers and console switches. Input frame (Atari2600Platform.Layout): byte 0 / 1 = the left / right joystick
// (Up, Down, Left, Right, Fire, Trigger, Select, Reset: Select and Reset are the console's switches, pressed from either pad),
// bytes 2-5 = paddles 0-3 positions with byte 10 bits 0-3 saying a position is given (otherwise the pads' Left / Right turn the
// paddles), bytes 6-7 / 8-9 = the left / right keypad's 12 keys, byte 10 bits 4-5 = the booster grips' second button. SDK 1.1's
// longer frame (Atari2600Platform.Layout): byte 12 = what the left (low nibble) and right ports hold (0 = the controller the
// settings or the game chose at load), the app's devices after it: paddles 1-4 (bytes 13-20, an axis each), the driving
// controllers (21, 23: dials) and the Trak-Balls (25, 28). The Trak-Ball (CX-22) in its trackball mode: AtariTrackball.
public sealed partial class Atari2600
{
    public const int PaddleBytes = 2, KeypadLeftByte = 6, KeypadRightByte = 8, ExtraByte = 10;
    /// <summary>SDK 1.1 frame bytes: the plugs, the paddles', driving controllers' and Trak-Balls' slots, the frame's size.</summary>
    public const int PlugByte = 12, PaddleSlotBytes = 13, DrivingSlotBytes = 21, TrackballSlotBytes = 25, FrameBytes = 31;

    /// <summary>The controllers in use this frame: the frame's plug, or the load-time choice (<see cref="Left"/>, <see cref="Right"/>).</summary>
    [NonState] public Controller2600 LeftNow, RightNow;
    [NonState] readonly byte[] _tail = new byte[FrameBytes - PlugByte];
    /// <summary>The driving controllers' turns not yet stepped (one Gray-code step a frame, so a poll a frame sees every step).</summary>
    public readonly int[] DrivingTurn = new int[2];
    /// <summary>The Trak-Balls: the counts rolled before this frame, this frame's movement, the ways they roll.</summary>
    public readonly int[] BallX = new int[2], BallY = new int[2], BallDx = new int[2], BallDy = new int[2];
    public readonly bool[] BallRight = [true, true], BallDown = [true, true];
    const byte BitUp = 1, BitDown = 2, BitLeft = 4, BitRight = 8, BitFire = 16, BitTrigger = 32, BitSelect = 64, BitReset = 128;

    public byte Extra;
    public readonly byte[] PaddleGiven = new byte[4];

    public void SetInput(ReadOnlySpan<byte> frame)
    {
        _tail.AsSpan().Clear();
        if (frame.Length > PlugByte) frame[PlugByte..Math.Min(frame.Length, FrameBytes)].CopyTo(_tail);
        LeftNow = PlugController(_tail[0] & 0xF, Left);
        RightNow = PlugController(_tail[0] >> 4, Right);
        Pad0 = frame[0];
        Pad1 = frame[1];
        Extra = frame[ExtraByte];
        for (int i = 0; i < 4; i++) PaddleGiven[i] = (Extra & 1 << i) != 0 ? frame[PaddleBytes + i] : (byte)0;
        Keys0 = (ushort)(frame[KeypadLeftByte] | frame[KeypadLeftByte + 1] << 8);
        Keys1 = (ushort)(frame[KeypadRightByte] | frame[KeypadRightByte + 1] << 8);
    }

    public bool LagFrame => !InputRead;

    /// <summary>A plug's choice (<see cref="Atari2600Platform.PortChoices"/>: 0 automatic, then the controllers in their order).</summary>
    static Controller2600 PlugController(int choice, Controller2600 automatic) =>
        choice >= 1 && choice <= (int)Controller2600.Trackball + 1 ? (Controller2600)(choice - 1) : automatic;

    /// <summary>The controllers the settings or the game chose at load, for the ports' plugs (an ordinary joystick game: no opinion).</summary>
    public IReadOnlyList<int>? SuggestedPlugs() =>
        Left == Controller2600.Joystick && Right == Controller2600.Joystick ? null
            : [Left == Controller2600.Joystick ? -1 : PlugOf(Left), Right == Controller2600.Joystick ? -1 : PlugOf(Right)];

    /// <summary>The plug choice of a controller (for SuggestedPlugs).</summary>
    public static int PlugOf(Controller2600 c) => (int)c + 1;

    byte TailByte(int frameByte) => _tail[frameByte - PlugByte];

    /// <summary>A slot of the app's devices: its value (an axis) or turn (a dial, signed), and its buttons.</summary>
    (int Value, byte Buttons) Slot(int frameByte) => (TailByte(frameByte), TailByte(frameByte + 1));

    /// <summary>Puts the frame's input on the ports.</summary>
    void ApplyInput()
    {
        // paddles: a position from the frame, or turned by the pad's Left / Right (3 steps a frame)
        for (int i = 0; i < 4; i++)
        {
            if ((Extra & 1 << i) != 0) { Paddle[i] = PaddleGiven[i]; continue; }
            if ((i < 2 ? _tail[0] & 0xF : _tail[0] >> 4) == PlugOf(Controller2600.Paddles))
            {
                // the app's paddle: 0 anticlockwise .. 255 clockwise; the knob's resistance grows anticlockwise
                Paddle[i] = (byte)(255 - Slot(PaddleSlotBytes + i * 2).Value);
                continue;
            }
            byte pad = (i & 1) == 0 ? Pad0 : Pad1;
            int p = Paddle[i];
            if ((pad & BitLeft) != 0) p += 3;
            if ((pad & BitRight) != 0) p -= 3;
            Paddle[i] = (byte)Math.Clamp(p, 0, 255);
        }
        for (int i = 0; i < 2; i++)
        {
            byte pad = i == 0 ? Pad0 : Pad1;
            if ((pad & BitLeft) != 0) DrivingPhase[i] = (byte)((DrivingPhase[i] + 3) & 3);
            if ((pad & BitRight) != 0) DrivingPhase[i] = (byte)((DrivingPhase[i] + 1) & 3);
            var c = i == 0 ? LeftNow : RightNow;
            if (c == Controller2600.Driving)
            {
                // the app's wheel (a dial): its turns are stepped one a frame
                DrivingTurn[i] = Math.Clamp(DrivingTurn[i] + (sbyte)Slot(DrivingSlotBytes + i * 2).Value, -64, 64);
                int step = Math.Sign(DrivingTurn[i]);
                DrivingTurn[i] -= step;
                DrivingPhase[i] = (byte)((DrivingPhase[i] + step) & 3);
            }
            // the Trak-Balls: last frame's movement rolled, this frame's starts
            BallX[i] += BallDx[i]; BallY[i] += BallDy[i];
            BallDx[i] = BallDy[i] = 0;
            if (c is Controller2600.Trackball or Controller2600.TrackballJoystick)
            {
                int o = TrackballSlotBytes + i * 3;
                BallDx[i] = (sbyte)TailByte(o); BallDy[i] = (sbyte)TailByte(o + 1);
                if (BallDx[i] != 0) BallRight[i] = BallDx[i] > 0;
                if (BallDy[i] != 0) BallDown[i] = BallDy[i] > 0;
            }
        }

        int portA = (PortNibble(LeftNow, Pad0, Pad1, 0) << 4) | PortNibble(RightNow, Pad1, Pad0, 2);
        Riot.InputA = (byte)portA;

        bool select = ((Pad0 | Pad1) & BitSelect) != 0, reset = ((Pad0 | Pad1) & BitReset) != 0;
        ApplySwitches(select, reset);

        Array.Fill(Tia.PaddleCharge, 0);
        Array.Fill(Tia.InptLow, false);
        Tia.Fire0 = Tia.Fire1 = false;
        SetPort(LeftNow, Pad0, Pad1, 0);
        SetPort(RightNow, Pad1, Pad0, 1);
        UpdateKeypads();
        Tia.UpdateLatches();
    }

    void ApplySwitches(bool select, bool reset)
    {
        Riot.InputB = (byte)((reset ? 0 : 1) | (select ? 0 : 2) | (Colour ? 8 : 0) | (LeftA ? 0x40 : 0) | (RightA ? 0x80 : 0));
    }

    /// <summary>A port's four port-A bits (right, left, down, up from bit 3 down, active low).</summary>
    int PortNibble(Controller2600 c, byte pad, byte other, int paddleBase)
    {
        switch (c)
        {
            case Controller2600.Paddles:
            {
                // the paddles' buttons: bit 3 for the first paddle, bit 2 for the second (the pads' fire, or the app's paddles')
                bool first = (pad & BitFire) != 0 || (Slot(PaddleSlotBytes + paddleBase * 2).Buttons & 1) != 0;
                bool second = (other & BitFire) != 0 || (Slot(PaddleSlotBytes + paddleBase * 2 + 2).Buttons & 1) != 0;
                return 0x0F & ~((first ? 8 : 0) | (second ? 4 : 0));
            }
            case Controller2600.TrackballJoystick:
            {
                int side = paddleBase / 2;
                return 0x0F & ~AtariTrackball.JoystickBits(BallDx[side], BallDy[side]);
            }
            case Controller2600.Trackball:
            {
                int side = paddleBase / 2;
                return 0x0F & ~AtariTrackball.NativeBits(AtariTrackball.Progress(BallX[side], BallDx[side], Tia.Line, Tia.LastFrameLines), BallRight[side],
                    AtariTrackball.Progress(BallY[side], BallDy[side], Tia.Line, Tia.LastFrameLines), BallDown[side]);
            }
            case Controller2600.Driving:
                {
                    // the wheel's two-bit Gray code on the up / down lines
                    int phase = DrivingPhase[paddleBase / 2];
                    int gray = phase switch { 0 => 0, 1 => 1, 2 => 3, _ => 2 };
                    return 0x0C | gray;
                }
            case Controller2600.Keypad:
                return 0x0F;
            default:
                int n = 0x0F;
                if ((pad & BitRight) != 0) n &= ~8;
                if ((pad & BitLeft) != 0) n &= ~4;
                if ((pad & BitDown) != 0) n &= ~2;
                if ((pad & BitUp) != 0) n &= ~1;
                return n;
        }
    }

    void SetPort(Controller2600 c, byte pad, byte other, int side)
    {
        switch (c)
        {
            case Controller2600.Paddles:
                // the capacitor charges in a time that grows with the knob's resistance: up to about 200 lines
                Tia.PaddleCharge[side * 2] = Tia.LineClocks * (1 + Paddle[side * 2] * 200 / 255);
                Tia.PaddleCharge[side * 2 + 1] = Tia.LineClocks * (1 + Paddle[side * 2 + 1] * 200 / 255);
                _ = other;
                break;
            case Controller2600.Keypad:
                break;
            case Controller2600.TrackballJoystick or Controller2600.Trackball:
            {
                bool fire = (pad & BitFire) != 0 || (TailByte(TrackballSlotBytes + side * 3 + 2) & 1) != 0;
                if (side == 0) Tia.Fire0 = fire; else Tia.Fire1 = fire;
                break;
            }
            case Controller2600.Booster:
                if (side == 0) Tia.Fire0 = (pad & BitFire) != 0; else Tia.Fire1 = (pad & BitFire) != 0;
                Tia.InptLow[side * 2 + 1] = (pad & BitTrigger) != 0;
                Tia.InptLow[side * 2] = (Extra & (side == 0 ? 0x10 : 0x20)) != 0;
                break;
            default:
                if (side == 0) Tia.Fire0 = (pad & BitFire) != 0; else Tia.Fire1 = (pad & BitFire) != 0;
                break;
        }
    }

    /// <summary>The keypads: the CPU drives a row low on port A (bits 4-7 for the left keypad, 0-3 for the right) and reads the
    /// three columns on INPT0 / INPT1 / INPT4 (left) or INPT2 / INPT3 / INPT5 (right).</summary>
    void UpdateKeypads()
    {
        if (LeftNow == Controller2600.Keypad) ScanKeypad(Keys0, Riot.PortA >> 4, 0, 1, true);
        if (RightNow == Controller2600.Keypad) ScanKeypad(Keys1, Riot.PortA & 0x0F, 2, 3, false);
    }

    /// <summary>A read of SWCHA with a Trak-Ball in trackball mode: its lines move on with the beam.</summary>
    void TrackballLines() =>
        Riot.InputA = (byte)((PortNibble(LeftNow, Pad0, Pad1, 0) << 4) | PortNibble(RightNow, Pad1, Pad0, 2));

    void ScanKeypad(ushort keys, int rows, int col0, int col1, bool left)
    {
        bool c0 = false, c1 = false, c2 = false;
        for (int r = 0; r < 4; r++)
        {
            if ((rows & 1 << r) != 0) continue;              // row not driven low
            int k = keys >> (r * 3);
            c0 |= (k & 1) != 0; c1 |= (k & 2) != 0; c2 |= (k & 4) != 0;
        }
        Tia.InptLow[col0] = c0;
        Tia.InptLow[col1] = c1;
        if (left) Tia.Fire0 = c2; else Tia.Fire1 = c2;
    }
}
