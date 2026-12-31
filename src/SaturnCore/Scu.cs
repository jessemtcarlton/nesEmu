namespace SaturnCore;

/// <summary>
/// The SCU, the system control unit between the SH-2 bus, the A-bus (cartridge, CD block) and the B-bus (VDP1, VDP2, SCSP)
/// (SCU User's Manual ST-097): its interrupt controller (IMS / IST, the fixed vector and level of each source, the highest
/// unmasked request on the master SH-2's IRL lines, the request cleared when the CPU takes it), the three DMA levels (direct and
/// indirect, start factors, read / write address steps, the B-bus written as 16-bit halves, address update or restore, the end
/// interrupts), timer 0 (H-blanks since V-blank-out against T0C) and timer 1 (T1S dots after each H-blank, every line or only on
/// timer 0's), and the DSP (<see cref="ScuDsp"/>).
/// <para>A DMA runs to its end when it starts (its end interrupt comes at once); DSTA reads idle. The A-bus external
/// interrupts and their acknowledge (AIACK) are kept, but nothing raises them yet.</para>
/// </summary>
public sealed class Scu : ScuDsp.ID0Bus
{
    [NonState] readonly SaturnBus _m;

    public const int IrqVBlankIn = 0, IrqVBlankOut = 1, IrqHBlankIn = 2, IrqTimer0 = 3, IrqTimer1 = 4, IrqDspEnd = 5, IrqSound = 6,
        IrqSystemManager = 7, IrqPad = 8, IrqDma2 = 9, IrqDma1 = 10, IrqDma0 = 11, IrqDmaIllegal = 12, IrqSpriteEnd = 13;

    /// <summary>Vector and level of each IST bit (Table 2.1); bits 14 and 15 are unused.</summary>
    static readonly byte[] Vector = [0x40, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4A, 0x4B, 0x4C, 0x4D, 0, 0,
        0x50, 0x51, 0x52, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x5B, 0x5C, 0x5D, 0x5E, 0x5F];
    static readonly byte[] Level = [15, 14, 13, 12, 11, 10, 9, 8, 8, 6, 6, 5, 3, 2, 0, 0,
        7, 7, 7, 7, 4, 4, 4, 4, 1, 1, 1, 1, 1, 1, 1, 1];

    public uint Ims = 0xBFFF, Ist;
    uint _aiack, _asr0, _asr1, _aref, _rsel;
    public uint T0c, T1s, T1md;
    /// <summary>Timer 0: H-blanks since V-blank-out.</summary>
    public int Timer0;

    // DMA: per level the read address, write address, count, add values, enable and mode
    public readonly uint[] DmaRead = new uint[3], DmaWrite = new uint[3], DmaCount = new uint[3], DmaAdd = new uint[3],
        DmaEnable = new uint[3], DmaMode = new uint[3];

    public ScuDsp Dsp { get; } = new();

    internal Scu(SaturnBus m)
    {
        _m = m;
        Dsp.Attach(this);
        Dsp.EndInterrupt = () => Raise(IrqDspEnd);
    }

    public void Reset()
    {
        Ims = 0xBFFF;
        Ist = 0;
        _aiack = _asr0 = _asr1 = _aref = _rsel = 0;
        T0c = T1s = T1md = 0;
        Timer0 = 0;
        Array.Clear(DmaRead); Array.Clear(DmaWrite); Array.Clear(DmaCount); Array.Clear(DmaEnable);
        for (int i = 0; i < 3; i++) { DmaAdd[i] = 0x101; DmaMode[i] = 7; }
        Dsp.Reset();
        UpdateIrl();
    }

    public bool IsConsistent() => DmaRead.Length == 3 && DmaWrite.Length == 3 && DmaCount.Length == 3 && DmaAdd.Length == 3
        && DmaEnable.Length == 3 && DmaMode.Length == 3 && Dsp.IsConsistent();

    // ------------------------------------------------------------------ interrupts

    /// <summary>A source requests its interrupt (its IST bit is set; the master sees it if IMS does not mask it).</summary>
    public void Raise(int bit)
    {
        Ist |= 1u << bit;
        UpdateIrl();
        if (bit == IrqVBlankIn || bit == IrqHBlankIn) StartFactor(bit == IrqVBlankIn ? 0 : 2);
        else if (bit == IrqVBlankOut) StartFactor(1);
        else if (bit == IrqTimer0) StartFactor(3);
        else if (bit == IrqTimer1) StartFactor(4);
        else if (bit == IrqSound) StartFactor(5);
        else if (bit == IrqSpriteEnd) StartFactor(6);
    }

    /// <summary>The highest unmasked request (-1: none).</summary>
    int Highest()
    {
        uint p = Ist & ~MaskBits();
        if (p == 0) return -1;
        int best = -1, lvl = 0;
        for (int b = 0; b < 32; b++)
            if ((p & 1u << b) != 0 && Level[b] > lvl) { lvl = Level[b]; best = b; }
        return best;
    }

    /// <summary>IMS bit 15 masks all the A-bus interrupts (bits 16-31).</summary>
    uint MaskBits() => (Ims & 0xBFFF) | ((Ims & 0x8000) != 0 ? 0xFFFF0000 : 0);

    /// <summary>Puts the highest unmasked request on the master's IRL lines.</summary>
    public void UpdateIrl()
    {
        int b = Highest();
        _m.Master.SetIrl(b < 0 ? 0 : Level[b]);
    }

    /// <summary>The master took an IRL interrupt at <paramref name="level"/>: the SCU gives the vector of the highest request at
    /// that level and clears its IST bit (the external vector fetch); -1 when nothing is pending at that level.</summary>
    public int Acknowledge(int level)
    {
        int b = Highest();
        if (b < 0 || Level[b] != level) return -1;
        Ist &= ~(1u << b);
        UpdateIrl();
        return Vector[b];
    }

    // ------------------------------------------------------------------ timers (called by the machine at the line's events)

    /// <summary>V-blank-out: timer 0 clears.</summary>
    public void VBlankOut()
    {
        Timer0 = 0;
        Raise(IrqVBlankOut);
    }

    /// <summary>H-blank-in: timer 0 counts and compares, timer 1 reloads (its interrupt T1S dots later, which the machine times
    /// with <see cref="Timer1Due"/>).</summary>
    public void HBlankIn()
    {
        Raise(IrqHBlankIn);
        Timer0++;
        if ((T1md & 1) != 0 && Timer0 == (T0c & 0x3FF)) Raise(IrqTimer0);
    }

    /// <summary>Timer 1 counts T1S dots after an H-blank-in on this line, if it fires on it: every line (T1MD bit 8 clear) or
    /// only the line timer 0 matched. Returns the dot, or -1.</summary>
    public int Timer1Due()
    {
        if ((T1md & 1) == 0) return -1;
        if ((T1md & 0x100) != 0 && Timer0 != (T0c & 0x3FF)) return -1;
        return (int)(T1s & 0x1FF);
    }

    // ------------------------------------------------------------------ registers

    public uint Read32(int reg)
    {
        reg &= 0xFC;
        switch (reg)
        {
            case 0x00: case 0x20: case 0x40: return DmaRead[reg >> 5];
            case 0x04: case 0x24: case 0x44: return DmaWrite[reg >> 5];
            case 0x08: case 0x28: case 0x48: return DmaCount[reg >> 5];
            case 0x7C: return 0; // DSTA: no DMA in progress
            case 0x80: return Dsp.ReadControl();
            case 0x8C: return Dsp.ReadData();
            case 0xA0: return Ims;
            case 0xA4: return Ist;
            case 0xA8: return _aiack;
            case 0xB0: return _asr0;
            case 0xB4: return _asr1;
            case 0xB8: return _aref;
            case 0xC4: return _rsel;
            case 0xC8: return 4; // version
            default: return 0;
        }
    }

    /// <summary>A register as a debugger sees it (no read side effects).</summary>
    public uint Peek32(int reg) => (reg & 0xFC) switch
    {
        0x80 => Dsp.PeekControl(),
        0x8C => 0,
        _ => Read32(reg),
    };

    public void Write32(int reg, uint v)
    {
        reg &= 0xFC;
        int lv = reg >> 5;
        switch (reg)
        {
            case 0x00: case 0x20: case 0x40: DmaRead[lv] = v & 0x07FFFFFF; break;
            case 0x04: case 0x24: case 0x44: DmaWrite[lv] = v & 0x07FFFFFF; break;
            case 0x08: DmaCount[0] = v & 0xFFFFF; break;
            case 0x28: case 0x48: DmaCount[lv] = v & 0xFFF; break;
            case 0x0C: case 0x2C: case 0x4C: DmaAdd[lv] = v & 0x107; break;
            case 0x10: case 0x30: case 0x50:
                DmaEnable[lv] = v & 0x101;
                if ((v & 0x100) != 0 && (v & 1) != 0 && (DmaMode[lv] & 7) == 7) RunDma(lv);
                break;
            case 0x14: case 0x34: case 0x54: DmaMode[lv] = v & 0x01010107; break;
            case 0x60: break; // DSTP: nothing is ever in progress
            case 0x80: Dsp.WriteControl(v); break;
            case 0x84: Dsp.WriteProgram(v); break;
            case 0x88: Dsp.WriteDataAddress(v); break;
            case 0x8C: Dsp.WriteData(v); break;
            case 0x90: T0c = v & 0x3FF; break;
            case 0x94: T1s = v & 0x1FF; break;
            case 0x98: T1md = v & 0x101; break;
            case 0xA0: Ims = v & 0xBFFF; UpdateIrl(); break;
            case 0xA4: Ist &= v; UpdateIrl(); break; // a 0 clears a request
            case 0xA8: _aiack = v & 1; break;
            case 0xB0: _asr0 = v; break;
            case 0xB4: _asr1 = v; break;
            case 0xB8: _aref = v & 0x1F; break;
            case 0xC4: _rsel = v & 1; break;
        }
    }

    // ------------------------------------------------------------------ DMA

    /// <summary>A start factor happened (Table 3.4: 0 V-blank-in ... 6 sprite draw end): enabled levels waiting for it run.</summary>
    void StartFactor(int factor)
    {
        for (int lv = 2; lv >= 0; lv--)
            if ((DmaEnable[lv] & 0x100) != 0 && (DmaMode[lv] & 7) == factor) RunDma(lv);
    }

    static readonly int[] WriteStep = [0, 2, 4, 8, 16, 32, 64, 128];

    /// <summary>Statistics: bytes the SCU's DMA moved since power on.</summary>
    [NonState] public long DmaBytes;

    void RunDma(int lv)
    {
        uint mode = DmaMode[lv];
        bool indirect = (mode & 0x01000000) != 0;
        bool readUpdate = (mode & 0x10000) != 0, writeUpdate = (mode & 0x100) != 0;
        int readStep = (DmaAdd[lv] & 0x100) != 0 ? 4 : 0;
        int writeStep = WriteStep[DmaAdd[lv] & 7];
        if (!indirect)
        {
            uint count = DmaCount[lv];
            if (count == 0) count = lv == 0 ? 0x100000u : 0x1000u;
            uint src = DmaRead[lv], dst = DmaWrite[lv];
            Transfer(ref src, ref dst, count, readStep, writeStep);
            if (readUpdate) DmaRead[lv] = src;
            if (writeUpdate) DmaWrite[lv] = dst;
        }
        else
        {
            // a table of (count, write address, read address) at the write address; bit 31 of the read address ends it
            uint table = DmaWrite[lv];
            for (int guard = 0; guard < 4096; guard++)
            {
                uint count = _m.ScuRead32(table) & 0xFFFFF;
                uint dst = _m.ScuRead32(table + 4) & 0x07FFFFFF;
                uint srcWord = _m.ScuRead32(table + 8);
                uint src = srcWord & 0x07FFFFFF;
                table += 12;
                if (count == 0) count = 0x100000;
                Transfer(ref src, ref dst, count, readStep, writeStep);
                if ((srcWord & 0x80000000) != 0) break;
            }
            if (writeUpdate) DmaWrite[lv] = table;
        }
        Raise(lv switch { 0 => IrqDma0, 1 => IrqDma1, _ => IrqDma2 });
    }

    void Transfer(ref uint src, ref uint dst, uint count, int readStep, int writeStep)
    {
        DmaBytes += count;
        bool toB = IsBBus(dst);
        // long words from the source; to the B-bus as two 16-bit halves, each followed by the write step
        uint words = (count + 3) / 4;
        for (uint i = 0; i < words; i++)
        {
            uint v = _m.ScuRead32(src & ~3u);
            src += (uint)readStep;
            if (toB)
            {
                _m.ScuWrite16(dst, (ushort)(v >> 16));
                dst += (uint)writeStep;
                _m.ScuWrite16(dst, (ushort)v);
                dst += (uint)writeStep;
            }
            else
            {
                _m.ScuWrite32(dst & ~3u, v);
                dst += (uint)writeStep;
            }
        }
        _m.ChargeDma((int)Math.Min(count / 2, 1 << 20));
    }

    static bool IsBBus(uint a) => (a & 0x07FFFFFF) is >= 0x05A00000 and < 0x05FE0000;

    // the DSP's D0 bus
    uint ScuDsp.ID0Bus.Read32(uint address) => _m.ScuRead32(address);
    void ScuDsp.ID0Bus.Write32(uint address, uint value)
    {
        if (IsBBus(address))
        {
            _m.ScuWrite16(address, (ushort)(value >> 16));
            _m.ScuWrite16(address + 2, (ushort)value);
        }
        else _m.ScuWrite32(address, value);
    }
}
