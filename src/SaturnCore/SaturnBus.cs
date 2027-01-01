using System.Runtime.CompilerServices;
using Sh2Core;

namespace SaturnCore;

/// <summary>
/// The Saturn's board: the memories, the address map both SH-2s see, and the clock that runs every chip.
/// <para>The map (the SH-2's address bits 26-0; bits 31-29 choose the cache, 28-27 are ignored; Saturn Overview manual ST-103,
/// SCU manual ST-097 chapter 1): 00000000h BIOS ROM 512 KB (mirrored to 000FFFFFh), 00100000h SMPC, 00180000h backup RAM 32 KB on
/// the odd bytes, 00200000h low work RAM 1 MB, 01000000h a write raises the slave's FRT input capture, 01800000h the master's,
/// 02000000h-04FFFFFFh the cartridge (A-bus CS0 / CS1; nothing plugged in reads FFh, the ID at 04FFFFFFh too), 05800000h the CD
/// block (A-bus CS2), 05A00000h sound RAM 512 KB, 05B00000h SCSP registers, 05C00000h VDP1 VRAM 512 KB, 05C80000h VDP1 frame
/// buffer 256 KB, 05D00000h VDP1 registers, 05E00000h VDP2 VRAM 512 KB, 05F00000h VDP2 colour RAM 4 KB, 05F80000h VDP2
/// registers, 05FE0000h SCU registers, 06000000h high work RAM 1 MB (mirrored to 07FFFFFFh).</para>
/// <para>Time: <see cref="Now"/> is the master SH-2's clock in states of the system clock (26.8466 MHz NTSC in the 320 mode,
/// 28.6364 MHz in the 352 mode; PAL 26.6875 / 28.4375). The master runs in slices of <see cref="SliceStates"/>, the slave
/// catches up to it after each, then the SCU's DSP, the SMPC and the CD block; VDP2 draws a line at its H-blank, the sound CPU
/// and the SCSP catch up once a line and whenever an SH-2 touches them. A line is 1708 states (427 dots of 4 states) in the
/// 320 mode and 1820 (455 dots) in the 352 mode; a frame 263 lines (NTSC) or 313 (PAL) (unverified: the line and dot counts
/// are taken from the dot clocks the SMPC manual gives).</para>
/// </summary>
public sealed partial class SaturnBus
{
    public const int BiosSize = 512 * 1024, WramSize = 1024 * 1024, BackupSize = 32 * 1024;

    [NonState] public readonly byte[] Bios = new byte[BiosSize];
    public readonly byte[] LowWram = new byte[WramSize];
    public readonly byte[] HighWram = new byte[WramSize];
    /// <summary>The 32 KB backup RAM (the console's battery-kept memory: the game's save).</summary>
    public readonly byte[] Backup = new byte[BackupSize];

    public Sh2 Master { get; }
    public Sh2 Slave { get; }
    public Smpc Smpc { get; }
    public Scu Scu { get; }
    public Vdp1 Vdp1 { get; }
    public Vdp2 Vdp2 { get; }
    public CdBlock Cd { get; }
    public Scsp Scsp { get; }

    [NonState] readonly CpuBus _masterBus, _slaveBus;

    /// <summary>The slave SH-2 runs (SSHON) or is held in reset (SSHOFF, the power-on state).</summary>
    public bool SlaveRunning;
    /// <summary>The 352 mode's faster clock (CKCHG352) or the 320 mode's (the power-on state).</summary>
    public bool Clock352;
    /// <summary>A PAL console (313 lines, its own clocks).</summary>
    public bool Pal;
    /// <summary>The master clock at which the current frame started, and the line being run.</summary>
    public long FrameStart;
    public int Line;
    /// <summary>Frames since power on.</summary>
    public long FrameCounter;

    /// <summary>States the master runs before the slave and the other chips catch up (the scheduler's grain).</summary>
    [NonState] public int SliceStates = 32;

    public SaturnBus()
    {
        _masterBus = new CpuBus(this, false);
        _slaveBus = new CpuBus(this, true);
        Master = new Sh2(_masterBus);
        Slave = new Sh2(_slaveBus);
        Smpc = new Smpc(this);
        Scu = new Scu(this);
        Vdp1 = new Vdp1(this);
        Vdp2 = new Vdp2(this);
        Cd = new CdBlock(this);
        Scsp = new Scsp(this);
        Wire();
    }

    void Wire()
    {
        Master.Attach(_masterBus);
        Slave.Attach(_slaveBus);
        Slave.SlaveMode = true;
        Master.IrlAcknowledge = Scu.Acknowledge;
        Slave.IrlAcknowledge = null;
        MapFetch(Master);
        MapFetch(Slave);
    }

    // wait states of a fetch (cache-through or cache off / cached with the cache on; unverified, estimated from the memory
    // types: SDRAM for the high work RAM, DRAM for the low, ROM for the BIOS)
    void MapFetch(Sh2 cpu)
    {
        cpu.UnmapFetch();
        cpu.MapFetch(0x00000000, 0x00100000, Bios, 8, 0);
        cpu.MapFetch(0x00200000, 0x00200000, LowWram, 6, 0);
        cpu.MapFetch(0x06000000, 0x02000000, HighWram, 2, 0);
    }

    /// <summary>The master SH-2's clock.</summary>
    public long Now
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Master.Cycles;
    }

    /// <summary>The system clock in Hz.</summary>
    public long ClockHz => Pal ? (Clock352 ? 28437500 : 26687500) : (Clock352 ? 28636363 : 26846591);
    public int LineStates => Clock352 ? 1820 : 1708;
    public int LinesPerFrame => Pal ? 313 : 263;

    public void SetBios(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        Array.Clear(Bios);
        image.AsSpan(0, Math.Min(image.Length, BiosSize)).CopyTo(Bios);
    }

    /// <summary>Power on: memories cleared (the backup RAM is the game's save and stays), every chip reset, the master starting
    /// at the BIOS's reset vector, the slave and the sound CPU held.</summary>
    public void PowerOn()
    {
        Array.Clear(LowWram);
        Array.Clear(HighWram);
        Master.PowerOn();
        Slave.PowerOn();
        Smpc.Reset();
        Scu.Reset();
        Vdp1.Reset();
        Vdp2.Reset();
        Cd.Reset();
        Scsp.Reset();
        SlaveRunning = false;
        Clock352 = false;
        FrameStart = 0;
        Line = 0;
        FrameCounter = 0;
        Master.Reset();
    }

    /// <summary>SYSRES: everything but the SMPC and the memories starts again.</summary>
    internal void SystemReset()
    {
        long now = Now;
        Scu.Reset();
        Vdp1.Reset();
        Vdp2.Reset();
        Scsp.Reset();
        SlaveRunning = false;
        Master.Reset();
        Master.Cycles = Math.Max(Master.Cycles, now);
        Slave.Cycles = Master.Cycles;
    }

    /// <summary>CKCHG352 / CKCHG320: the system clock changes; VDP1, VDP2, the SCU and the SCSP go back to their power-on
    /// values, the slave stops, the CD block and the work RAMs keep theirs, and the master gets an NMI that returns it to the
    /// BIOS's clock change routine (SMPC manual ST-169, CKCHG352 remarks). The manual says VRAM is not retained; it is kept
    /// here as it stands (unverified what it holds).</summary>
    internal void ChangeClock(bool to352)
    {
        Clock352 = to352;
        SlaveRunning = false;
        Scu.Reset();
        Vdp1.Reset();
        Vdp2.Reset();
        bool sound = Scsp.CpuRunning; // the 68EC000 is not among the LSIs the manual lists (unverified)
        Scsp.Reset();
        Scsp.CpuRunning = sound;
        Master.Nmi();
    }

    internal void SlaveOn(bool on)
    {
        if (on && !SlaveRunning)
        {
            Slave.PowerOn();
            Slave.Cycles = Now;
            Slave.IrlAcknowledge = null;
            Slave.Reset();
        }
        SlaveRunning = on;
    }

    /// <summary>The 68EC000 runs (SNDON) or is held in reset (SNDOFF).</summary>
    public bool SoundCpuRunning => Scsp.CpuRunning;
    internal void SoundCpuOn(bool on) => Scsp.SetCpuRunning(on);

    /// <summary>A DMA's bus time (the SH-2s are not held: the SCU's DMA runs beside them; kept as a count for the tests).</summary>
    internal void ChargeDma(int states) => DmaStates += states;
    [NonState] public long DmaStates;

    // ------------------------------------------------------------------ running

    /// <summary>Runs one frame: VDP2 line by line, VDP1's frame changes and the V-blank interrupts at their lines.</summary>
    public void RunFrame()
    {
        int lines = LinesPerFrame;
        int visible = Vdp2.VisibleLines;
        for (Line = 0; Line < lines; Line++)
        {
            long lineStart = FrameStart + (long)Line * LineStates;
            int hblank = Clock352 ? 352 * 4 : 320 * 4;
            if (Line == 0)
            {
                Vdp2.VBlank = false;
                Vdp1.VBlankOut();
                Scu.VBlankOut();
            }
            RunTo(lineStart + hblank);
            if (Line < visible) Vdp2.DrawLine(Line);
            Vdp2.HBlank = true;
            Scu.HBlankIn();
            int t1 = Scu.Timer1Due();
            if (t1 >= 0 && t1 * 4 < LineStates - hblank)
            {
                RunTo(lineStart + hblank + t1 * 4);
                Scu.Raise(Scu.IrqTimer1);
            }
            if (Line == visible - 1)
            {
                RunTo(lineStart + LineStates);
                Vdp2.HBlank = false;
                VBlankIn();
                continue;
            }
            RunTo(lineStart + LineStates);
            Vdp2.HBlank = false;
            Scsp.CatchUp();
        }
        Scsp.CatchUp();
        FrameStart += (long)lines * LineStates;
        FrameCounter++;
    }

    void VBlankIn()
    {
        Vdp2.VBlank = true;
        Vdp2.FrameDone();
        Vdp1.VBlankIn();
        Smpc.VBlankIn();
        Scu.Raise(Scu.IrqVBlankIn);
    }

    // The slave SH-2 gets no blank interrupts: the BIOS enables only its FRT input capture (Sega's Dual CPU User's Guide
    // ST-202, 4.4), and with the V-blank-in and H-blank-in on its IRL lines the slave of Area 51 and Astal hung in the BIOS
    // instead of running the game's slave code.

    /// <summary>Runs every chip to <paramref name="until"/> (the master clock).</summary>
    public void RunTo(long until)
    {
        while (Master.Cycles < until)
        {
            long to = Math.Min(until, Master.Cycles + SliceStates);
            long ev = Smpc.NextEvent;
            if (ev < to && ev > Master.Cycles) to = ev;
            long before = Master.Cycles;
            Master.Run(to);
            long now = Master.Cycles;
            if (SlaveRunning) Slave.Run(now);
            else Slave.Cycles = now;
            long ran = now - before;
            Scu.Dsp.Run(ran);
            Smpc.Run(now);
            Smpc.Tick(ran, ClockHz);
            Cd.Run(now);
            Vdp1.Run(now);
        }
    }

    // ------------------------------------------------------------------ the CPU buses

    /// <summary>One SH-2's view of the board (the two differ only in which FRT input-capture write is which).</summary>
    sealed class CpuBus(SaturnBus m, bool slave) : ISh2Bus
    {
        Sh2 Cpu => slave ? m.Slave : m.Master;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void Wait(uint a, int through)
        {
            if (a >= 0x20000000 || !Cpu.CacheOn) Cpu.Cycles += through;
        }

        public ushort Fetch16(uint a) => Read16(a);

        public byte Read8(uint a)
        {
            uint p = a & 0x07FFFFFF;
            switch (p >> 20)
            {
                case 0x00: Wait(a, 8); return m.Bios[p & (BiosSize - 1)];
                case 0x01:
                    Cpu.Cycles += 4;
                    if (p < 0x00180000) return m.Smpc.Read(p);
                    return (p & 1) != 0 ? m.Backup[(p >> 1) & (BackupSize - 1)] : (byte)0xFF;
                case 0x02: case 0x03: Wait(a, 6); return m.LowWram[p & (WramSize - 1)];
                case >= 0x60: Wait(a, 2); return m.HighWram[p & (WramSize - 1)];
                default:
                    Cpu.Cycles += 10;
                    { ushort w = m.ReadB16(p & ~1u); return (p & 1) == 0 ? (byte)(w >> 8) : (byte)w; }
            }
        }

        public ushort Read16(uint a)
        {
            uint p = a & 0x07FFFFFF;
            switch (p >> 20)
            {
                case 0x00: { Wait(a, 8); int o = (int)(p & (BiosSize - 1)); return (ushort)(m.Bios[o] << 8 | m.Bios[o + 1]); }
                case 0x01: return (ushort)(Read8(a) << 8 | Read8(a + 1));
                case 0x02: case 0x03: { Wait(a, 6); int o = (int)(p & (WramSize - 1)); return (ushort)(m.LowWram[o] << 8 | m.LowWram[o + 1]); }
                case >= 0x60: { Wait(a, 2); int o = (int)(p & (WramSize - 1)); return (ushort)(m.HighWram[o] << 8 | m.HighWram[o + 1]); }
                default: Cpu.Cycles += 10; return m.ReadB16(p);
            }
        }

        public uint Read32(uint a)
        {
            uint p = a & 0x07FFFFFF;
            switch (p >> 20)
            {
                case 0x00: { Wait(a, 8); int o = (int)(p & (BiosSize - 1)); return Be32(m.Bios, o); }
                case 0x02: case 0x03: { Wait(a, 6); return Be32(m.LowWram, (int)(p & (WramSize - 1))); }
                case >= 0x60: { Wait(a, 2); return Be32(m.HighWram, (int)(p & (WramSize - 1))); }
                default:
                    if (p >> 20 == 0x01) return (uint)(Read16(a) << 16 | Read16(a + 2));
                    Cpu.Cycles += 12;
                    return m.ReadB32(p);
            }
        }

        public void Write8(uint a, byte v)
        {
            uint p = a & 0x07FFFFFF;
            switch (p >> 20)
            {
                case 0x00: return;
                case 0x01:
                    Cpu.Cycles += 4;
                    if (p < 0x00180000) m.Smpc.Write(p, v);
                    else if ((p & 1) != 0) m.Backup[(p >> 1) & (BackupSize - 1)] = v;
                    return;
                case 0x02: case 0x03: Wait(a, 6); m.LowWram[p & (WramSize - 1)] = v; return;
                case >= 0x60: Wait(a, 2); m.HighWram[p & (WramSize - 1)] = v; return;
                default: Cpu.Cycles += 10; m.WriteB8(p, v); return;
            }
        }

        public void Write16(uint a, ushort v)
        {
            uint p = a & 0x07FFFFFF;
            switch (p >> 20)
            {
                case 0x00: return;
                case 0x01: Write8(a, (byte)(v >> 8)); Write8(a + 1, (byte)v); return;
                case 0x02: case 0x03: { Wait(a, 6); int o = (int)(p & (WramSize - 1)); m.LowWram[o] = (byte)(v >> 8); m.LowWram[o + 1] = (byte)v; return; }
                case >= 0x60: { Wait(a, 2); int o = (int)(p & (WramSize - 1)); m.HighWram[o] = (byte)(v >> 8); m.HighWram[o + 1] = (byte)v; return; }
                default: Cpu.Cycles += 10; m.WriteB16(p, v); return;
            }
        }

        public void Write32(uint a, uint v)
        {
            uint p = a & 0x07FFFFFF;
            switch (p >> 20)
            {
                case 0x00: return;
                case 0x02: case 0x03: { Wait(a, 6); Wr32(m.LowWram, (int)(p & (WramSize - 1)), v); return; }
                case >= 0x60: { Wait(a, 2); Wr32(m.HighWram, (int)(p & (WramSize - 1)), v); return; }
                default:
                    if (p >> 20 == 0x01) { Write16(a, (ushort)(v >> 16)); Write16(a + 2, (ushort)v); return; }
                    Cpu.Cycles += 12;
                    m.WriteB32(p, v);
                    return;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint Be32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Wr32(byte[] b, int o, uint v)
    {
        b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
    }

    // ------------------------------------------------------------------ everything past the work RAMs (16- and 32-bit devices)

    /// <summary>A 16-bit read of the area 01000000h-05FFFFFFh (the FRT links read as nothing, the cartridge as FFFFh).</summary>
    internal ushort ReadB16(uint p)
    {
        switch (p >> 20)
        {
            case >= 0x10 and < 0x58: return 0xFFFF; // the FRT input-capture links and the cartridge (none plugged in)
            case 0x58: return Cd.Read16(p);
            case 0x5A: return Scsp.ReadRam16(p);
            case 0x5B: return Scsp.ReadReg16(p);
            case 0x5C: return p < 0x05C80000 ? Vdp1.ReadVram16(p) : Vdp1.ReadFb16(p);
            case 0x5D: return Vdp1.ReadReg16(p);
            case 0x5E: return Vdp2.ReadVram16(p);
            case 0x5F:
                if (p < 0x05F80000) return Vdp2.ReadCram16(p);
                if (p < 0x05FC0000) return Vdp2.ReadReg16(p);
                if (p >= 0x05FE0000 && p < 0x05FF0000) { uint w = Scu.Read32((int)(p & 0xFC)); return (p & 2) == 0 ? (ushort)(w >> 16) : (ushort)w; }
                return 0;
            default: return 0;
        }
    }

    internal uint ReadB32(uint p)
    {
        if (p >= 0x05FE0000 && p < 0x05FF0000) return Scu.Read32((int)(p & 0xFC));
        if (p >> 20 == 0x58) return Cd.Read32(p);
        return (uint)(ReadB16(p) << 16 | ReadB16(p + 2));
    }

    internal void WriteB8(uint p, byte v)
    {
        switch (p >> 20)
        {
            case 0x5A: Scsp.WriteRam8(p, v); return;
            case 0x5B: Scsp.WriteReg8(p, v); return;
            case 0x5C when p >= 0x05C80000: Vdp1.WriteFb8(p, v); return;
            case 0x5C: Vdp1.WriteVram8(p, v); return;
            case 0x5E: Vdp2.WriteVram8(p, v); return;
            default:
                {
                    // the 16-bit devices take a byte as a word write of that byte in both halves (VDP registers, CRAM; unverified)
                    ushort old = ReadB16(p & ~1u);
                    WriteB16(p & ~1u, (p & 1) == 0 ? (ushort)(old & 0xFF | v << 8) : (ushort)(old & 0xFF00 | v));
                    return;
                }
        }
    }

    internal void WriteB16(uint p, ushort v)
    {
        switch (p >> 20)
        {
            case 0x10: case 0x11: case 0x12: case 0x13: case 0x14: case 0x15: case 0x16: case 0x17: Slave.FrtInputCapture(); return; // SINIT
            case 0x18: case 0x19: case 0x1A: case 0x1B: case 0x1C: case 0x1D: case 0x1E: case 0x1F: Master.FrtInputCapture(); return; // MINIT
            case 0x58: Cd.Write16(p, v); return;
            case 0x5A: Scsp.WriteRam16(p, v); return;
            case 0x5B: Scsp.WriteReg16(p, v); return;
            case 0x5C: if (p < 0x05C80000) Vdp1.WriteVram16(p, v); else Vdp1.WriteFb16(p, v); return;
            case 0x5D: Vdp1.WriteReg16(p, v); return;
            case 0x5E: Vdp2.WriteVram16(p, v); return;
            case 0x5F:
                if (p < 0x05F80000) Vdp2.WriteCram16(p, v);
                else if (p < 0x05FC0000) Vdp2.WriteReg16(p, v);
                else if (p >= 0x05FE0000 && p < 0x05FF0000)
                {
                    uint w = Scu.Peek32((int)(p & 0xFC));
                    Scu.Write32((int)(p & 0xFC), (p & 2) == 0 ? (w & 0xFFFF) | (uint)v << 16 : (w & 0xFFFF0000) | v);
                }
                return;
        }
    }

    internal void WriteB32(uint p, uint v)
    {
        if (p >= 0x05FE0000 && p < 0x05FF0000) { Scu.Write32((int)(p & 0xFC), v); return; }
        if (p >> 20 is >= 0x10 and < 0x20) { WriteB16(p, (ushort)v); return; }
        if (p >> 20 == 0x58) { Cd.Write32(p, v); return; }
        WriteB16(p, (ushort)(v >> 16));
        WriteB16(p + 2, (ushort)v);
    }

    // ------------------------------------------------------------------ the SCU's view (its DMA and the DSP's D0 bus)

    /// <summary>A long word the SCU reads: the work RAMs, the A-bus and the B-bus (the BIOS and the SMPC are on the SH-2's own
    /// bus, out of the SCU's reach: they read 0; unverified for the low work RAM, which the SCU is taken to reach).</summary>
    internal uint ScuRead32(uint a)
    {
        uint p = a & 0x07FFFFFC;
        return (p >> 20) switch
        {
            0x02 or 0x03 => Be32(LowWram, (int)(p & (WramSize - 1))),
            >= 0x60 => Be32(HighWram, (int)(p & (WramSize - 1))),
            >= 0x20 and < 0x60 => ReadB32(p),
            _ => 0,
        };
    }

    internal void ScuWrite32(uint a, uint v)
    {
        uint p = a & 0x07FFFFFC;
        switch (p >> 20)
        {
            case 0x02: case 0x03: Wr32(LowWram, (int)(p & (WramSize - 1)), v); return;
            case >= 0x60: Wr32(HighWram, (int)(p & (WramSize - 1)), v); return;
            case >= 0x20 and < 0x60: WriteB32(p, v); return;
        }
    }

    internal void ScuWrite16(uint a, ushort v)
    {
        uint p = a & 0x07FFFFFE;
        switch (p >> 20)
        {
            case 0x02: case 0x03: { int o = (int)(p & (WramSize - 1)); LowWram[o] = (byte)(v >> 8); LowWram[o + 1] = (byte)v; return; }
            case >= 0x60: { int o = (int)(p & (WramSize - 1)); HighWram[o] = (byte)(v >> 8); HighWram[o + 1] = (byte)v; return; }
            case >= 0x20 and < 0x60: WriteB16(p, v); return;
        }
    }

    // ------------------------------------------------------------------ debugger and state

    /// <summary>A byte of the SH-2 address space without side effects (the registers read as their stored values where a read
    /// would change something).</summary>
    public byte Peek8(uint a)
    {
        uint p = a & 0x07FFFFFF;
        switch (p >> 20)
        {
            case 0x00: return Bios[p & (BiosSize - 1)];
            case 0x01: return p < 0x00180000 ? Smpc.Peek(p) : (p & 1) != 0 ? Backup[(p >> 1) & (BackupSize - 1)] : (byte)0xFF;
            case 0x02: case 0x03: return LowWram[p & (WramSize - 1)];
            case >= 0x60: return HighWram[p & (WramSize - 1)];
            case 0x5A: return Scsp.Ram[p & (Scsp.RamSize - 1)];
            case 0x5C when p < 0x05C80000: return Vdp1.Vram[p & (Vdp1.VramSize - 1)];
            case 0x5E: return Vdp2.Vram[p & (Vdp2.VramSize - 1)];
            case 0x5F when p < 0x05F80000: { ushort w = Vdp2.Cram[(p >> 1) & (Vdp2.CramWords - 1)]; return (p & 1) == 0 ? (byte)(w >> 8) : (byte)w; }
            default: return 0;
        }
    }

    public void Poke8(uint a, byte v)
    {
        uint p = a & 0x07FFFFFF;
        switch (p >> 20)
        {
            case 0x01 when p >= 0x00180000: if ((p & 1) != 0) Backup[(p >> 1) & (BackupSize - 1)] = v; return;
            case 0x02: case 0x03: LowWram[p & (WramSize - 1)] = v; return;
            case >= 0x60: HighWram[p & (WramSize - 1)] = v; return;
            case 0x5A: Scsp.Ram[p & (Scsp.RamSize - 1)] = v; return;
            case 0x5C when p < 0x05C80000: Vdp1.Vram[p & (Vdp1.VramSize - 1)] = v; return;
            case 0x5E: Vdp2.Vram[p & (Vdp2.VramSize - 1)] = v; return;
        }
    }

    public bool IsConsistent() => Bios.Length == BiosSize && LowWram.Length == WramSize && HighWram.Length == WramSize
        && Backup.Length == BackupSize && Master.IsConsistent() && Slave.IsConsistent() && Smpc.IsConsistent() && Scu.IsConsistent()
        && Vdp1.IsConsistent() && Vdp2.IsConsistent() && Cd.IsConsistent() && Scsp.IsConsistent() && Line >= 0 && Line < 1000;

    /// <summary>What is not saved: the buses, the fetch maps and the timers' next events.</summary>
    public void AfterStateLoad()
    {
        Wire();
        Master.AfterStateLoad();
        Slave.AfterStateLoad();
        Scu.UpdateIrl();
        Vdp2.AfterStateLoad();
        Scsp.AfterStateLoad();
    }
}
