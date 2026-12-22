namespace AtariCore;

// The 2600's controllers and console switches. Input frame (Atari2600Platform.Layout): byte 0 / 1 = the left / right joystick
// (Up, Down, Left, Right, Fire, Trigger, Select, Reset: Select and Reset are the console's switches, pressed from either pad),
// bytes 2-5 = paddles 0-3 positions with byte 10 bits 0-3 saying a position is given (otherwise the pads' Left / Right turn the
// paddles), bytes 6-7 / 8-9 = the left / right keypad's 12 keys, byte 10 bits 4-5 = the booster grips' second button.
public sealed partial class Atari2600
{
    public const int PaddleBytes = 2, KeypadLeftByte = 6, KeypadRightByte = 8, ExtraByte = 10;
    const byte BitUp = 1, BitDown = 2, BitLeft = 4, BitRight = 8, BitFire = 16, BitTrigger = 32, BitSelect = 64, BitReset = 128;

    public byte Extra;
    public readonly byte[] PaddleGiven = new byte[4];

    public void SetInput(ReadOnlySpan<byte> frame)
    {
        Pad0 = frame[0];
        Pad1 = frame[1];
        Extra = frame[ExtraByte];
        for (int i = 0; i < 4; i++) PaddleGiven[i] = (Extra & 1 << i) != 0 ? frame[PaddleBytes + i] : (byte)0;
        Keys0 = (ushort)(frame[KeypadLeftByte] | frame[KeypadLeftByte + 1] << 8);
        Keys1 = (ushort)(frame[KeypadRightByte] | frame[KeypadRightByte + 1] << 8);
    }

    public bool LagFrame => !InputRead;

    /// <summary>Puts the frame's input on the ports.</summary>
    void ApplyInput()
    {
        // paddles: a position from the frame, or turned by the pad's Left / Right (3 steps a frame)
        for (int i = 0; i < 4; i++)
        {
            if ((Extra & 1 << i) != 0) { Paddle[i] = PaddleGiven[i]; continue; }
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
        }

        int portA = (PortNibble(Left, Pad0, Pad1, 0) << 4) | PortNibble(Right, Pad1, Pad0, 2);
        Riot.InputA = (byte)portA;

        bool select = ((Pad0 | Pad1) & BitSelect) != 0, reset = ((Pad0 | Pad1) & BitReset) != 0;
        ApplySwitches(select, reset);

        Array.Fill(Tia.PaddleCharge, 0);
        Array.Fill(Tia.InptLow, false);
        Tia.Fire0 = Tia.Fire1 = false;
        SetPort(Left, Pad0, Pad1, 0);
        SetPort(Right, Pad1, Pad0, 1);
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
                // the paddles' buttons: bit 3 for the first paddle, bit 2 for the second
                return 0x0F & ~(((pad & BitFire) != 0 ? 8 : 0) | ((other & BitFire) != 0 ? 4 : 0)) | (paddleBase & 0);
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
        if (Left == Controller2600.Keypad) ScanKeypad(Keys0, Riot.PortA >> 4, 0, 1, true);
        if (Right == Controller2600.Keypad) ScanKeypad(Keys1, Riot.PortA & 0x0F, 2, 3, false);
    }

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
