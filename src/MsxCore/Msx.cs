using NesCore;
using SmsCore;
using Z80Core;

namespace MsxCore;

/// <summary>
/// An MSX1 or MSX2 computer: the Z80 at 3.579545 MHz (one wait state on every M1 cycle), the four primary slots selected by the
/// PPI's port A (I/O A8h) and their subslots (the register at FFFFh of an expanded slot), the PPI's keyboard matrix and cassette
/// lines, the AY-3-8910 with the joystick ports, the TMS9918A (MSX1) or V9938 (MSX2), the MSX2 memory mapper (I/O FCh-FFh) and
/// clock chip, cartridges, the disk interface and the optional FM unit (the YM2413 at 7Ch-7Dh). Layout and ports as the MSX
/// Technical Handbook and the MSX2 Technical Handbook describe the standard machine (docs/cleanroom/MSX.md).
/// </summary>
/// <remarks>
/// Slots of BeamRacer's machine. MSX1: 0 = BIOS and BASIC ROM, 1 = cartridge, 2 = second cartridge, disk interface or FM unit,
/// 3 = 64 KB RAM. MSX2: 0 = BIOS and BASIC ROM, 1 = cartridge, 2 = second cartridge, 3 expanded: 3-0 SUB-ROM, 3-1 disk
/// interface, 3-2 256 KB memory mapper, 3-3 FM unit. Time runs in lines of 228 CPU cycles (1368 VDP clocks).
/// </remarks>
public sealed partial class Msx : IZ80Bus
{
    public const double ClockHz = 3579545.0;
    public const int CyclesPerLine = 228;

    [NonState] public readonly MsxModel Model;
    /// <summary>The region (the keyboard layout bit the PSG reads): state, so a netplay joiner takes the host's.</summary>
    public MsxRegion Region;
    public readonly Z80 Cpu;
    public readonly IMsxVdp Vdp;
    public readonly Ay8910 Psg = new();
    public readonly Ym2413 Fm = new();
    public readonly Rp5c01 Rtc = new();
    /// <summary>The FM unit is plugged in (state: <see cref="UpdateFmSlot"/> after a load).</summary>
    public bool FmUnit;

    /// <summary>The devices of each slot: index primary * 4 + secondary (non-expanded slots use secondary 0).</summary>
    public readonly MsxSlotDevice[] Slots = new MsxSlotDevice[16];
    [NonState] public readonly bool[] Expanded = new bool[4];
    /// <summary>The PPI's port A: the primary slot of each page (2 bits per page).</summary>
    public byte PrimarySlots;
    /// <summary>The secondary slot register of each expanded slot.</summary>
    public readonly byte[] SubSlots = new byte[4];
    /// <summary>The PPI's port C: keyboard row (bits 0-3), cassette motor off (4), cassette out (5), CAPS lamp off (6), key click (7).</summary>
    public byte PortC;

    [NonState] readonly MsxSlotDevice[] _page = new MsxSlotDevice[4];
    [NonState] readonly MsxFirmwareRom?[] _pageFw = new MsxFirmwareRom?[4];
    /// <summary>A test probe called before each instruction (NesTest msxshot --trace); null in normal use.</summary>
    [NonState] public Action<Msx>? StepProbe;
    /// <summary>A test probe told of every memory read (value -1), memory write, I/O write (port + 10000h) and I/O read (port +
    /// 20000h, value -1) (NesTest msxshot --trace); null in normal use.</summary>
    [NonState] public Action<int, int>? BusProbe;

    public readonly MsxRam? Ram;
    public readonly MsxMapperRam? Mapper;
    public MsxCartridge? Cart, Cart2;
    public readonly MsxDiskInterface Disk;
    /// <summary>BeamRacer's BIOS (its ROMs and routines; their state is the machine's).</summary>
    public readonly MsxBios Bios;
    [NonState] readonly MsxFirmwareRom _mainRom;
    [NonState] readonly MsxFirmwareRom? _subRom;
    [NonState] readonly MsxRom _fmRom;

    /// <summary>The keyboard matrix as the input frame holds it (bit set = pressed).</summary>
    public readonly byte[] Keys = new byte[MsxKeyboard.Rows];
    /// <summary>The joystick ports: bit 0 up, 1 down, 2 left, 3 right, 4 trigger A, 5 trigger B (1 = pressed).</summary>
    public readonly byte[] Joy = new byte[2];

    long _lineStart;
    public int Line;
    public long Frames;

    public Msx(MsxModel model, MsxRegion region, bool pal, bool fmUnit = false)
    {
        Model = model;
        Region = region;
        FmUnit = fmUnit;
        Cpu = new Z80(this) { M1Wait = 1 };
        Vdp = model == MsxModel.Msx2 ? new V9938() : new TmsVdp();
        Vdp.Pal = pal;
        Psg.ReadPortA = ReadJoystickPort;
        _media.Changed += OnMediaChanged;
        Bios = new MsxBios(this);
        _mainRom = new MsxFirmwareRom(Bios.MainRom, 0, Bios.MainTraps);
        _fmRom = new MsxRom(MsxBios.FmRomImage(), 0x4000);
        Disk = new MsxDiskInterface(this);
        for (int i = 0; i < 16; i++) Slots[i] = EmptySlot.Instance;
        Slots[0] = _mainRom;
        if (model == MsxModel.Msx2)
        {
            Expanded[3] = true;
            _subRom = new MsxFirmwareRom(Bios.SubRom, 0, Bios.SubTraps);
            Mapper = new MsxMapperRam(256);
            Slots[3 * 4 + 0] = _subRom;
            Slots[3 * 4 + 1] = Disk;
            Slots[3 * 4 + 2] = Mapper;
        }
        else
        {
            Ram = new MsxRam(64);
            Slots[3 * 4] = Ram;
            Slots[2 * 4] = Disk; // replaced by the FM unit when no disk is inserted (Load)
        }
        UpdateFmSlot();
    }

    /// <summary>Puts the FM unit's ROM in its slot when it is plugged in (MSX2: 3-3; MSX1: slot 2 unless the disk interface is there).</summary>
    public void UpdateFmSlot()
    {
        if (Model == MsxModel.Msx2) Slots[3 * 4 + 3] = FmUnit ? _fmRom : EmptySlot.Instance;
        else Slots[2 * 4] = Disk.Present ? Disk : FmUnit ? _fmRom : EmptySlot.Instance;
        UpdatePages();
    }

    /// <summary>The slot (primary * 4 + secondary) of the SUB-ROM, the RAM and the disk interface, as the BIOS reports them.</summary>
    public int SubRomSlot => 3 * 4 + 0;
    public int DiskSlot => Model == MsxModel.Msx2 ? 3 * 4 + 1 : 2 * 4;
    public int RamSlot => Model == MsxModel.Msx2 ? 3 * 4 + 2 : 3 * 4;

    // ------------------------------------------------------------------ slots

    /// <summary>The slot (primary * 4 + secondary) page <paramref name="page"/> shows now.</summary>
    public int SlotOfPage(int page)
    {
        int p = (PrimarySlots >> (page * 2)) & 3;
        int s = Expanded[p] ? (SubSlots[p] >> (page * 2)) & 3 : 0;
        return p * 4 + s;
    }

    void UpdatePages()
    {
        for (int page = 0; page < 4; page++)
        {
            var d = Slots[SlotOfPage(page)];
            _page[page] = d;
            _pageFw[page] = d as MsxFirmwareRom is { HasTraps: true } fw ? fw : null;
        }
    }

    /// <summary>Selects a slot for a page (the BIOS's ENASLT, done the way the hardware does: port A8h and the subslot register).</summary>
    public void SelectSlot(int page, int slot)
    {
        int p = (slot >> 2) & 3, s = slot & 3;
        PrimarySlots = (byte)((PrimarySlots & ~(3 << (page * 2))) | p << (page * 2));
        if (Expanded[p]) SubSlots[p] = (byte)((SubSlots[p] & ~(3 << (page * 2))) | s << (page * 2));
        UpdatePages();
    }

    /// <summary>A read through another slot without switching (the BIOS's RDSLT and its slot scans).</summary>
    public byte ReadSlot(int slot, ushort address) => Slots[slot & 15].Read(address);
    public void WriteSlot(int slot, ushort address, byte value) => Slots[slot & 15].Write(address, value);

    // ------------------------------------------------------------------ the bus

    public byte Read(ushort a)
    {
        BusProbe?.Invoke(a, -1);
        if (a == 0xFFFF)
        {
            int p = PrimarySlots >> 6;
            if (Expanded[p]) return (byte)~SubSlots[p];
        }
        return _page[a >> 14].Read(a);
    }

    public void Write(ushort a, byte v)
    {
        BusProbe?.Invoke(a, v);
        if (a == 0xFFFF)
        {
            int p = PrimarySlots >> 6;
            if (Expanded[p]) { SubSlots[p] = v; UpdatePages(); return; }
        }
        _page[a >> 14].Write(a, v);
    }

    /// <summary>A read without side effects (debuggers, RAM search).</summary>
    public byte Peek(ushort a)
    {
        if (a == 0xFFFF)
        {
            int p = PrimarySlots >> 6;
            if (Expanded[p]) return (byte)~SubSlots[p];
        }
        return _page[a >> 14].Peek(a);
    }

    public byte In(ushort port)
    {
        BusProbe?.Invoke(0x20000 | (port & 0xFF), -1);
        long now = Cpu.Cycles;
        switch (port & 0xFF)
        {
            case 0x98: return Vdp.ReadData(now);
            case 0x99: return Vdp.ReadStatus(now);
            case 0xA2: _inputRead = true; return Psg.ReadData();
            case 0xA8: return PrimarySlots;
            case 0xA9:
                {
                    _inputRead = true;
                    int row = PortC & 0x0F;
                    return row < MsxKeyboard.Rows ? (byte)~Keys[row] : (byte)0xFF;
                }
            case 0xAA: return PortC;
            case 0xB5: return Model == MsxModel.Msx2 ? Rtc.Read() : (byte)0xFF;
            case 0xFC: case 0xFD: case 0xFE: case 0xFF:
                return Mapper?.ReadPort(port & 3) ?? 0xFF;
            default: return 0xFF;
        }
    }

    public void Out(ushort port, byte v)
    {
        BusProbe?.Invoke(0x10000 | (port & 0xFF), v);
        long now = Cpu.Cycles;
        switch (port & 0xFF)
        {
            case 0x98: Vdp.WriteData(v, now); break;
            case 0x99: Vdp.WriteControl(v, now); break;
            case 0x9A: Vdp.WritePalette(v, now); break;
            case 0x9B: Vdp.WriteIndirect(v, now); break;
            case 0xA0: Psg.WriteAddress(v); break;
            case 0xA1: RunAudio(now); Psg.WriteData(v); break;
            case 0xA8: PrimarySlots = v; UpdatePages(); break;
            case 0xAA: RunAudio(now); PortC = v; break;
            case 0xAB:
                // the PPI's control port: with bit 7 clear, sets or clears one bit of port C
                if ((v & 0x80) == 0)
                {
                    RunAudio(now);
                    int bit = (v >> 1) & 7;
                    PortC = (v & 1) != 0 ? (byte)(PortC | 1 << bit) : (byte)(PortC & ~(1 << bit));
                }
                break;
            case 0xB4: if (Model == MsxModel.Msx2) Rtc.WriteAddress(v); break;
            case 0xB5: if (Model == MsxModel.Msx2) Rtc.Write(v); break;
            case 0x7C: if (FmUnit) Fm.WriteAddress(v); break;
            case 0x7D: if (FmUnit) { RunAudio(now); Fm.WriteData(v); } break;
            case 0xFC: case 0xFD: case 0xFE: case 0xFF:
                Mapper?.WritePort(port & 3, v);
                break;
        }
    }

    public byte InterruptData() => 0xFF;

    /// <summary>What the PSG's port A reads: the joystick port that R15 bit 6 selects (0 = pressed, bits 0-3 directions, 4-5 the
    /// triggers), bit 6 the keyboard layout (1 = JIS on Japanese machines) and bit 7 the cassette input.</summary>
    byte ReadJoystickPort()
    {
        _inputRead = true;
        int port = (Psg.Regs[15] >> 6) & 1;
        byte j = Joy[port];
        int v = ~j & 0x3F;
        if (MouseConnected(port)) v = (v & 0x30) | MouseNibble(port);
        if (Region == MsxRegion.Japan) v |= 0x40;
        // bit 7: the cassette input (no signal: the tape is read by the BIOS routines)
        return (byte)v;
    }

    // ------------------------------------------------------------------ running

    /// <summary>One instruction, BeamRacer's firmware routines included: when the CPU is about to execute a routine's entry in a
    /// firmware ROM the slot shows, the routine runs first (it then lets the CPU go on at the RET it leaves, or elsewhere).</summary>
    void StepCpu()
    {
        Cpu.IrqLine = Vdp.Irq(Cpu.Cycles);
        if (!(Cpu.IrqLine && Cpu.Iff1 && !Cpu.EiDelay) && !Cpu.Halted)
        {
            for (int guard = 0; guard < 8; guard++)
            {
                ushort pc = Cpu.PC;
                if (Disk.Present && (pc == MsxDos.Entry || pc < 0x40) && Disk.TrapsOn && Disk.Dos.Trap(pc))
                {
                    if (Cpu.PC == pc) break;
                    continue;
                }
                var fw = _pageFw[pc >> 14];
                if (fw == null || !fw.RunTrap(pc)) break;
                if (Cpu.PC == pc)
                {
                    // the routine is done and the RET in its stub comes next: an interrupt it enabled waits for that RET, as
                    // after the original's EI / RET (taken at the stub, it would come back to the stub and run the routine twice)
                    Cpu.EiDelay = true;
                    break;
                }
            }
        }
        StepProbe?.Invoke(this);
        Cpu.Step();
    }

    void RunUntilFrame()
    {
        int total = Vdp.TotalLines;
        for (int line = 0; line < total; line++)
        {
            Line = line;
            if (line == Vdp.ActiveLines) RunExtraTime(); // overclock, before the frame flag (Msx.Enhance.cs)
            Vdp.StartLine(line, _lineStart);
            long end = _lineStart + CyclesPerLine;
            while (Cpu.Cycles < end) StepCpu();
            RunAudio(Cpu.Cycles);
            _lineStart = end;
        }
        Vdp.EndFrame();
        Disk.FrameTick();
    }

    void PowerOnChips()
    {
        foreach (var d in Slots.Distinct()) d.PowerOn();
        Vdp.PowerOn();
        Psg.Reset();
        Fm.Reset();
        if (Model == MsxModel.Msx2) Rtc.PowerOn();
        PrimarySlots = 0;
        Array.Clear(SubSlots);
        PortC = 0x50;
        _lineStart = Cpu.Cycles;
        UpdatePages();
        Bios.PowerOn();
    }

    void ResetChips()
    {
        foreach (var d in Slots.Distinct()) d.Reset();
        Vdp.Reset();
        Psg.Reset();
        Fm.Reset();
        PrimarySlots = 0;
        Array.Clear(SubSlots);
        PortC = 0x50;
        UpdatePages();
        Bios.PowerOn();
    }
}
