namespace NesCore.Mappers;

/// <summary>Shared A12-edge scanline counter (MMC3-style filter) for non-MMC3 boards.</summary>
public abstract class A12IrqMapper : BankedMapper
{
    protected int IrqLatch, IrqCounter;
    protected bool IrqReload, IrqEnabled, IrqPending;
    bool _a12High;
    long _a12LowTime = -100;
    long PpuTime => PpuDotTime;

    protected A12IrqMapper(Nes nes, Cartridge cart) : base(nes, cart) { }
    public override bool Irq => IrqPending;

    /// <summary>Whether A12 edges clock the counter (RAMBO-1 can switch to CPU-cycle mode).</summary>
    protected virtual bool A12ClocksCounter => true;
    /// <summary>A rising A12 edge counts only after A12 was low for at least this many PPU dots.</summary>
    protected virtual int A12MinLowDots => 10;

    public override void PpuAddressChanged(ushort addr)
    {
        if ((addr & 0x1000) != 0)
        {
            if (!_a12High)
            {
                _a12High = true;
                if (A12ClocksCounter && PpuTime - _a12LowTime >= A12MinLowDots) ClockIrq();
            }
        }
        else if (_a12High)
        {
            _a12High = false;
            _a12LowTime = PpuTime;
        }
    }

    /// <summary>One counter clock (MMC3 "new" behaviour: IRQ whenever the counter is 0 after a clock).</summary>
    protected abstract void ClockIrq();
}

/// <summary>Taito TC0190 (33) and TC0690 (48, adds an MMC3-style scanline IRQ and moves the mirroring bit to $E000).</summary>
public sealed class MapperTc0190 : A12IrqMapper
{
    readonly bool _m48;
    public MapperTc0190(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _m48 = cart.MapperNumber == 48;
        SetPrg8(0, 0); SetPrg8(1, 1); SetPrg8(2, Prg8Count - 2); SetPrg8(3, LastPrg8);
        for (int i = 0; i < 8; i++) SetChr1(i, i);
    }
    public override string Name => _m48 ? "Taito TC0690 (48)" : "Taito TC0190 (33)";

    protected override void WriteReg(ushort addr, byte value)
    {
        if (!_m48 && addr >= 0xC000) return;
        switch (addr & (_m48 ? 0xE003 : 0xA003))
        {
            case 0x8000: SetPrg8(0, value & 0x3F); if (!_m48) MirrorHv((value & 0x40) != 0); break;
            case 0x8001: SetPrg8(1, value & 0x3F); break;
            case 0x8002: SetChr2(0, value); break;
            case 0x8003: SetChr2(2, value); break;
            case 0xA000: case 0xA001: case 0xA002: case 0xA003: SetChr1(4 + (addr & 3), value); break;
            case 0xC000: IrqLatch = value ^ 0xFF; break;
            case 0xC001: IrqCounter = 0; IrqReload = true; break;
            case 0xC002: IrqEnabled = true; break;
            case 0xC003: IrqEnabled = false; IrqPending = false; break;
            case 0xE000: MirrorHv((value & 0x40) != 0); break;
        }
    }

    protected override void ClockIrq()
    {
        if (IrqCounter == 0 || IrqReload) IrqCounter = IrqLatch; else IrqCounter--;
        IrqReload = false;
        if (IrqCounter == 0 && IrqEnabled) IrqPending = true;
    }
}

/// <summary>
/// Tengen RAMBO-1 (mapper 64): banking here; the IRQ counter (A12 and CPU-cycle modes, $C000-$E001) is a clean-room stub,
/// see docs/cleanroom/SPEC.md.
/// </summary>
public class Mapper064 : A12IrqMapper
{
    readonly int[] _r = new int[16];
    int _cmd;
    /// <summary>Raw CHR bank number of each 1KB PPU slot (mapper 158 takes CIRAM A10 from bit 7).</summary>
    protected readonly int[] ChrReg = new int[8];

    public Mapper064(Nes nes, Cartridge cart) : base(nes, cart)
    {
        // power-on registers are all zero (Alien Syndrome (158) never writes R2-R5 before its status bar is shown, so they
        // must read as bank 0 there)
        PrgRamEnabled = false;
        Update();
    }
    public override string Name => "Tengen RAMBO-1";
    protected override bool A12ClocksCounter => throw new NotImplementedException("cleanroom: Mapper064.A12ClocksCounter");
    protected override int A12MinLowDots => throw new NotImplementedException("cleanroom: Mapper064.A12MinLowDots");

    protected override void WriteReg(ushort addr, byte value)
    {
        switch (addr & 0xE001)
        {
            case 0x8000: _cmd = value; Update(); break;
            case 0x8001: _r[_cmd & 0xF] = value; Update(); break;
            case 0xA000: MirrorHv((value & 1) != 0); break;
            default: WriteIrqReg((ushort)(addr & 0xE001), value); break; // $C000, $C001, $E000, $E001
        }
    }

    /// <summary>IRQ register write; <paramref name="reg"/> is $C000, $C001, $E000 or $E001.</summary>
    void WriteIrqReg(ushort reg, byte value) => throw new NotImplementedException("cleanroom: Mapper064.WriteIrqReg");

    /// <summary>Once per CPU cycle (Nes.StartCycle, before the APU).</summary>
    public override void CpuCycle() => throw new NotImplementedException("cleanroom: Mapper064.CpuCycle");

    /// <summary>A filtered A12 rise (only while <see cref="A12ClocksCounter"/>).</summary>
    protected override void ClockIrq() => throw new NotImplementedException("cleanroom: Mapper064.ClockIrq");

    void Update()
    {
        bool k = (_cmd & 0x20) != 0, inv = (_cmd & 0x80) != 0;
        Span<int> c = stackalloc int[8];
        if (k) { c[0] = _r[0]; c[1] = _r[8]; c[2] = _r[1]; c[3] = _r[9]; }
        else { c[0] = _r[0] & 0xFE; c[1] = _r[0] | 1; c[2] = _r[1] & 0xFE; c[3] = _r[1] | 1; }
        for (int i = 0; i < 4; i++) c[4 + i] = _r[2 + i];
        for (int i = 0; i < 8; i++) SetChr1(i, ChrReg[i] = c[inv ? i ^ 4 : i]);
        if ((_cmd & 0x40) == 0) { SetPrg8(0, _r[6]); SetPrg8(1, _r[7]); SetPrg8(2, _r[15]); }
        else { SetPrg8(0, _r[15]); SetPrg8(1, _r[6]); SetPrg8(2, _r[7]); }
        SetPrg8(3, LastPrg8);
    }
}
