namespace AtariCore;

/// <summary>
/// POKEY (C012294), the sound, keyboard, paddle, serial and timer chip of the 5200, the 8-bit computers and some 7800 cartridges,
/// from the POKEY data sheet and De Re Atari: four channels whose dividers count the 64 kHz, 15 kHz or 1.79 MHz clock (two joined
/// into a 16-bit divider), the 4-, 5- and 17- (or 9-) bit polynomial counters stepped every machine cycle and sampled when a
/// divider passes zero, the high-pass filters (channel 1 by 3, channel 2 by 4), the volume-only mode, the paddle counters, the
/// RANDOM register, the keyboard code and its interrupt, the timer interrupts and a byte-level serial port (the machine's SIO
/// devices exchange whole bytes with it at the rate the dividers set). <see cref="Tick"/> is one machine cycle (1.79 MHz).
/// </summary>
public sealed partial class Pokey
{
    public readonly byte[] Audf = new byte[4], Audc = new byte[4];
    public byte Audctl, Skctl, Irqen, Irqst = 0xFF, Kbcode = 0xFF, Serout, Serin, Skstat = 0xFF, Allpot;
    public readonly int[] Counter = new int[4];
    public readonly byte[] Output = new byte[4];
    public readonly byte[] HighPass = new byte[4];
    public int Poly4 = 0xF, Poly5 = 0x1F, Poly9 = 0x1FF, Poly17 = 0x1FFFF;
    public int Base64, Base15;
    /// <summary>The paddle positions (0 = one end, 228 = the other) and the counters of a scan in progress.</summary>
    public readonly byte[] Pot = new byte[8], PotCounter = new byte[8];
    public bool PotScanning;
    /// <summary>A key held (the machine sets <see cref="Kbcode"/> and calls <see cref="KeyDown"/>) and the shift / break keys.</summary>
    public bool KeyHeld, ShiftHeld;

    // serial: a byte being sent (SEROUT) finishes after this many cycles; a byte for SERIN arrives after its delay
    public int SerialOutCycles, SerialInCycles;
    public byte SerialInByte;
    public bool SerialOutBusy, SerialInPending;

    /// <summary>Called with each byte the machine writes to SEROUT once it has been sent (the SIO bus).</summary>
    [NesCore.NonState] public Action<byte>? SerialSent;

    /// <summary>The IRQ line (low active on the chip): true while an enabled interrupt is pending.</summary>
    public bool Irq => (~Irqst & Irqen) != 0;

    // audio: the sum of the outputs since the last sample
    long _sum;
    int _count;

    public void PowerOn()
    {
        Array.Clear(Audf); Array.Clear(Audc); Array.Clear(Counter); Array.Clear(Output); Array.Clear(HighPass);
        Audctl = 0; Skctl = 0; Irqen = 0; Irqst = 0xFF; Kbcode = 0xFF; Serout = Serin = 0; Skstat = 0xFF; Allpot = 0;
        Poly4 = 0xF; Poly5 = 0x1F; Poly9 = 0x1FF; Poly17 = 0x1FFFF;
        Base64 = Base15 = 0;
        Array.Fill(Pot, (byte)114); Array.Clear(PotCounter);
        PotScanning = false; KeyHeld = ShiftHeld = false;
        SerialOutCycles = SerialInCycles = 0; SerialInByte = 0; SerialOutBusy = SerialInPending = false;
        _sum = 0; _count = 0;
    }

    /// <summary>The chip debugger's listener (NesCore.ChipStudio): told every register write while attached. Not state.</summary>
    [NesCore.NonState] public NesCore.ChipStudio.IChipWriteSink? WriteSink;

    /// <summary>A CPU write to register <paramref name="reg"/> (0-0Fh).</summary>
    public void Write(int reg, byte v)
    {
        WriteSink?.ChipWrite(reg & 0x0F, v);
        switch (reg & 0x0F)
        {
            case 0: case 2: case 4: case 6: Audf[reg >> 1 & 3] = v; break;
            case 1: case 3: case 5: case 7: Audc[reg >> 1 & 3] = v; break;
            case 8: Audctl = v; break;
            case 9: // STIMER: every divider restarts
                for (int c = 0; c < 4; c++) Counter[c] = Reload(c);
                Array.Clear(Output);
                break;
            case 0x0A: Skstat |= 0xE0; break; // SKRES: clears the serial error bits
            case 0x0B: // POTGO
                Array.Clear(PotCounter);
                Allpot = 0xFF;
                PotScanning = true;
                break;
            case 0x0D: // SEROUT
                Serout = v;
                SerialOutBusy = true;
                SerialOutCycles = SerialByteCycles();
                Irqst |= 0x10; // the "ready for another byte" interrupt is answered
                break;
            case 0x0E:
                Irqen = v;
                Irqst |= (byte)~v; // disabling an interrupt clears its status
                break;
            case 0x0F:
                Skctl = v;
                if ((v & 3) == 0) { Poly4 = 0xF; Poly5 = 0x1F; Poly9 = 0x1FF; Poly17 = 0x1FFFF; } // reset state: polys held
                break;
            default: break;
        }
    }

    public byte Read(int reg)
    {
        switch (reg & 0x0F)
        {
            case 0: case 1: case 2: case 3: case 4: case 5: case 6: case 7:
                return PotCounter[reg & 7];
            case 8: return Allpot;
            case 9: return Kbcode;
            case 0x0A: // RANDOM: the high bits of the 17- (or 9-) bit polynomial, inverted on the chip
                return (byte)~((Audctl & 0x80) != 0 ? Poly9 >> 1 : Poly17 >> 9);
            case 0x0D: return Serin;
            case 0x0E: return Irqst;
            case 0x0F:
                return (byte)((Skstat & 0xE3) | (KeyHeld ? 0 : 4) | (ShiftHeld ? 0 : 8) | 0x10);
            default: return 0xFF;
        }
    }

    /// <summary>A key went down: its code is in <see cref="Kbcode"/>; the key interrupt is raised if enabled.</summary>
    public void KeyDown(byte code)
    {
        Kbcode = code;
        KeyHeld = true;
        if ((Irqen & 0x40) != 0) Irqst &= 0xBF;
    }

    /// <summary>The Break key: its own interrupt.</summary>
    public void BreakKey()
    {
        if ((Irqen & 0x80) != 0) Irqst &= 0x7F;
    }

    /// <summary>A byte arrives on the serial input after <paramref name="delay"/> cycles (an SIO device answering).</summary>
    public void Receive(byte value, int delay)
    {
        SerialInByte = value;
        SerialInPending = true;
        SerialInCycles = Math.Max(1, delay);
    }

    /// <summary>Cycles to send one serial byte (10 bits) at the rate channels 3 / 4 set (the SIO bus's ~19200 baud).</summary>
    public int SerialByteCycles()
    {
        int period = ((Audf[3] << 8) | Audf[2]) + 7;
        return Math.Clamp(period * 2 * 10, 200, 40000);
    }

    int Reload(int c)
    {
        bool fast = c == 0 && (Audctl & 0x40) != 0 || c == 2 && (Audctl & 0x20) != 0;
        bool joined = c == 1 && (Audctl & 0x10) != 0 || c == 3 && (Audctl & 0x08) != 0;
        bool fastJoined = joined && (c == 1 ? (Audctl & 0x40) != 0 : (Audctl & 0x20) != 0);
        if (joined) return ((Audf[c] << 8) | Audf[c - 1]) + (fastJoined ? 7 : 1);
        return Audf[c] + (fast ? 4 : 1);
    }

    /// <summary>One machine cycle.</summary>
    public void Tick()
    {
        if ((Skctl & 3) != 0)
        {
            // the polynomial counters run every cycle
            Poly4 = ((Poly4 << 1) | (((Poly4 >> 3) ^ (Poly4 >> 2)) & 1)) & 0xF;
            Poly5 = ((Poly5 << 1) | (((Poly5 >> 4) ^ (Poly5 >> 2)) & 1)) & 0x1F;
            Poly9 = (Poly9 >> 1) | ((((Poly9 >> 0) ^ (Poly9 >> 5)) & 1) << 8);
            Poly17 = (Poly17 >> 1) | ((((Poly17 >> 0) ^ (Poly17 >> 5)) & 1) << 16);
        }
        bool tick64 = false, tick15 = false;
        if (++Base64 >= 28) { Base64 = 0; tick64 = true; }
        if (++Base15 >= 114) { Base15 = 0; tick15 = true; }
        bool baseTick = (Audctl & 1) != 0 ? tick15 : tick64;

        // channels 1 and 3 (possibly at 1.79 MHz); joined, 2+1 and 4+3 count as one 16-bit divider on the low channel's clock
        // (the hardware manual's F = Fin / (2 (AUDF + M)), M = 7 at 1.79 MHz, else 1: the period is the pair's, not a product)
        bool clock0 = (Audctl & 0x40) != 0 || baseTick, clock2 = (Audctl & 0x20) != 0 || baseTick;
        bool join12 = (Audctl & 0x10) != 0, join34 = (Audctl & 0x08) != 0;
        bool u1 = join12 ? Step(1, clock0) : Step(1, baseTick);
        bool u0 = join12 ? u1 : Step(0, clock0);
        bool u3 = join34 ? Step(3, clock2) : Step(3, baseTick);
        bool u2 = join34 ? u3 : Step(2, clock2);
        if (u0 && (Audctl & 0x10) == 0) { Fire(0); if ((Irqen & 1) != 0) Irqst &= 0xFE; }
        if (u1) { Fire(1); if ((Irqen & 2) != 0) Irqst &= 0xFD; }
        if (u2 && (Audctl & 0x08) == 0) Fire(2);
        if (u3) { Fire(3); if ((Irqen & 4) != 0) Irqst &= 0xFB; }
        // high-pass: channel 1's latch takes its output when channel 3 fires, channel 2's when channel 4 does
        if (u2) HighPass[0] = Output[0];
        if (u3) HighPass[1] = Output[1];

        if (PotScanning && ((Skctl & 4) != 0 || tick15)) ScanPots();
        if (SerialOutBusy && --SerialOutCycles <= 0)
        {
            SerialOutBusy = false;
            if ((Irqen & 0x08) != 0) Irqst &= 0xF7; // transmission done
            if ((Irqen & 0x10) != 0) Irqst &= 0xEF; // ready for the next byte
            SerialSent?.Invoke(Serout);
        }
        if (SerialInPending && --SerialInCycles <= 0)
        {
            SerialInPending = false;
            Serin = SerialInByte;
            if ((Irqen & 0x20) != 0) Irqst &= 0xDF;
        }

        int sum = 0;
        for (int c = 0; c < 4; c++) if ((MuteMask >> c & 1) == 0) sum += Level(c); // debug mutes: Pokey.Inspect.cs
        _sum += sum;
        _count++;
    }

    bool Step(int c, bool clock)
    {
        if (!clock) return false;
        if (--Counter[c] > 0) return false;
        Counter[c] = Reload(c);
        return true;
    }

    /// <summary>A channel's divider passed zero: its output flip-flop follows the selected noise or toggles.</summary>
    void Fire(int c)
    {
        byte ctl = Audc[c];
        if ((ctl & 0x80) == 0 && (Poly5 & 1) == 0) return;   // gated by the 5-bit polynomial
        if ((ctl & 0x20) != 0) Output[c] ^= 1;               // pure tone
        else if ((ctl & 0x40) != 0) Output[c] = (byte)(Poly4 & 1);
        else Output[c] = (byte)((Audctl & 0x80) != 0 ? Poly9 & 1 : Poly17 & 1);
    }

    int Level(int c)
    {
        byte ctl = Audc[c];
        int vol = ctl & 0x0F;
        if (vol == 0) return 0;
        if ((ctl & 0x10) != 0) return vol;                   // volume only (sample playback)
        int bit = Output[c];
        if (c == 0 && (Audctl & 0x04) != 0) bit ^= HighPass[0];
        if (c == 1 && (Audctl & 0x02) != 0) bit ^= HighPass[1];
        return bit != 0 ? vol : 0;
    }

    void ScanPots()
    {
        bool any = false;
        for (int i = 0; i < 8; i++)
        {
            if (PotCounter[i] >= Pot[i]) { Allpot &= (byte)~(1 << i); continue; }
            PotCounter[i]++;
            any = true;
        }
        if (!any) PotScanning = false;
    }

    /// <summary>The average output since the last call, 0..60 (four channels of volume 0..15).</summary>
    public float TakeSample()
    {
        float v = _count == 0 ? 0 : (float)_sum / _count;
        _sum = 0; _count = 0;
        return v;
    }
}
