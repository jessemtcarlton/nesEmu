using NesCore;

namespace SnesCore;

/// <summary>
/// The SA-1 (Super Accelerator, Nintendo's RF5A123): a second 65C816 at 10.74 MHz on the cartridge, with its own memory
/// controller in front of the game's ROM and RAM, 2 KiB of I-RAM, BW-RAM (the cartridge RAM) with a 2- and 4-bit bitmap view,
/// interrupts and messages both ways, an H/V timer, DMA with character conversion, an arithmetic unit
/// (<see cref="SnesSa1Math"/>) and a variable-length bit reader (<see cref="SnesSa1BitReader"/>). Written from fullsnes ("SNES
/// Cart SA-1") and the SNES Development Manual book II section 1 (docs/cleanroom/SNESCHIPS.md).
/// <para>Time: the SA-1 keeps its own master-clock count on the console's scale. The console runs it up to its own time after
/// every CPU instruction and before every CPU access to the SA-1's ports, I-RAM or BW-RAM (<see cref="RunTo"/>), so the two
/// CPUs are at most one SA-1 instruction apart. Each SA-1 bus cycle costs 2 master clocks (10.74 MHz) for I-RAM, ports and
/// internal cycles, 4 (5.37 MHz) for BW-RAM, and 2 for ROM, or 4 while the console's CPU runs its program from ROM too
/// (manual 1-2-3: both on ROM, the SA-1 runs at 5.37 MHz). The finer wait rules of the manual (1-5-5) are not modelled.</para>
/// This file: the CPU, the scheduler and the two memory maps; SnesSa1.Io.cs the ports; SnesSa1.Dma.cs DMA and character
/// conversion.
/// </summary>
public sealed partial class SnesSa1 : SnesCoprocessor, ICpuBus
{
    /// <summary>Master clocks of one SA-1 bus cycle at 10.74 MHz and at 5.37 MHz.</summary>
    public const int CycleFast = 2, CycleSlow = 4;

    /// <summary>The SA-1's own 65C816: the same core as the console's CPU, on this chip's bus.</summary>
    public readonly Cpu65816 Cpu;
    readonly byte[] _iram = new byte[0x800];
    readonly SnesSa1Math _math = new();
    readonly SnesSa1BitReader _bits = new();

    [NonState] readonly Snes _snes;
    [NonState] readonly SnesCartridge _cart;
    /// <summary>BW-RAM is the cartridge RAM (saved as the console's cartridge RAM, so not here a second time).</summary>
    [NonState] readonly byte[] _bwram;
    [NonState] readonly int _bwramMask;

    /// <summary>The SA-1's time in master clocks, on the console's scale (both are 0 at reset).</summary>
    long _clock;
    /// <summary>The SA-1 data bus's last value: what an unmapped read returns.</summary>
    byte _mdr;
    /// <summary>The console's CPU runs from cartridge ROM in the slice being run (set at the start of each <see cref="RunTo"/>).</summary>
    [NonState] bool _snesOnRom;

    /// <summary>An SA-1 on <paramref name="cart"/> beside <paramref name="snes"/>'s CPU.</summary>
    public SnesSa1(Snes snes, SnesCartridge cart)
    {
        ArgumentNullException.ThrowIfNull(snes);
        ArgumentNullException.ThrowIfNull(cart);
        _snes = snes;
        _cart = cart;
        _bwram = cart.Sram;
        _bwramMask = _bwram.Length == 0 ? 0 : (int)NextPow2((uint)_bwram.Length) - 1;
        Cpu = new Cpu65816(this);
        Reset();
    }

    static uint NextPow2(uint v)
    {
        uint p = 1;
        while (p < v) p <<= 1;
        return p;
    }

    /// <summary>The 2 KiB I-RAM (live).</summary>
    public byte[] IRam => _iram;

    /// <summary>The SA-1's time in master clocks, on the console's scale.</summary>
    public long Clock => _clock;

    /// <summary>Power on: I-RAM cleared and the SA-1 CPU's registers set (fixed values, so runs repeat).</summary>
    public void PowerOn()
    {
        Array.Clear(_iram);
        Cpu.PowerOn();
    }

    /// <inheritdoc/>
    public override void Reset()
    {
        ResetPorts(); // SnesSa1.Io.cs
        ResetDma();   // SnesSa1.Dma.cs
        _clock = 0;
        _mdr = 0;
        // the SA-1 CPU stays stopped until the console clears CCNT's reset bit (manual 5.2)
        Cpu.IrqLine = false;
        Cpu.NmiPending = false;
        Cpu.Waiting = false;
        Cpu.Stopped = false;
    }

    /// <summary>The SA-1 CPU runs (CCNT neither holds it in reset nor makes it wait).</summary>
    bool CpuRuns => (_ccnt & 0x60) == 0;

    /// <summary>Runs the SA-1 until its time reaches <paramref name="target"/> (the console's master clock).</summary>
    public void RunTo(long target)
    {
        if (_clock >= target) return;
        _snesOnRom = SnesRunsFromRom();
        while (_clock < target)
        {
            if (_clock >= _eventAt) RunEvents();
            if (!CpuRuns || Cpu.Stopped || (Cpu.Waiting && !Cpu.NmiPending && !Cpu.IrqLine))
            {
                // nothing to execute: time jumps to the next timer or DMA event, or to the target
                _clock = Math.Max(_clock, Math.Min(target, _eventAt));
                continue;
            }
            StepHook?.Invoke();
            Cpu.Step();
        }
    }

    /// <summary>Diagnostics: called before every SA-1 CPU instruction when set.</summary>
    [NonState] public Action? StepHook;

    /// <summary>The console's CPU fetches its program from cartridge ROM (banks 00-3F / 80-BF at 8000h and up, or C0-FF).</summary>
    bool SnesRunsFromRom()
    {
        var c = _snes.Cpu;
        if (c.Waiting || c.Stopped) return false;
        return ((c.PBR & 0x40) == 0 && c.PC >= 0x8000) || c.PBR >= 0xC0;
    }

    /// <summary>The console's side is about to touch the SA-1: bring the SA-1 up to the console's time first.</summary>
    void CatchUp() => RunTo(_snes.Clock);

    /// <summary>The checks a loaded state must pass: the clocks sane, and the bit reader's position not negative (its window is
    /// read at the position as an index). The other state values used as indexes are masked where they are used (I-RAM, BW-RAM,
    /// BRF, the MMC registers) or range-checked (ROM offsets).</summary>
    internal bool StateIsConsistent()
    {
        long now = _snes.Clock;
        return _clock >= now - (1L << 20) && _clock <= now + (1L << 20) && _timerBase <= _clock && _clock - _timerBase < 1L << 50
            && _bits.BitPosition >= 0;
    }

    // ---------------------------------------------------------------- ROM through the Super MMC

    /// <summary>The ROM offset of a LoROM address (banks 00-3F / 80-BF, 8000-FFFF): CXB for 00-1F, DXB 20-3F, EXB 80-9F, FXB A0-BF.
    /// With the register's bit 7 set its 1 MiB block (bits 0-2) is mapped; otherwise the area keeps its own block 0-3 (fullsnes
    /// "SA-1 Memory Control": the first 2 MiB at 00-3F, the next 2 MiB at 80-BF).</summary>
    int LoRomOffset(uint bank, int a)
    {
        int area = (int)((bank >> 6 & 2) | (bank >> 5 & 1));
        byte reg = _mmc[area];
        int block = (reg & 0x80) != 0 ? reg & 7 : area;
        return block << 20 | (int)(bank & 0x1F) << 15 | (a & 0x7FFF);
    }

    /// <summary>The ROM offset of a HiROM address (banks C0-FF): C0-CF by CXB, D0-DF DXB, E0-EF EXB, F0-FF FXB, always mapped.</summary>
    int HiRomOffset(uint bank, int a) => (_mmc[(int)(bank >> 4) & 3] & 7) << 20 | (int)(bank & 0x0F) << 16 | a;

    byte Rom(int offset) => _cart.Rom[_cart.RomOffset(offset)];

    /// <summary>The ROM byte at a CPU address in either ROM area (the DMA's source), through the MMC.</summary>
    byte RomAt(uint address)
    {
        uint bank = address >> 16 & 0xFF;
        int a = (int)(address & 0xFFFF);
        return Rom((bank & 0xC0) == 0xC0 ? HiRomOffset(bank, a) : LoRomOffset(bank, a));
    }

    // ---------------------------------------------------------------- BW-RAM

    /// <summary>Bytes from the start of BW-RAM that BWPA protects: 256 shl n (all of it after reset, BWPA = FFh; manual 4.1.24).</summary>
    int ProtectedSize => 0x100 << (_bwpa & 0x0F);

    byte BwRead(int offset, byte openBus) => _bwram.Length == 0 ? openBus : _bwram[offset & _bwramMask];

    /// <summary>The protected area is open while either write enable (SBWE or CBWE bit 7) is set, for both CPUs. Inferred from
    /// Kirby's Dream Land 3, which sets only SBWE and then has the SA-1 write BW-RAM 0014h (see docs/cleanroom/SNESCHIPS.md).</summary>
    bool BwOpen => ((_sbwe | _cbwe) & 0x80) != 0;

    /// <summary>A CPU write to BW-RAM: the protected area takes it only while BW-RAM is open (<see cref="BwOpen"/>).</summary>
    void BwWrite(int offset, byte value)
    {
        if (_bwram.Length == 0) return;
        offset &= _bwramMask;
        if (!BwOpen && offset < ProtectedSize) return;
        _bwram[offset] = value;
    }

    /// <summary>The bitmap view (SA-1 banks 60-6F, or the 6000-7FFF window with BMAP bit 7): one pixel per byte, packed in
    /// BW-RAM two (4-bit, BBF bit 7 = 0) or four (2-bit) to a byte, the left pixel in the low bits. The unused high bits read 0
    /// (unverified: fullsnes does not say).</summary>
    byte BitmapRead(int pixel, byte openBus)
    {
        if (_bwram.Length == 0) return openBus;
        if ((_bbf & 0x80) != 0) return (byte)(_bwram[(pixel >> 2) & _bwramMask] >> ((pixel & 3) * 2) & 3);
        return (byte)(_bwram[(pixel >> 1) & _bwramMask] >> ((pixel & 1) * 4) & 0x0F);
    }

    void BitmapWrite(int pixel, byte value)
    {
        if (_bwram.Length == 0) return;
        bool twoBit = (_bbf & 0x80) != 0;
        int offset = (twoBit ? pixel >> 2 : pixel >> 1) & _bwramMask;
        if (!BwOpen && offset < ProtectedSize) return;
        int shift = twoBit ? (pixel & 3) * 2 : (pixel & 1) * 4, mask = (twoBit ? 3 : 0x0F) << shift;
        _bwram[offset] = (byte)((_bwram[offset] & ~mask) | ((value << shift) & mask));
    }

    // ---------------------------------------------------------------- the console's side

    /// <summary>A console CPU (or DMA) read of the SA-1's space; <paramref name="register"/> is the 24-bit address.</summary>
    public override byte Read(int register, byte openBus)
    {
        uint addr = (uint)register & 0xFFFFFF, bank = addr >> 16;
        int a = (int)(addr & 0xFFFF);
        if ((bank & 0x40) == 0)
        {
            if (a >= 0x8000)
            {
                if (bank == 0 && a >= 0xFFE0 && SnesVector(a, out byte v)) return v;
                return Rom(LoRomOffset(bank, a));
            }
            CatchUp();
            if (a >= 0x6000) return BwRead((_bmaps & 0x1F) << 13 | (a & 0x1FFF), openBus);
            if (a is >= 0x3000 and < 0x3800) return _iram[a & 0x7FF];
            if (a is >= 0x2200 and < 0x2400) return ReadPort(a, openBus);
            return openBus;
        }
        if (bank >= 0xC0) return Rom(HiRomOffset(bank, a));
        if (bank < 0x50)
        {
            CatchUp();
            int offset = (int)(bank & 0x0F) << 16 | a;
            return _cc1Active ? CharConversion1Read(offset, openBus) : BwRead(offset, openBus);
        }
        return openBus;
    }

    /// <summary>A console CPU (or DMA) write to the SA-1's space.</summary>
    public override void Write(int register, byte value)
    {
        uint addr = (uint)register & 0xFFFFFF, bank = addr >> 16;
        int a = (int)(addr & 0xFFFF);
        if ((bank & 0x40) == 0)
        {
            if (a >= 0x8000) return;
            CatchUp();
            if (a >= 0x6000) BwWrite((_bmaps & 0x1F) << 13 | (a & 0x1FFF), value);
            else if (a is >= 0x3000 and < 0x3800)
            {
                if ((_siwp >> (a >> 8 & 7) & 1) != 0) _iram[a & 0x7FF] = value;
            }
            else if (a is >= 0x2200 and < 0x2400) WriteSnesPort(a, value);
            return;
        }
        if (bank is >= 0x40 and < 0x50)
        {
            CatchUp();
            BwWrite((int)(bank & 0x0F) << 16 | a, value);
        }
    }

    /// <summary>The console's NMI and IRQ vectors, replaced by SNV / SIV while SCNT bits 4 / 6 say so (fullsnes, manual 5.5).</summary>
    bool SnesVector(int a, out byte v)
    {
        v = 0;
        if (a is 0xFFEA or 0xFFEB && (_scnt & 0x10) != 0) { v = (byte)(_snv >> ((a & 1) * 8)); return true; }
        if (a is 0xFFEE or 0xFFEF && (_scnt & 0x40) != 0) { v = (byte)(_siv >> ((a & 1) * 8)); return true; }
        return false;
    }

    /// <summary>The console's view without side effects or catching up (debugger, RAM search): ROM, I-RAM, BW-RAM; ports are
    /// open bus.</summary>
    public byte Peek(uint address, byte openBus)
    {
        uint bank = address >> 16 & 0xFF;
        int a = (int)(address & 0xFFFF);
        if ((bank & 0x40) == 0)
        {
            if (a >= 0x8000) return Rom(LoRomOffset(bank, a));
            if (a >= 0x6000) return BwRead((_bmaps & 0x1F) << 13 | (a & 0x1FFF), openBus);
            if (a is >= 0x3000 and < 0x3800) return _iram[a & 0x7FF];
            return openBus;
        }
        if (bank >= 0xC0) return Rom(HiRomOffset(bank, a));
        if (bank < 0x50) return BwRead((int)(bank & 0x0F) << 16 | a, openBus);
        return openBus;
    }

    /// <summary>The ROM offset a console address reads through the Super MMC (the code/data logger), or -1 where it is not ROM.</summary>
    public long RomOffsetAt(uint address)
    {
        uint bank = address >> 16 & 0xFF;
        int a = (int)(address & 0xFFFF);
        if ((bank & 0x40) == 0) return a >= 0x8000 ? _cart.RomOffset(LoRomOffset(bank, a)) : -1;
        return bank >= 0xC0 ? _cart.RomOffset(HiRomOffset(bank, a)) : -1;
    }

    /// <summary>Changes I-RAM or BW-RAM at a console address (cheats, RAM search), past the write protection.</summary>
    public void Poke(uint address, byte value)
    {
        uint bank = address >> 16 & 0xFF;
        int a = (int)(address & 0xFFFF);
        if ((bank & 0x40) == 0)
        {
            if (a is >= 0x3000 and < 0x3800) _iram[a & 0x7FF] = value;
            else if (a is >= 0x6000 and < 0x8000 && _bwram.Length > 0) _bwram[((_bmaps & 0x1F) << 13 | (a & 0x1FFF)) & _bwramMask] = value;
        }
        else if (bank < 0x50 && _bwram.Length > 0) _bwram[((int)(bank & 0x0F) << 16 | a) & _bwramMask] = value;
    }

    /// <summary>The console's CPU IRQ line from the SA-1: SFR's SA-1 IRQ (bit 7) and character conversion IRQ (bit 5), each as
    /// SIE enables it.</summary>
    public bool SnesIrq => (_sfrFlags & _sie & 0xA0) != 0;

    // ---------------------------------------------------------------- the SA-1 CPU's bus (ICpuBus)

    int RomCycle => _snesOnRom ? CycleSlow : CycleFast;

    byte ICpuBus.Read(uint address)
    {
        uint bank = address >> 16;
        int a = (int)(address & 0xFFFF);
        if ((bank & 0x40) == 0)
        {
            if (a >= 0x8000)
            {
                _clock += RomCycle;
                if (bank == 0 && a >= 0xFFE0 && Sa1Vector(a, out byte v)) return _mdr = v;
                return _mdr = Rom(LoRomOffset(bank, a));
            }
            if (a < 0x0800) { _clock += CycleFast; return _mdr = _iram[a]; }
            if (a >= 0x6000)
            {
                _clock += CycleSlow;
                return _mdr = (_bmap & 0x80) != 0 ? BitmapRead((_bmap & 0x7F) << 13 | (a & 0x1FFF), _mdr) : BwRead((_bmap & 0x1F) << 13 | (a & 0x1FFF), _mdr);
            }
            _clock += CycleFast;
            if (a is >= 0x3000 and < 0x3800) return _mdr = _iram[a & 0x7FF];
            if (a is >= 0x2200 and < 0x2400) return _mdr = ReadPort(a, _mdr);
            return _mdr;
        }
        if (bank >= 0xC0) { _clock += RomCycle; return _mdr = Rom(HiRomOffset(bank, a)); }
        if (bank < 0x50) { _clock += CycleSlow; return _mdr = BwRead((int)(bank & 0x0F) << 16 | a, _mdr); }
        if (bank is >= 0x60 and < 0x70) { _clock += CycleSlow; return _mdr = BitmapRead((int)(bank & 0x0F) << 16 | a, _mdr); }
        _clock += CycleFast;
        return _mdr;
    }

    void ICpuBus.Write(uint address, byte value)
    {
        uint bank = address >> 16;
        int a = (int)(address & 0xFFFF);
        _mdr = value;
        if ((bank & 0x40) == 0)
        {
            if (a >= 0x8000) { _clock += RomCycle; return; }
            if (a < 0x0800 || a is >= 0x3000 and < 0x3800)
            {
                _clock += CycleFast;
                if ((_ciwp >> (a >> 8 & 7) & 1) != 0) _iram[a & 0x7FF] = value;
                return;
            }
            if (a >= 0x6000)
            {
                _clock += CycleSlow;
                if ((_bmap & 0x80) != 0) BitmapWrite((_bmap & 0x7F) << 13 | (a & 0x1FFF), value);
                else BwWrite((_bmap & 0x1F) << 13 | (a & 0x1FFF), value);
                return;
            }
            _clock += CycleFast;
            if (a is >= 0x2200 and < 0x2400) WriteSa1Port(a, value);
            return;
        }
        if (bank >= 0xC0) { _clock += RomCycle; return; }
        if (bank < 0x50) { _clock += CycleSlow; BwWrite((int)(bank & 0x0F) << 16 | a, value); return; }
        if (bank is >= 0x60 and < 0x70) { _clock += CycleSlow; BitmapWrite((int)(bank & 0x0F) << 16 | a, value); return; }
        _clock += CycleFast;
    }

    void ICpuBus.Idle() => _clock += CycleFast;

    /// <summary>The SA-1 CPU's reset, NMI and IRQ vectors, always CRV / CNV / CIV (fullsnes, manual 5.6.1), in native and
    /// emulation mode. The emulation-mode IRQ vector is also BRK's; that a BRK there takes CIV is not documented (unverified).</summary>
    bool Sa1Vector(int a, out byte v)
    {
        int vector = a & 0xFFFE;
        ushort to = vector switch { 0xFFFC => _crv, 0xFFEA or 0xFFFA => _cnv, 0xFFEE or 0xFFFE => _civ, _ => (ushort)0 };
        v = (byte)(to >> ((a & 1) * 8));
        return vector is 0xFFFC or 0xFFEA or 0xFFFA or 0xFFEE or 0xFFFE;
    }
}
