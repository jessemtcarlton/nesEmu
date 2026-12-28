using NesCore;

namespace GbaCore;

/// <summary>
/// The BIOS functions of the built-in BIOS (GbaBios.cs), done in C# when its trap opcodes execute, from the descriptions in
/// GBATEK "BIOS Functions", and the state the BIOS leaves when it starts the cartridge. Memory is read and written through the
/// bus, so the copies and decompressors see the same memory a BIOS would; the time they take is then spent with interrupts
/// as the caller had them (SpendInterruptible), and they leave r0 / r1 at the end of the source / destination as the console's
/// BIOS does. Approximations, all documented in
/// docs/cleanroom/GBACORE.md: the arithmetic functions take a fixed number of cycles; ArcTan / ArcTan2 are exact rather than
/// the BIOS's polynomial; Div by zero returns instead of hanging; SoundBias sets the level at once; the BIOS's own sound
/// driver (SWI 1Ah-1Eh, 20h-24h, 28h-2Ah) does nothing; MultiBoot reports failure.
/// </summary>
public sealed partial class Gba
{
    /// <summary>A user-supplied BIOS starts from its reset vector (with its intro) instead of the cartridge directly.</summary>
    [NonState] public bool RunBiosIntro;

    /// <summary>The state after the BIOS's start-up (GBATEK "SoftReset", "BIOS RAM Usage"): system mode, the three stacks,
    /// executing the cartridge's entry point in ARM state; POSTFLG = 1, SOUNDBIAS = 200h.</summary>
    void Boot()
    {
        if (!BuiltInBios && RunBiosIntro) return; // the real BIOS runs from 0
        StartAt(0x08000000);
        _biosLatch = GbaBios.StartupLatch;
        _postflg = 1;
        Apu.Bias = 0x200;
    }

    /// <summary>Starts a multiboot program (one that runs from EWRAM at 02000000h, as the BIOS leaves a program received over the
    /// link cable): copies <paramref name="image"/> into EWRAM and starts there. For the music player's GSF rips.</summary>
    internal void StartInEwram(ReadOnlySpan<byte> image)
    {
        image[..Math.Min(image.Length, _ewram.Length)].CopyTo(_ewram);
        StartAt(0x02000000);
    }

    void StartAt(uint entry)
    {
        var c = Cpu;
        c.SwitchMode(Arm7.ModeSvc);
        c.R[13] = 0x03007FE0; c.R[14] = 0; c.SetBankedSpsr(Arm7.ModeSvc, 0);
        c.SwitchMode(Arm7.ModeIrq);
        c.R[13] = 0x03007FA0; c.R[14] = 0; c.SetBankedSpsr(Arm7.ModeIrq, 0);
        c.SwitchMode(Arm7.ModeSys);
        for (int i = 0; i < 13; i++) c.R[i] = 0;
        c.R[13] = 0x03007F00;
        c.R[14] = 0;
        c.N = c.Z = c.C = c.V = false;
        c.I = c.F = false;
        c.T = false;
        c.Halted = false;
        c.Jump(entry);
    }

    /// <summary>A trap opcode of the built-in BIOS executed. Returns false (the opcode is then an undefined instruction) when
    /// the BIOS in use is not the built-in one or the opcode is not in the BIOS.</summary>
    internal bool HleTrap(uint op, bool thumb)
    {
        if (!BuiltInBios || thumb || Cpu.R[15] >= 0x4008 || (op & 0xFFF000FF) != GbaBios.TrapBase) return false;
        switch ((int)(op >> 8 & 0xFFF))
        {
            case GbaBios.TrapSwi: Swi(); return true;
            case GbaBios.TrapIntrWait: IntrWaitCheck(); return true;
            case GbaBios.TrapBusy: BusyCheck(); return true;
            case GbaBios.TrapReset:
                // a jump to address 0: the console restarts (RAM cleared, registers reset) and starts the cartridge again
                RegisterRamReset(0xFF);
                Array.Clear(_iwram);
                Boot();
                return true;
        }
        return false;
    }

    void Swi()
    {
        var c = Cpu;
        // the SWI number: the byte before LR_svc (bits 16-23 of an ARM SWI's comment field, the low byte of a THUMB one)
        int n = PeekByte(c.R[14] - 2);
        uint[] r = c.R;
        // the memory functions can be interrupted (not when they write I/O registers, nor inside an interrupted one)
        bool slow = n is 0x0B or 0x0C or (>= 0x0E and <= 0x18) && _biosBusy == 0 && r[1] >> 24 != 4 && r[0] >> 24 != 4;
        long start = _now;
        if (DecompressRefused(n, r[0]))
        {
            if (n is not (0x10 or 0x13)) r[0] += 4;
            if (n == 0x12) r[3] = 0;
            else if (n is 0x14 or 0x15 or 0x16 or 0x17) r[3] = 0x170;
            else if (n == 0x18) r[3] = 0xBA4;
            Idle(80);
            return;
        }
        switch (n)
        {
            case 0x00: SoftReset(); break;
            case 0x01:
            {
                uint flags = r[0] & 0xFF;
                RegisterRamReset(flags);
                // the registers the console's BIOS leaves (seen by running it): a pointer into the caller's stack, and
                // the end of work RAM's clear
                r[0] = flags == 0 ? 0 : (flags & 0x7F) == 0 ? 0x100u : c.GetBanked(Arm7.ModeSys, 13) - 0x20;
                r[1] = (flags & 2) != 0 ? 0x03007E00u : 0x03000000u;
                break;
            }
            case 0x02: c.Halted = true; break;
            case 0x03: c.Halted = true; break; // Stop: treated as Halt
            case 0x04: IntrWait(r[0] != 0, (ushort)r[1]); break;
            case 0x05: r[0] = 1; r[1] = 1; IntrWait(true, 1); break;
            case 0x06: Div((int)r[0], (int)r[1]); break;
            case 0x07: Div((int)r[1], (int)r[0]); Idle(3); break;
            // r1 / r3 as the console's BIOS leaves them where seen by running it; ArcTan's r3 is an internal value not
            // reproduced
            case 0x08: r[0] = r[1] = ISqrt(r[0]); Idle(900); break;
            case 0x09: { int x = (short)r[0]; r[0] = ArcTan((short)r[0]); r[1] = (uint)-(x * x >> 14); Idle(45); break; }
            case 0x0A: r[0] = ArcTan2((short)r[0], (short)r[1]); r[3] = 0x170; Idle(270); break;
            case 0x0B: (r[0], r[1]) = CpuSet(r[0], r[1], r[2]); Idle((int)(r[2] & 0x1FFFFF) * 8); break;
            case 0x0C: (r[0], r[1]) = CpuFastSet(r[0], r[1], r[2]); break;
            case 0x0D: r[0] = 0xBAAE187F; Idle(41000); break;
            case 0x0E: (r[0], r[1]) = BgAffineSet(r[0], r[1], (int)r[2]); break;
            case 0x0F: (r[0], r[1]) = ObjAffineSet(r[0], r[1], (int)r[2], (int)r[3]); break;
            case 0x10: (r[0], r[1]) = BitUnPack(r[0], r[1], r[2]); break;
            case 0x11: Idle(BiosSize(r[0]) * 16); (r[0], r[1]) = Lz77(r[0], r[1], false); break;
            case 0x12: Idle(BiosSize(r[0]) * 28); (r[0], r[1]) = Lz77(r[0], r[1], true); break;
            case 0x13: Idle(BiosSize(r[0]) * 180); (r[0], r[1]) = Huffman(r[0], r[1]); break;
            case 0x14: Idle(BiosSize(r[0]) * 9); (r[0], r[1]) = RunLength(r[0], r[1], false); break;
            case 0x15: Idle(BiosSize(r[0]) * 12); (r[0], r[1]) = RunLength(r[0], r[1], true); break;
            case 0x16: Idle(BiosSize(r[0]) * 11); (r[0], r[1]) = Diff8(r[0], r[1], false); break;
            case 0x17: Idle(BiosSize(r[0]) * 11); (r[0], r[1]) = Diff8(r[0], r[1], true); break;
            case 0x18: Idle(BiosSize(r[0]) * 5); (r[0], r[1]) = Diff16(r[0], r[1]); break;
            case 0x19: Apu.Bias = (ushort)((Apu.Bias & 0xFC00) | (r[0] != 0 ? 0x200 : 0)); break;
            case 0x1F: r[0] = MidiKey2Freq(r[0], (byte)r[1], (byte)r[2]); break;
            case 0x25: r[0] = 1; break; // MultiBoot: no link cable, always fails
            case 0x26: // HardReset
                RegisterRamReset(0xFF);
                Array.Clear(_iwram);
                Boot();
                break;
            case 0x27: c.Halted = true; break; // CustomHalt: halt and stop alike
            case 0x2A:
                for (uint i = 0; i < 36; i++) Write32(r[0] + i * 4, GbaBios.ReturnStub, i != 0);
                break;
            default: break; // the BIOS sound driver and the undocumented functions: nothing
        }
        // r3 as the console's BIOS leaves it (seen by running it): games may read it
        switch (n)
        {
            case 0x01 or 0x0B or 0x14 or 0x15 or 0x16 or 0x17: r[3] = 0x170; break;
            case 0x04 or 0x05 or 0x10 or 0x11 or 0x12: r[3] = 0; break;
            case 0x0D: r[3] = 0x4000; break;
            case 0x0C: r[3] = _fastSetLast; break;
        }
        if (slow && _now > start) SpendInterruptible(start);
    }

    /// <summary>
    /// The decompressors refuse some sources and write nothing (seen by running the console's BIOS; GBATEK does not say,
    /// docs/site/errata.md). LZ77, RL and the Diff filters (11h, 12h, 14h-18h) refuse a source whose address bits 25-27 are
    /// all zero (the BIOS, unused memory below 02000000h, and every address from 10000000h up whose bits 25-27 are clear) and
    /// one whose end, source + 4 + the header's size, has bits 25-27 all zero (it wraps past 0FFFFFFFh). Huffman (13h) checks
    /// the start only. BitUnPack (10h) checks both, its end being source + the length in its info block (one end case seen,
    /// FFFFFFFFh + 108h). A refused call leaves r0 past the header (r0 unchanged for BitUnPack and
    /// Huffman) and r3 as the console leaves it. Super Mario Advance 3 decodes from the BIOS region; Riviera - The Promised
    /// Land from FFFFFFFFh, and without the refusal fills work RAM with garbage.
    /// </summary>
    bool DecompressRefused(int n, uint src)
    {
        if (n is < 0x10 or > 0x18) return false;
        if ((src & 0x0E000000) == 0) return true;
        if (n == 0x13) return false;
        if (n == 0x10) return (src + (PeekByte(Cpu.R[2]) | (uint)PeekByte(Cpu.R[2] + 1) << 8) & 0x0E000000) == 0;
        uint size = PeekWord(src & ~3u) >> 8;
        return (src + 4 + size & 0x0E000000) == 0;
    }

    /// <summary>Cycles a BIOS function still has to spend in the busy loop.</summary>
    long _biosBusy;

    /// <summary>
    /// The function's effects are done; the time it took (from <paramref name="start"/>) is given back and spent instead in
    /// the busy loop, in system mode with the caller's IRQ setting, so interrupts are serviced during it as on the console.
    /// Events only run between instructions, so nothing has seen the time the function used yet.
    /// </summary>
    void SpendInterruptible(long start)
    {
        _biosBusy = _now - start;
        _now = start;
        bool irqOff = (Cpu.Spsr & 0x80) != 0;
        Cpu.SwitchMode(Arm7.ModeSys);
        Cpu.I = irqOff;
        Cpu.Jump(GbaBios.BusyLoop);
    }

    void BusyCheck()
    {
        if (_biosBusy > 0)
        {
            long n = Math.Clamp(_nextEvent - _now, 1, _biosBusy);
            Idle((int)Math.Min(n, 1 << 20));
            _biosBusy -= Math.Min(n, 1 << 20);
            return;
        }
        Cpu.SwitchMode(Arm7.ModeSvc);
        Cpu.I = true;
        Cpu.Jump(GbaBios.SwiExit);
    }

    /// <summary>The decompressed size in a compressed data header (for the time a function takes; measured by running the
    /// original BIOS on the same data, black box: the per-byte costs in Swi are the measured averages).</summary>
    int BiosSize(uint src) => (int)Math.Min(PeekByte((src & ~3u) + 1) | PeekByte((src & ~3u) + 2) << 8 | PeekByte((src & ~3u) + 3) << 16, 0x100000);

    // ---------------------------------------------------------------- reset

    void SoftReset()
    {
        byte flag = _iwram[0x7FFA];
        Array.Clear(_iwram, 0x7E00, 0x200);
        StartAt(flag == 0 ? 0x08000000u : 0x02000000u);
    }

    /// <summary>SWI 01h: clears the memory and registers <paramref name="flags"/> selects; the screen always goes to forced blank.</summary>
    void RegisterRamReset(uint flags)
    {
        if ((flags & 1) != 0) Array.Clear(_ewram);
        if ((flags & 2) != 0) Array.Clear(_iwram, 0, 0x7E00);
        if ((flags & 4) != 0) Array.Clear(Ppu.Palette);
        if ((flags & 8) != 0) Array.Clear(Ppu.Vram);
        if ((flags & 16) != 0) Array.Clear(Ppu.Oam);
        if ((flags & 32) != 0)
        {
            for (uint a = 0x120; a < 0x12C; a += 2) Write16(0x04000000 + a, 0, false);
            Write16(0x04000134, 0x8000, false);
            Write16(0x04000128, 0, false);
            for (uint a = 0x140; a < 0x15A; a += 2) Write16(0x04000000 + a, 0, false);
        }
        if ((flags & 64) != 0)
        {
            Write16(0x04000084, 0, false);
            for (uint a = 0x60; a < 0x82; a += 2) Write16(0x04000000 + a, 0, false);
            Write16(0x04000082, 0x0880, false); // also empties both FIFOs
            Write16(0x04000082, 0, false);
            Write16(0x04000084, 0x80, false);
            for (uint a = 0x90; a < 0xA0; a += 2) Write16(0x04000000 + a, 0, false);
            Write16(0x04000070, 0x40, false);
            for (uint a = 0x90; a < 0xA0; a += 2) Write16(0x04000000 + a, 0, false);
            Write16(0x04000070, 0, false);
            Write16(0x04000084, 0, false);
        }
        if ((flags & 128) != 0)
        {
            for (uint a = 0x00; a < 0x56; a += 2) Write16(0x04000000 + a, 0, false);
            Write16(0x04000020, 0x100, false); Write16(0x04000026, 0x100, false);
            Write16(0x04000030, 0x100, false); Write16(0x04000036, 0x100, false);
            for (uint a = 0xB0; a < 0xE0; a += 2) Write16(0x04000000 + a, 0, false);
            for (uint a = 0x100; a < 0x110; a += 2) Write16(0x04000000 + a, 0, false);
            Write16(0x04000132, 0, false);
            Write16(0x04000200, 0, false);
            Write16(0x04000202, 0xFFFF, false);
            Write16(0x04000204, 0, false);
            Write16(0x04000208, 0, false);
        }
        Write16(0x04000000, 0x0080, false);
    }

    // ---------------------------------------------------------------- waiting

    ushort BiosIf
    {
        get => (ushort)(_iwram[0x7FF8] | _iwram[0x7FF9] << 8);
        set { _iwram[0x7FF8] = (byte)value; _iwram[0x7FF9] = (byte)(value >> 8); }
    }

    void IntrWait(bool discard, ushort flags)
    {
        Write16(0x04000208, 1, false);
        if (discard) BiosIf = (ushort)(BiosIf & ~flags);
        // wait in system mode with IRQs enabled, so the game's handler runs (and sets the BIOS flags)
        Cpu.SwitchMode(Arm7.ModeSys);
        Cpu.I = false;
        Cpu.R[11] = 0x1F;
        // The console's BIOS waits 16 bytes down the caller's stack: it saves the caller's LR, its own return address and
        // r4 there (seen by running it, values from the stack while it waits; the word at SP-8 was 0 in every case looked
        // at). The IRQ handlers that run during the wait therefore start 16 bytes lower. Tennis no Ouji-sama 2004 reads a
        // stack word it never wrote, and only finds the zero it needs at the console's depth.
        uint sp = Cpu.R[13];
        Write32(sp - 4, Cpu.R[14], false);
        Write32(sp - 8, 0, true);
        Write32(sp - 12, IntrWaitReturn, true);
        Write32(sp - 16, Cpu.R[4], true);
        Cpu.R[13] = sp - IntrWaitStack;
        Cpu.Jump(GbaBios.IntrWaitLoop);
    }

    uint PeekWord(uint a) => (uint)(PeekByte(a) | PeekByte(a + 1) << 8 | PeekByte(a + 2) << 16 | PeekByte(a + 3) << 24);

    /// <summary>Bytes IntrWait keeps on the caller's stack while it waits.</summary>
    const uint IntrWaitStack = 16;
    /// <summary>The return address inside the console's BIOS that IntrWait leaves on the stack (seen by running it).</summary>
    const uint IntrWaitReturn = 0x170;

    void IntrWaitCheck()
    {
        ushort want = (ushort)Cpu.R[1];
        ushort got = (ushort)(BiosIf & want);
        if (got == 0)
        {
            // While the console's BIOS waits, r11 holds 1Fh and r12 the I/O base 04000000h (seen by running it: the registers
            // its IRQ handler is entered with). Its SWI handler saves and restores both, so callers never see them, but an IRQ
            // handler does: Bubble Bobble - Old & New and Elevator Action - Old & New store the BIOS flags at [r12 - 8]
            // (03FFFFF8h, the work RAM mirror of 03007FF8h) and wait forever without it.
            Cpu.R[12] = 0x04000000;
            Cpu.Halted = true;
            return;
        }
        BiosIf = (ushort)(BiosIf & ~got);
        // (a state saved mid-wait by a build that kept nothing on the stack has no frame to drop)
        if (PeekWord(Cpu.R[13] + 4) == IntrWaitReturn && PeekWord(Cpu.R[13] + 8) == 0) Cpu.R[13] += IntrWaitStack;
        Cpu.SwitchMode(Arm7.ModeSvc);
        Cpu.I = true;
        Cpu.Jump(GbaBios.SwiExit);
    }

    // ---------------------------------------------------------------- arithmetic

    void Div(int num, int den)
    {
        uint[] r = Cpu.R;
        if (den == 0)
        {
            // the BIOS loops forever; answer something that keeps the game going
            r[0] = num < 0 ? 0xFFFFFFFF : 1;
            r[1] = (uint)num;
            r[3] = 1;
        }
        else
        {
            long q = (long)num / den;
            long m = (long)num % den;
            r[0] = (uint)(int)q;
            r[1] = (uint)(int)m;
            r[3] = (uint)Math.Abs(q);
        }
        Idle(250);
    }

    /// <summary>Integer square root (the largest value whose square does not exceed <paramref name="v"/>).</summary>
    public static uint ISqrt(uint v)
    {
        uint res = 0, bit = 1u << 30;
        while (bit > v) bit >>= 2;
        while (bit != 0)
        {
            if (v >= res + bit) { v -= res + bit; res = (res >> 1) + bit; }
            else res >>= 1;
            bit >>= 2;
        }
        return res;
    }

    /// <summary>SWI 09h: the angle of a 1.1.14 tangent, -4000h..4000h for -pi/2..pi/2 (a signed 32-bit result).</summary>
    public static uint ArcTan(short tan)
    {
        double a = Math.Atan(tan / 16384.0);
        return (uint)(int)Math.Round(a / (Math.PI / 2) * 0x4000); // negative angles come back sign-extended
    }

    /// <summary>SWI 0Ah: the angle of the vector (x, y), 0..FFFFh for 0..2 pi.</summary>
    public static uint ArcTan2(short x, short y)
    {
        if (x == 0 && y == 0) return 0;
        double a = Math.Atan2(y, x);
        if (a < 0) a += 2 * Math.PI;
        return (uint)(int)Math.Round(a / (2 * Math.PI) * 0x10000) & 0xFFFF;
    }

    /// <summary>Sine of the 256 BIOS angles, 1.14 fixed point.</summary>
    static readonly short[] Sine = BuildSine();

    static short[] BuildSine()
    {
        var t = new short[256];
        for (int i = 0; i < 256; i++) t[i] = (short)Math.Round(Math.Sin(i * Math.PI / 128) * 0x4000);
        return t;
    }

    (uint, uint) BgAffineSet(uint src, uint dst, int count)
    {
        for (int i = 0; i < count && i < 0x10000; i++, src += 20, dst += 16)
        {
            int cx = (int)Read32(src, false), cy = (int)Read32(src + 4, true);
            int dx = (short)Read16(src + 8, true), dy = (short)Read16(src + 10, true);
            int sx = (short)Read16(src + 12, true), sy = (short)Read16(src + 14, true);
            int angle = (int)(Read16(src + 16, true) >> 8);
            int sin = Sine[angle], cos = Sine[(angle + 64) & 255];
            int pa = cos * sx >> 14, pb = -(sin * sx >> 14), pc = sin * sy >> 14, pd = cos * sy >> 14;
            Write16(dst, (ushort)pa, false); Write16(dst + 2, (ushort)pb, true);
            Write16(dst + 4, (ushort)pc, true); Write16(dst + 6, (ushort)pd, true);
            Write32(dst + 8, (uint)(cx - (pa * dx + pb * dy)), true);
            Write32(dst + 12, (uint)(cy - (pc * dx + pd * dy)), true);
            Idle(95);
        }
        return (src, dst);
    }

    (uint, uint) ObjAffineSet(uint src, uint dst, int count, int offset)
    {
        for (int i = 0; i < count && i < 0x10000; i++, src += 8, dst += (uint)(offset * 4))
        {
            int sx = (short)Read16(src, false), sy = (short)Read16(src + 2, true);
            int angle = (int)(Read16(src + 4, true) >> 8);
            int sin = Sine[angle], cos = Sine[(angle + 64) & 255];
            Write16(dst, (ushort)(cos * sx >> 14), false);
            Write16(dst + (uint)offset, (ushort)-(sin * sx >> 14), false);
            Write16(dst + (uint)offset * 2, (ushort)(sin * sy >> 14), false);
            Write16(dst + (uint)offset * 3, (ushort)(cos * sy >> 14), false);
            Idle(65);
        }
        return (src, dst);
    }

    /// <summary>SWI 1Fh: wave frequency [wa+4] divided by 2^((180 - key - fine/256) / 12).</summary>
    uint MidiKey2Freq(uint wa, byte key, byte fine)
    {
        uint freq = Read32(wa + 4, false);
        double v = freq / Math.Pow(2, (180 - key - fine / 256.0) / 12);
        Idle(115);
        return v >= uint.MaxValue ? uint.MaxValue : (uint)v;
    }

    // ---------------------------------------------------------------- copies

    /// <summary>The copy functions do nothing when the source starts or ends in the BIOS.</summary>
    static bool SourceInBios(uint src, uint bytes) => src < 0x4000 || src + bytes < 0x4000;

    /// <summary>
    /// SWI 0Bh. Word copies align the addresses down; a misaligned halfword source reads rotated, as the CPU's LDRH does
    /// (GBATEK "ARM Unpredictable Things"); both seen by running the original BIOS. Returns what r0 / r1 hold on return (seen by running the original BIOS):
    /// for words the source and destination after the last unit (fill: the source after its one read), for halfwords the
    /// addresses as given.
    /// </summary>
    (uint, uint) CpuSet(uint src, uint dst, uint ctl)
    {
        int count = (int)(ctl & 0x1FFFFF);
        bool fill = (ctl & 0x1000000) != 0, words = (ctl & 0x4000000) != 0;
        uint unit = words ? 4u : 2u;
        uint src0 = src, dst0 = dst;
        if (SourceInBios(src, (uint)count * unit)) return (src, dst);
        uint v = 0;
        for (int i = 0; i < count; i++)
        {
            if (!fill || i == 0)
            {
                v = words ? Read32(src & ~3u, i != 0) : Read16(src & ~1u, i != 0) >> (int)(src & 1) * 8;
                src += unit;
            }
            if (words) Write32(dst & ~3u, v, i != 0);
            else Write16(dst & ~1u, (ushort)v, i != 0);
            dst += unit;
        }
        return words ? (src, dst) : (src0, dst0);
    }

    /// <summary>SWI 0Ch: words in blocks of 8 (the count rounded up), addresses aligned down. Returns the ends as CpuSet
    /// does, keeping the low bits given (fill: the source unchanged).</summary>
    (uint, uint) CpuFastSet(uint src, uint dst, uint ctl)
    {
        int count = (int)((ctl & 0x1FFFFF) + 7 & ~7u);
        bool fill = (ctl & 0x1000000) != 0;
        _fastSetLast = Cpu.R[3];
        if (SourceInBios(src & ~3u, (uint)count * 4)) return (src, dst);
        uint v = fill ? Read32(src & ~3u, false) : 0;
        for (int i = 0; i < count; i++)
        {
            if (!fill) { v = Read32(src & ~3u, (i & 7) != 0); src += 4; }
            if ((i & 7) == 1) _fastSetLast = v;
            Write32(dst & ~3u, v, (i & 7) != 0);
            dst += 4;
        }
        return (src, dst);
    }

    /// <summary>The second word of the last block of 8 CpuFastSet stored (the fill value): the console's BIOS leaves it in r3.</summary>
    [NonState] uint _fastSetLast;

    // ---------------------------------------------------------------- unpacking

    (uint, uint) BitUnPack(uint src, uint dst, uint info)
    {
        int len = (int)Read16(info, false);
        int sw = (int)Read8(info + 2, true), dw = (int)Read8(info + 3, true);
        uint offset = Read32(info + 4, true);
        bool zeroToo = (offset & 0x80000000) != 0;
        offset &= 0x7FFFFFFF;
        if (sw is not (1 or 2 or 4 or 8) || dw is not (1 or 2 or 4 or 8 or 16 or 32)) return (src, dst);
        dst &= ~3u;
        uint acc = 0;
        int bits = 0;
        uint smask = (1u << sw) - 1;
        bool first = true;
        for (int i = 0; i < len; i++)
        {
            uint b = Read8(src + (uint)i, i != 0);
            for (int k = 0; k < 8; k += sw)
            {
                uint u = b >> k & smask;
                if (u != 0 || zeroToo) u += offset;
                if (dw < 32) u &= (1u << dw) - 1;
                acc |= u << bits;
                bits += dw;
                if (bits >= 32)
                {
                    Write32(dst, acc, !first);
                    first = false;
                    dst += 4;
                    acc = 0;
                    bits = 0;
                }
            }
        }
        Idle(len * (8 / sw) * 26);
        return (src + (uint)len, dst);
    }

    /// <summary>Writes decompressed bytes 8 bits at a time, or 16 bits at a time (VRAM variants) once a pair is complete.</summary>
    struct ByteSink(Gba gba, uint dst, bool halfwords)
    {
        uint _dst = dst;
        int _pending = -1;
        bool _seq;

        public void Put(byte b)
        {
            if (!halfwords)
            {
                gba.Write8(_dst++, b, _seq);
                _seq = true;
                return;
            }
            if ((_dst & 1) == 0) { _pending = b; _dst++; return; }
            gba.Write16(_dst - 1, (ushort)((_pending < 0 ? 0 : _pending) | b << 8), _seq);
            _seq = true;
            _pending = -1;
            _dst++;
        }
    }

    /// <summary>The last 4 KiB LZ77 wrote (back references read it, so the VRAM variant needs no reads of VRAM).</summary>
    [NonState] readonly byte[] _lzWindow = new byte[0x1000];

    (uint, uint) Lz77(uint src, uint dst, bool vram)
    {
        uint header = Read32(src & ~3u, false);
        int size = (int)(header >> 8);
        src = (src & ~3u) + 4;
        var sink = new ByteSink(this, dst, vram);
        // a back reference may read bytes of the halfword not yet written (VRAM variant): keep a window of our own
        var window = _lzWindow;
        int written = 0;
        while (written < size)
        {
            byte flags = (byte)Read8(src++, true);
            for (int k = 0; k < 8 && written < size; k++, flags <<= 1)
            {
                if ((flags & 0x80) == 0)
                {
                    byte b = (byte)Read8(src++, true);
                    window[written & 0xFFF] = b;
                    sink.Put(b);
                    written++;
                }
                else
                {
                    int b1 = (int)Read8(src++, true), b2 = (int)Read8(src++, true);
                    int n = (b1 >> 4) + 3, disp = ((b1 & 0xF) << 8 | b2) + 1;
                    for (int j = 0; j < n && written < size; j++)
                    {
                        byte b = written >= disp ? window[(written - disp) & 0xFFF] : (byte)0;
                        window[written & 0xFFF] = b;
                        sink.Put(b);
                        written++;
                    }
                }
            }
        }
        return (src, dst + (uint)size);
    }

    (uint, uint) RunLength(uint src, uint dst, bool vram)
    {
        uint header = Read32(src & ~3u, false);
        int size = (int)(header >> 8);
        src = (src & ~3u) + 4;
        var sink = new ByteSink(this, dst, vram);
        int written = 0;
        while (written < size)
        {
            int flag = (int)Read8(src++, true);
            if ((flag & 0x80) != 0)
            {
                int n = (flag & 0x7F) + 3;
                byte b = (byte)Read8(src++, true);
                for (int j = 0; j < n && written < size; j++, written++) sink.Put(b);
            }
            else
            {
                int n = (flag & 0x7F) + 1;
                for (int j = 0; j < n && written < size; j++, written++) sink.Put((byte)Read8(src++, true));
            }
        }
        return (src, dst + (uint)size);
    }

    (uint, uint) Huffman(uint src, uint dst)
    {
        src &= ~3u;
        dst &= ~3u;
        uint header = Read32(src, false);
        int bitsPer = (int)(header & 0xF);
        if (bitsPer == 0) bitsPer = 8;
        int size = (int)(header >> 8);
        uint tree = src + 4;
        int treeSize = (int)Read8(tree, true);
        uint root = tree + 1;
        uint stream = tree + (uint)(treeSize * 2 + 2);
        uint node = root;
        uint acc = 0;
        int accBits = 0;
        int written = 0;
        bool first = true;
        uint dataMask = bitsPer >= 32 ? 0xFFFFFFFF : (1u << bitsPer) - 1;
        int guard = 0;
        while (written < size)
        {
            uint word = Read32(stream, true);
            stream += 4;
            for (int bit = 31; bit >= 0 && written < size; bit--)
            {
                int dir = (int)(word >> bit & 1);
                uint cur = Read8(node, true);
                uint next = (node & ~1u) + (cur & 0x3F) * 2 + 2 + (uint)dir;
                bool isData = (cur & (dir == 0 ? 0x80u : 0x40u)) != 0;
                if (!isData) { node = next; continue; }
                uint value = Read8(next, true) & dataMask;
                node = root;
                acc |= value << accBits;
                accBits += bitsPer;
                if (accBits >= 32)
                {
                    Write32(dst, acc, !first);
                    first = false;
                    dst += 4;
                    written += 4;
                    acc = 0;
                    accBits = 0;
                }
            }
            // a corrupt tree that never reaches data must not hang the emulator
            if (++guard > 0x1000000) break;
        }
        return (stream, dst);
    }

    (uint, uint) Diff8(uint src, uint dst, bool vram)
    {
        uint header = Read32(src & ~3u, false);
        int size = (int)(header >> 8);
        src = (src & ~3u) + 4;
        var sink = new ByteSink(this, dst, vram);
        byte v = 0;
        for (int i = 0; i < size; i++)
        {
            v += (byte)Read8(src++, true);
            sink.Put(v);
        }
        return (src, dst + (uint)size);
    }

    (uint, uint) Diff16(uint src, uint dst)
    {
        uint header = Read32(src & ~3u, false);
        int size = (int)(header >> 8) & ~1;
        src = (src & ~3u) + 4;
        dst &= ~1u;
        ushort v = 0;
        for (int i = 0; i < size; i += 2)
        {
            v += (ushort)Read16(src, true);
            src += 2;
            Write16(dst, v, i != 0);
            dst += 2;
        }
        return (src, dst);
    }
}
