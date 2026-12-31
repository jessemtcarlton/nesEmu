using M68kCore;
using NesCore;
using SmsCore;
using Z80Core;

namespace MdCore;

/// <summary>
/// The Mega Drive / Genesis: a 68000 at master clock / 7, a Z80 at master clock / 15 with its 8 KB RAM, the VDP, the YM2612
/// and the SN76489, two controller ports. Time is counted in master clocks (53.693175 MHz NTSC, 53.203424 MHz PAL): a line is
/// 3420 of them, 262 lines a frame on NTSC (59.92 Hz) and 313 on PAL (49.70 Hz). The 68000 drives time; the Z80 is run up to
/// the 68000's time at each line's end and whenever the 68000 touches something they share (the Z80's bus, its RAM, the
/// YM2612). Two events in a line: its start (the H counter at A5h / 85h: the H interrupt counter, the vertical blank flag) and
/// the start of its picture (the line is drawn; on the first blank line the vertical interrupt and the Z80's interrupt).
/// The bus is a set of address ranges (<see cref="Read16"/>) so that an add-on (the 32X) can take ranges over.
/// Sources: docs/cleanroom/MDCORE.md.
/// </summary>
public sealed partial class Md : IM68kBus, IZ80Bus
{
    public const double NtscMaster = 53693175.0, PalMaster = 53203424.0;
    public const double NtscFrameRate = NtscMaster / (MdVdp.LineClocks * 262);
    public const double PalFrameRate = PalMaster / (MdVdp.LineClocks * 313);

    [NonState] public MdCartridge? Cart;
    [NonState] byte[] _rom = [];
    public readonly M68k Cpu;
    public readonly Z80 Z80;
    public readonly MdVdp Vdp;
    public readonly Ym2612 Ym;
    public readonly SmsPsg Psg;

    /// <summary>68000 work RAM, 64 KB at FF0000h (mirrored from E00000h).</summary>
    readonly byte[] _ram = new byte[0x10000];
    /// <summary>The Z80's 8 KB RAM.</summary>
    readonly byte[] _zram = new byte[0x2000];

    /// <summary>The console's region: Japanese (domestic) or overseas, and PAL; chosen at load from the setting and the header.</summary>
    public bool Japanese { get; private set; }
    public bool Pal { get; private set; }

    /// <summary>Region for the next game: null = by the header (and the file name), else one of the four consoles.</summary>
    [NonState] public MdRegion? RegionOverride;

    // timing
    long _lineStart;
    bool _frameDone;
    /// <summary>Frames completed since power on.</summary>
    public long FrameCount;
    /// <summary>68000 clocks the Z80 took from it with accesses to the 68000's bus, paid at its next instruction.</summary>
    int _cpuPenalty;

    // Z80 control
    bool _z80BusReq, _z80Reset = true;
    int _z80Bank;
    bool _z80Int;

    public Md()
    {
        Cpu = new M68k(this) { TasWriteBack = false };
        Z80 = new Z80(this);
        Vdp = new MdVdp();
        Vdp.Attach(this);
        Ym = new Ym2612();
        Psg = new SmsPsg();
    }

    /// <summary>Master clock now: the 68000's clock count x 7.</summary>
    long Now => Cpu.Cycles * 7;

    /// <summary>Loads a cartridge (an .md / .bin / .gen / .smd image) and powers on. <paramref name="fileName"/> helps pick the
    /// region when the header allows several. Throws <see cref="InvalidDataException"/> for an unusable file.</summary>
    public void Load(byte[] rom, string? fileName = null)
    {
        var cart = MdCartridge.Parse(rom);
        DetachMcd();
        Cart = cart;
        SetupMars(Mars.IsMarsRom(cart.Rom, fileName), fileName);
        _rom = cart.Rom;
        _romCrc = Crc32(cart.Rom);
        var region = RegionOverride ?? MdRegions.Pick(cart.RegionBits, fileName);
        Japanese = region == MdRegion.Japan;
        Pal = region == MdRegion.Europe;
        Vdp.Pal = Pal;
        SetupSave();
        Array.Clear(FrameBuffer);
        (FrameWidth, FrameHeight) = (320, 224);
        ApplyEnhancements(); // Md.Enhance.cs
        PowerOn();
    }

    static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320 & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }

    uint _romCrc;

    /// <summary>Power on: RAMs cleared, every chip reset, then <see cref="Reset"/>.</summary>
    public void PowerOn()
    {
        Array.Clear(_ram);
        Array.Clear(_zram);
        Vdp.PowerOn();
        // the 68000's registers come up as they come up; zero here, so a power cycle always starts from the same state
        Array.Clear(Cpu.D); Array.Clear(Cpu.A); Cpu.USP = Cpu.SSP = 0; Cpu.SR = 0x2700; Cpu.IR = Cpu.IRC = 0;
        Cpu.Cycles = 0;
        Z80.PowerOn();
        Z80.Cycles = 0;
        FrameCount = 0;
        ResetAudio();
        Mars?.PowerOn(0);
        Mcd?.PowerOn();
        Reset();
    }

    /// <summary>The reset button: the 68000 restarts from its vectors, the Z80 is held in reset with the bus given to it, the
    /// VDP's and the I/O chip's registers clear, the sound chips reset. RAM keeps its content.</summary>
    public void Reset()
    {
        long now = Now;
        _lineStart = now;
        Vdp.LineStart = now;
        Vdp.Reset();
        Vdp.StartLine(0, now);
        Ym.Reset();
        Psg.Reset();
        _z80BusReq = false; _z80Reset = true; _z80Bank = 0; _z80Int = false; _ymLatch = 0;
        Z80.Reset();
        Z80.Cycles = now / 15;
        ResetIo();
        ResetMapper();
        _cpuPenalty = 0;
        _audioAt = now;
        Cpu.Reset();
        Mars?.Reset(now);
        Mcd?.Reset();
        UpdateIrq();
    }

    /// <summary>Runs one frame: until the last picture line has been drawn and the vertical blank has started.</summary>
    public void RunFrame()
    {
        if (Cart == null) return;
        _frameDone = false;
        _polled = false;
        while (!_frameDone)
        {
            RunCpu(_lineStart + MdVdp.ActiveStart);
            PictureStart();
            RunCpu(_lineStart + MdVdp.LineClocks);
            EndLine();
            if (Vdp.Line == Vdp.PictureLines) RunExtraTime(); // overclock, before the vertical interrupt (Md.Enhance.cs)
        }
        RunAudio(Now);
        FrameCount++;
    }

    /// <summary>Diagnostics: called before every 68000 instruction when set.</summary>
    [NonState] public Action? StepHook;

    /// <summary>Runs the 68000 up to master clock <paramref name="until"/>; with a 32X, in slices after each of which the
    /// SH-2s catch up.</summary>
    void RunCpu(long until)
    {
        var mars = Mars;
        if (Mcd is { } mcd) { RunWithMcd(mcd, until); return; }
        if (mars == null) { Run68k(until); return; }
        while (Cpu.Cycles * 7 < until)
        {
            Run68k(Math.Min(until, Cpu.Cycles * 7 + MarsSlice));
            mars.CatchUp(Now);
        }
    }

    /// <summary>Runs the 68000 up to master clock <paramref name="until"/> (stalled while a DMA from its bus runs).</summary>
    void Run68k(long until)
    {
        var cpu = Cpu;
        while (cpu.Cycles * 7 < until)
        {
            if (Vdp.CpuBlocked)
            {
                Vdp.RunDma(until);
                long t = Vdp.CpuBlocked ? until : Vdp.DmaRunsTo;
                long c = (t + 6) / 7;
                if (c > cpu.Cycles) cpu.Cycles = c;
                continue;
            }
            if (_cpuPenalty > 0) { cpu.Cycles += _cpuPenalty; _cpuPenalty = 0; continue; }
            if (cpu.Halted || (cpu.Stopped && cpu.IrqLevel <= ((cpu.SR >> 8) & 7) && cpu.IrqLevel != 7))
            {
                cpu.Cycles = (until + 6) / 7;
                break;
            }
            StepHook?.Invoke();
            cpu.Step();
        }
    }

    /// <summary>The line's picture starts: draw it, or on the first blank line raise the vertical interrupt (and the Z80's,
    /// held for about one line).</summary>
    void PictureStart()
    {
        int line = Vdp.Line;
        if (_z80Int) { RunZ80(Now); _z80Int = false; Z80.IrqLine = false; }
        if (line < Vdp.PictureLines)
        {
            Vdp.RenderLine(line);
            GunLine(line); // Md.Ports.cs: a light gun that sees this line
            if (Mars != null && Vdp.H40)
            {
                int row = Vdp.RowOf(line);
                if (row < 480)
                {
                    Mars.ComposeLine(line, Vdp.Screen.AsSpan(row * 320, 320), _marsBackdrop, Now);
                    Vdp.HdAfterMars(line, Vdp.Screen.AsSpan(row * 320, 320)); // MdVdp.Hd.cs: no tiles where the 32X draws
                }
            }
            if (Vdp.LayerPending) ReportLayers();
        }
        else if (line == Vdp.PictureLines)
        {
            Mars?.VBlankStart(Now);
            Vdp.RaiseVint();
            UpdateIrq();
            RunZ80(Now);
            _z80Int = true;
            Z80.IrqLine = true;
            FinishPicture();
        }
    }

    /// <summary>The line ends: the Z80, the DMA and the sound catch up, the next line starts.</summary>
    void EndLine()
    {
        long end = _lineStart + MdVdp.LineClocks;
        Mars?.HBlank(end, Vdp.InVblank);
        RunZ80(end);
        Vdp.RunDma(end);
        int line = Vdp.Line + 1;
        if (line >= Vdp.TotalLines) line = 0;
        _lineStart = end;
        Vdp.StartLine(line, end);
        if ((line & 15) == 0) RunAudio(end);
        UpdateIrq();
    }

    void UpdateIrq() => Cpu.IrqLevel = Vdp.IrqLevel;

    /// <summary>A control-port write that enables a pending interrupt raises the IPL lines in the write's own bus cycle, after the
    /// 68000 has sampled them for that instruction: it is taken after the next one. Sesame Street: Counting Cafe enables the
    /// vertical interrupt with one pending and needs the instruction after the write to run first (docs/cleanroom/MDCORE.md).</summary>
    void UpdateIrqAfterWrite()
    {
        int before = Cpu.IrqLevel;
        UpdateIrq();
        if (Cpu.IrqLevel > before) Cpu.IrqRoseLate();
    }

    /// <summary>Called by the VDP after a CRAM write (nothing to do yet: the renderer reads CRAM per line).</summary>
    internal void CramWritten() { }

    // ---------------------------------------------------------------- picture

    /// <summary>The picture of the last completed frame (rows of <see cref="FrameWidth"/>).</summary>
    [NonState] public readonly uint[] FrameBuffer = new uint[320 * 480];
    [NonState] public int FrameWidth = 320, FrameHeight = 224;

    void FinishPicture()
    {
        _frameDone = true;
        Vdp.HdTiles?.EndFrame(); // MdVdp.Hd.cs
        int w = Vdp.H40 ? 320 : 256, h = Vdp.OutputLines;
        for (int y = 0; y < h; y++) Array.Copy(Vdp.Screen, y * 320, FrameBuffer, y * w, w);
        FrameWidth = w; FrameHeight = h;
    }

    // ---------------------------------------------------------------- Z80

    /// <summary>Runs the Z80 up to master clock <paramref name="until"/> (or moves its clock there while it is held).</summary>
    void RunZ80(long until)
    {
        long target = until / 15;
        var z = Z80;
        if (_z80BusReq || _z80Reset)
        {
            if (z.Cycles < target) z.Cycles = target;
            return;
        }
        while (z.Cycles < target) z.Step();
    }

    /// <summary>Z80 memory: 8 KB RAM (0000h, mirrored to 3FFFh), the YM2612 (4000h-5FFFh), the bank register (6000h), the
    /// VDP / PSG (7F00h-7F1Fh), the 32 KB window into the 68000's space (8000h-FFFFh, the bank register's 9 bits as
    /// address bits 23-15).</summary>
    public byte Read(ushort a)
    {
        if (a < 0x4000) return _zram[a & 0x1FFF];
        if (a < 0x6000) { RunAudio(Z80.Cycles * 15); return Ym.ReadStatus(); }
        if (a < 0x7F00) return 0xFF;
        if (a < 0x8000)
        {
            if (a >= 0x7F20) return 0xFF;
            ushort w = ReadVdp((uint)(a & 0x1E), Z80.Cycles * 15);
            return (a & 1) == 0 ? (byte)(w >> 8) : (byte)w;
        }
        return ReadBanked(a);
    }

    byte ReadBanked(ushort a)
    {
        uint addr = (uint)(_z80Bank << 15 | (a & 0x7FFF));
        // each access waits for the 68000's bus, which loses it for a few cycles
        Z80.Cycles += 3;
        _cpuPenalty += 3;
        if (addr >= 0xA00000 && addr < 0xA10000) return 0xFF;
        return Read8(addr);
    }

    public void Write(ushort a, byte v)
    {
        if (a < 0x4000) { _zram[a & 0x1FFF] = v; return; }
        if (a < 0x6000) { YmWrite(a & 3, v, Z80.Cycles * 15); return; }
        if (a < 0x6100) { _z80Bank = ((_z80Bank >> 1) | ((v & 1) << 8)) & 0x1FF; return; }
        if (a < 0x7F00) return;
        if (a < 0x8000)
        {
            if (a < 0x7F20) WriteVdp8((uint)(a & 0x1F), v, Z80.Cycles * 15);
            return;
        }
        uint addr = (uint)(_z80Bank << 15 | (a & 0x7FFF));
        Z80.Cycles += 3;
        _cpuPenalty += 3;
        if (addr >= 0xA00000 && addr < 0xA10000) return;
        Write8(addr, v);
    }

    public byte In(ushort port) => 0xFF;
    public void Out(ushort port, byte value) { }
    public byte InterruptData() => 0xFF;

    /// <summary>Writes to the YM2612's DAC register (0x2A) since power-on: the tests' check that sampled speech plays.</summary>
    [NonState] public long DacWrites;
    int _ymLatch;

    void YmWrite(int reg, byte v, long at)
    {
        RunAudio(at);
        if ((reg & 1) == 0) { Ym.WriteAddress(reg >> 1, v); _ymLatch = (reg >> 1) << 8 | v; }
        else
        {
            if (_ymLatch == 0x2A && (reg >> 1) == 0) DacWrites++;
            Ym.WriteData(reg >> 1, v);
        }
    }

    // ---------------------------------------------------------------- 68000 bus

    /// <summary>Debug hook: each 68000 access of work RAM (its offset, true for a write; NesTest mdprobe --pc). Instruction
    /// fetches from work RAM go through the bus while it is set (the 68000's code pages, Md.Code.cs).</summary>
    public Action<uint, bool>? RamTrace
    {
        get => _ramTrace;
        set { _ramTrace = value; Cpu.InvalidateCode(0xE00000, 0xFFFFFF); }
    }
    [NonState] Action<uint, bool>? _ramTrace;

    public ushort Read16(uint a)
    {
        a &= 0xFFFFFF;
        if (a < 0x400000) return Mcd != null ? Mcd.MainRead16(a) : a < 0x100 && MarsVectors ? MarsVector16(a) : ReadCart16(a);
        if (a >= 0xE00000) { RamTrace?.Invoke(a & 0xFFFF, false); return (ushort)(_ram[a & 0xFFFE] << 8 | _ram[(a & 0xFFFF) | 1]); }
        if (Mcd != null && a < 0x800000) return Mcd.MainRead16(a);
        if (a >= 0xC00000) return (a & 0xE700E0) == 0xC00000 ? ReadVdp(a & 0x1F, Now) : (ushort)0;
        if (a >= 0xA00000 && a < 0xA20000) return ReadSystem16(a);
        if (Mars != null && a >= 0x840000 && a < 0xA00000) return ReadMarsWindow16(a);
        return 0;
    }

    public byte Read8(uint a)
    {
        a &= 0xFFFFFF;
        if (a < 0x400000) return Mcd != null ? Mcd.MainRead8(a) : a < 0x100 && MarsVectors ? (byte)(MarsVector16(a) >> ((a & 1) == 0 ? 8 : 0)) : ReadCart8(a);
        if (a >= 0xE00000) { RamTrace?.Invoke(a & 0xFFFF, false); return _ram[a & 0xFFFF]; }
        if (Mcd != null && a < 0x800000) return Mcd.MainRead8(a);
        if (a >= 0xC00000)
        {
            if ((a & 0xE700E0) != 0xC00000) return 0;
            ushort w = ReadVdp(a & 0x1E, Now);
            return (a & 1) == 0 ? (byte)(w >> 8) : (byte)w;
        }
        if (a >= 0xA00000 && a < 0xA20000) return ReadSystem8(a);
        if (Mars != null && a >= 0x840000 && a < 0xA00000)
        {
            ushort w = ReadMarsWindow16(a & ~1u);
            return (a & 1) == 0 ? (byte)(w >> 8) : (byte)w;
        }
        return 0;
    }

    public void Write16(uint a, ushort v)
    {
        a &= 0xFFFFFF;
        if (a >= 0xE00000) { RamTrace?.Invoke(a & 0xFFFF, true); _ram[a & 0xFFFE] = (byte)(v >> 8); _ram[(a & 0xFFFF) | 1] = (byte)v; return; }
        if (Mcd != null && a < 0x800000) { Mcd.MainWrite(a & ~1u, v, 3); return; }
        if (a < 0x400000) { if (!WriteMarsVector(a, v, 3)) WriteCart16(a, v); return; }
        if (a >= 0xC00000)
        {
            if ((a & 0xE700E0) != 0xC00000) return;
            if ((a & 0x10) != 0) RunZ80(Now); // the PSG: the Z80's own sound writes up to now go first
            WriteVdp16(a & 0x1F, v);
            return;
        }
        if (a >= 0xA00000 && a < 0xA20000) { WriteSystem16(a, v); return; }
        if (Mars != null && a >= 0x840000 && a < 0xA00000) WriteMarsWindow(a, v, 3);
    }

    public void Write8(uint a, byte v)
    {
        a &= 0xFFFFFF;
        if (a >= 0xE00000) { RamTrace?.Invoke(a & 0xFFFF, true); _ram[a & 0xFFFF] = v; return; }
        if (Mcd != null && a < 0x800000) { Mcd.MainWrite(a & ~1u, (ushort)(v << 8 | v), (a & 1) == 0 ? 2 : 1); return; }
        if (a < 0x400000) { if (!WriteMarsVector(a, (ushort)(v << 8 | v), (a & 1) == 0 ? 2 : 1)) WriteCart8(a, v); return; }
        if (a >= 0xC00000)
        {
            if ((a & 0xE700E0) != 0xC00000) return;
            if ((a & 0x10) != 0) RunZ80(Now);
            WriteVdp8(a & 0x1F, v, Now);
            return;
        }
        if (a >= 0xA00000 && a < 0xA20000) { WriteSystem8(a, v); return; }
        if (Mars != null && a >= 0x840000 && a < 0xA00000) WriteMarsWindow(a & ~1u, (ushort)(v << 8 | v), (a & 1) == 0 ? 2 : 1);
    }

    public int InterruptAck(int level)
    {
        Vdp.Acknowledge(level);
        UpdateIrq();
        return -1;
    }

    /// <summary>The RESET instruction resets the devices on the reset line (the YM2612 and the I/O chip, not the VDP).</summary>
    public void ResetDevices()
    {
        RunAudio(Now);
        Ym.Reset();
        ResetIo();
    }

    /// <summary>A word for a DMA from the 68000's bus (ROM, RAM; nothing with side effects).</summary>
    internal ushort DmaRead(uint a)
    {
        a &= 0xFFFFFF;
        if (Mcd != null && a < 0x400000) return Mcd.DmaRead16(a);
        if (a < 0x400000) return ReadCart16(a);
        if (Mars != null && a >= 0x880000 && a < 0xA00000) return ReadMarsWindow16(a);
        if (a >= 0xE00000) return (ushort)(_ram[a & 0xFFFE] << 8 | _ram[(a & 0xFFFF) | 1]);
        return 0;
    }

    // ---------------------------------------------------------------- VDP ports (C00000h-C0001Fh)

    ushort ReadVdp(uint port, long now)
    {
        switch (port & 0x1C)
        {
            case 0x00:
                {
                    ushort v = Vdp.ReadData(now, out long resume);
                    Stall(resume);
                    return v;
                }
            case 0x04:
                {
                    ushort s = Vdp.ReadStatus(now);
                    return s;
                }
            case 0x08:
            case 0x0C:
                return Vdp.ReadHv(now);
            default:
                return 0;
        }
    }

    void WriteVdp16(uint port, ushort v)
    {
        long now = Now;
        switch (port & 0x1C)
        {
            case 0x00:
                Stall(Vdp.WriteData(v, now));
                break;
            case 0x04:
                Vdp.WriteControl(v, now);
                UpdateIrqAfterWrite();
                break;
            case 0x10:
            case 0x14:
                if ((port & 1) == 0) { RunAudio(now); Psg.Write((byte)v); }
                break;
        }
    }

    void WriteVdp8(uint port, byte v, long now)
    {
        switch (port & 0x1C)
        {
            case 0x00:
                Stall(Vdp.WriteData((ushort)(v << 8 | v), now));
                break;
            case 0x04:
                Vdp.WriteControl((ushort)(v << 8 | v), now);
                UpdateIrqAfterWrite();
                break;
            case 0x10:
            case 0x14:
                if ((port & 1) != 0) { RunAudio(now); Psg.Write(v); }
                break;
        }
    }

    /// <summary>Holds the 68000 until master clock <paramref name="resume"/> (the VDP's FIFO was full).</summary>
    void Stall(long resume)
    {
        long c = (resume + 6) / 7;
        if (c > Cpu.Cycles) Cpu.Cycles = c;
    }

    // ---------------------------------------------------------------- system area (A00000h-A1FFFFh)

    /// <summary>Debug hook: each 68000 access of the system area A00000h-A1FFFFh (address, true for a write; NesTest mdprobe).</summary>
    [NonState] public Action<uint, bool>? SystemTrace;

    ushort ReadSystem16(uint a)
    {
        SystemTrace?.Invoke(a, false);
        if (Mcd != null && (a & 0xFFFFC0) == 0xA12000) return Mcd.MainRegister(a);
        if (Mars != null && a >= 0xA130EC && a < 0xA15400 && IsMarsRegister(a)) return ReadMarsRegister(a);
        if (a < 0xA10000)
        {
            byte b = ReadZ80Space(a);
            return (ushort)(b << 8 | b);
        }
        if (a < 0xA10020) { byte b = ReadIo(a | 1); return (ushort)(b << 8 | b); }
        // only bit 8 is driven; the other lines keep what the bus last carried, the 68000's prefetched word (Time Killers waits
        // on bit 0 of a word read, which is the low byte of the next opcode)
        if ((a & 0xFFFF00) == 0xA11100) return (ushort)((Cpu.IRC & 0xFEFF) | ReadBusReq() << 8);
        return 0;
    }

    byte ReadSystem8(uint a)
    {
        SystemTrace?.Invoke(a, false);
        if (Mcd != null && (a & 0xFFFFC0) == 0xA12000)
        {
            ushort w = Mcd.MainRegister(a & ~1u);
            return (a & 1) == 0 ? (byte)(w >> 8) : (byte)w;
        }
        if (Mars != null && a >= 0xA130EC && a < 0xA15400 && IsMarsRegister(a))
        {
            ushort w = ReadMarsRegister(a & ~1u);
            return (a & 1) == 0 ? (byte)(w >> 8) : (byte)w;
        }
        if (a < 0xA10000) return ReadZ80Space(a);
        if (a < 0xA10020) return ReadIo(a);
        if ((a & 0xFFFF00) == 0xA11100) return (a & 1) == 0 ? (byte)((Cpu.IRC >> 8 & 0xFE) | ReadBusReq()) : (byte)Cpu.IRC;
        return 0;
    }

    void WriteSystem16(uint a, ushort v)
    {
        SystemTrace?.Invoke(a, true);
        if (Mcd != null && (a & 0xFFFFC0) == 0xA12000) { Mcd.WriteMainRegister(a, v, 3); return; }
        if (Mars != null && a >= 0xA15100 && a < 0xA15400) { MarsTrace?.Invoke(true, a, v); Mars.Write68k(a, v, Now); return; }
        if (a < 0xA10000) { WriteZ80Space(a, (byte)(v >> 8)); return; }
        if (a < 0xA10020) { WriteIo(a | 1, (byte)v); return; }
        WriteControl(a, (byte)(v >> 8), (byte)v);
    }

    void WriteSystem8(uint a, byte v)
    {
        SystemTrace?.Invoke(a, true);
        if (Mcd != null && (a & 0xFFFFC0) == 0xA12000) { Mcd.WriteMainRegister(a & ~1u, (ushort)(v << 8 | v), (a & 1) == 0 ? 2 : 1); return; }
        if (Mars != null && a >= 0xA15100 && a < 0xA15400) { MarsTrace?.Invoke(true, a, v); Mars.Write68k(a & ~1u, (ushort)(v << 8 | v), Now, (a & 1) == 0 ? 2 : 1); return; }
        if (a < 0xA10000) { WriteZ80Space(a, v); return; }
        if (a < 0xA10020) { WriteIo(a, v); return; }
        if ((a & 1) == 0) WriteControl(a, v, 0);
        else WriteControl(a & ~1u, 0, v, true);
    }

    /// <summary>Bus request (A11100h), Z80 reset (A11200h), the cartridge registers (A130xxh).</summary>
    void WriteControl(uint a, byte hi, byte lo, bool lowOnly = false)
    {
        if ((a & 0xFFFF00) == 0xA11100)
        {
            if (lowOnly) return;
            bool req = (hi & 1) != 0;
            if (req != _z80BusReq)
            {
                long now = Now;
                RunZ80(now);
                _z80BusReq = req;
                if (!req) Z80.Cycles = Math.Max(Z80.Cycles, now / 15);
            }
            return;
        }
        if ((a & 0xFFFF00) == 0xA11200)
        {
            if (lowOnly) return;
            bool reset = (hi & 1) == 0;
            if (reset != _z80Reset)
            {
                long now = Now;
                RunZ80(now);
                if (reset)
                {
                    // the YM2612 shares the Z80's reset line
                    RunAudio(now);
                    Ym.Reset();
                }
                else
                {
                    Z80.Reset();
                    Z80.Cycles = Math.Max(Z80.Cycles, now / 15);
                }
                _z80Reset = reset;
            }
            return;
        }
        if ((a & 0xFFFF00) == 0xA13000) WriteMapper(a | 1, lo);
    }

    /// <summary>The Mega-CD's built-in BIOS: puts <paramref name="program"/> at the start of Z80 RAM and lets the Z80 run it, as
    /// Sega's BIOS leaves the Z80 running a program of its own when it starts a game (games then request its bus and wait for
    /// the grant, which a Z80 held in reset never gives).</summary>
    internal void StartZ80(ReadOnlySpan<byte> program)
    {
        if (!_z80Reset) WriteControl(0xA11200, 0, 0);
        program.CopyTo(_zram);
        WriteControl(0xA11200, 1, 0);
    }

    /// <summary>A11100h bit 0: 0 when the 68000 has the Z80's bus (requested and the Z80 not in reset).</summary>
    byte ReadBusReq() => (byte)(_z80BusReq && !_z80Reset ? 0 : 1);

    byte ReadZ80Space(uint a)
    {
        int za = (int)(a & 0x7FFF);
        if (za < 0x4000) return _zram[za & 0x1FFF];
        if (za < 0x6000) { RunAudio(Now); return Ym.ReadStatus(); }
        return 0xFF;
    }

    void WriteZ80Space(uint a, byte v)
    {
        int za = (int)(a & 0x7FFF);
        if (za < 0x4000) { _zram[za & 0x1FFF] = v; return; }
        if (za < 0x6000) { YmWrite(za & 3, v, Now); return; }
        if (za < 0x6100) _z80Bank = ((_z80Bank >> 1) | ((v & 1) << 8)) & 0x1FF;
        else if (za >= 0x7F00 && za < 0x7F20) WriteVdp8((uint)(za & 0x1F), v, Now);
    }
}
