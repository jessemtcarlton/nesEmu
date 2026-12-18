namespace NesCore.Mappers;

/// <summary>MMC3 (TxROM) with A12-filtered scanline IRQ counter.</summary>
public class Mapper004 : BankedMapper
{
    /// <summary>
    /// IRQ counter revision. true = "new" (Sharp MMC3B/MMC3C, NES 2.0 submapper 0): an IRQ whenever the counter is 0 after a clock, so
    /// latch $00 gives an IRQ on every scanline. false = "old"/alternate (Sharp MMC3A, all NEC MMC3s, NES 2.0 submapper 4; also the MMC6,
    /// see <see cref="Mmc6"/>): only a 1-&gt;0 transition fires, by decrement or by a $C001-requested reload; an automatic reload of a
    /// counter that was already 0 does not, so latch $00 gives a single IRQ. Chosen at load by <see cref="UsesOldIrq"/>.
    /// </summary>
    public bool NewIrqBehavior = true;

    /// <summary>
    /// Old (MMC3A/NEC) IRQ behaviour for this cartridge: NES 2.0 submapper 4, or a game-database match whose chip column says MMC3A
    /// (as Mesen 2 does: the NES 2.0 database records the chip of dumped Famicom/NES carts even where it leaves the submapper at 0).
    /// </summary>
    public static bool UsesOldIrq(Cartridge cart)
        => cart.SubMapper == 4 || (cart.DbMatch?.Chip.StartsWith("MMC3A", StringComparison.OrdinalIgnoreCase) ?? false);

    protected readonly int[] _r = new int[8];
    protected int _sel;
    int _latch, _counter;
    bool _reload, _irqEnabled, _irq;
    /// <summary>M2 (CPU) cycles A12 must have been low for a rise to clock the counter.</summary>
    const int A12MinLowCycles = 3;
    bool _a12High;
    /// <summary>CPU cycle (Nes.CycleCount) at which A12 last went low.</summary>
    long _a12LowCycle = -100;

    public Mapper004(Nes nes, Cartridge cart) : base(nes, cart) { NewIrqBehavior = !UsesOldIrq(cart); Init(); }
    public override string Name => "MMC3 (TxROM)";
    public override bool Irq => _irq;

    void Init()
    {
        _r[0] = 0; _r[1] = 2; _r[2] = 4; _r[3] = 5; _r[4] = 6; _r[5] = 7; _r[6] = 0; _r[7] = 1;
        _sel = 0; _latch = 0; _counter = 0; _reload = false; _irqEnabled = false; _irq = false;
        _a12High = false; _a12LowCycle = -100;
        PrgRamEnabled = true; PrgRamWritable = true;
        Update();
    }
    public override void Reset(bool hard) { if (hard) Init(); }

    protected override void WriteReg(ushort addr, byte value)
    {
        bool odd = (addr & 1) != 0;
        switch ((addr >> 13) & 3)
        {
            case 0:
                if (!odd) _sel = value;
                else _r[_sel & 7] = value;
                Update();
                break;
            case 1:
                if (!odd)
                {
                    if (!FourScreen) Mirroring = (value & 1) != 0 ? MirrorMode.Horizontal : MirrorMode.Vertical;
                }
                else
                {
                    PrgRamEnabled = (value & 0x80) != 0;
                    PrgRamWritable = (value & 0x40) == 0;
                }
                break;
            case 2:
                if (!odd) _latch = value;
                else { _counter = 0; _reload = true; }
                break;
            default:
                if (!odd) { _irqEnabled = false; _irq = false; }
                else _irqEnabled = true;
                break;
        }
    }

    /// <summary>Raw (unmasked) CHR register value controlling the 1KB PPU slot 0-7 (for TxSROM/TQROM variants).</summary>
    protected int RawChrBank(int slot)
    {
        int s = (_sel & 0x80) != 0 ? slot ^ 4 : slot;
        if (s < 4) return ((s < 2 ? _r[0] : _r[1]) & 0xFE) | (s & 1);
        return _r[2 + s - 4];
    }

    /// <summary>Multicart/clone hook: when set, PRG/CHR bank numbers pass through (bank &amp; And) | Or and fixed banks use logical $3E/$3F.</summary>
    protected bool Multicart;
    protected int PrgAnd = 0x3F, PrgOr, ChrAnd = 0xFF, ChrOr;

    protected int PrgBank(int b) => Multicart ? (b & PrgAnd) | PrgOr : b;
    protected int ChrBank(int b) => Multicart ? (b & ChrAnd) | ChrOr : b;

    protected virtual void Update() { UpdatePrg(); UpdateChr(); }

    protected virtual void UpdateChr()
    {
        int r0 = _r[0] & 0xFE, r1 = _r[1] & 0xFE;
        if ((_sel & 0x80) == 0)
        {
            SetChr2(0, ChrBank(r0) >> 1); SetChr2(2, ChrBank(r1) >> 1);
            for (int i = 0; i < 4; i++) SetChr1(4 + i, ChrBank(_r[2 + i]));
        }
        else
        {
            for (int i = 0; i < 4; i++) SetChr1(i, ChrBank(_r[2 + i]));
            SetChr2(4, ChrBank(r0) >> 1); SetChr2(6, ChrBank(r1) >> 1);
        }
    }

    protected virtual void UpdatePrg()
    {
        int r6 = _r[6] & 0x3F, r7 = _r[7] & 0x3F;
        int second = Multicart ? PrgBank(0x3E) : LastPrg8 - 1, last = Multicart ? PrgBank(0x3F) : LastPrg8;
        if (Multicart) { r6 = PrgBank(r6); r7 = PrgBank(r7); }
        if ((_sel & 0x40) == 0) { SetPrg8(0, r6); SetPrg8(2, second); }
        else { SetPrg8(0, second); SetPrg8(2, r6); }
        SetPrg8(1, r7);
        SetPrg8(3, last);
    }

    /// <summary>
    /// Rising A12 edge clocks the counter only if A12 was low for at least 3 CPU cycles (the MMC3's M2 filter), counted
    /// in whole M2 cycles as Mesen 2 does: the 8-9 dots from the dot-337 nametable fetch to the next line's first pattern
    /// fetch span 2 or 3 cycle boundaries depending on the CPU/PPU phase (Wario's Woods' first line after enabling rendering).
    /// Sprite fetch groups interleave $2xxx garbage fetches (A12 low, ~4 dots) with $1xxx pattern fetches, which
    /// stays under the threshold, so only the real once-per-scanline edge counts.
    /// </summary>
    public override void PpuAddressChanged(ushort addr)
    {
        if ((addr & 0x1000) != 0)
        {
            if (!_a12High)
            {
                _a12High = true;
                if (Nes.CycleCount - _a12LowCycle >= A12MinLowCycles) ClockCounter();
            }
        }
        else if (_a12High)
        {
            _a12High = false;
            _a12LowCycle = Nes.CycleCount;
        }
    }

    protected void ClockCounter()
    {
        int old = _counter;
        bool wasReload = _reload;
        if (_counter == 0 || _reload) _counter = _latch;
        else _counter--;
        _reload = false;
        bool fire = NewIrqBehavior ? _counter == 0 : (old > 0 || wasReload) && _counter == 0;
        if (fire && _irqEnabled) _irq = true;
    }
}
