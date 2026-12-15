namespace NesCore.Mappers;

/// <summary>
/// J.Y. Company ASIC: mappers 90, 209 (extended nametable control) and 211 (always ROM nametables + extended mirroring).
/// PRG/CHR banking modes, ROM/CIRAM nametables, MMC4-style CHR latches, the 8x8 multiplier at $5800 and the
/// prescaler + counter IRQ with four clock sources (CPU M2, PPU A12 rise, PPU reads, CPU writes).
/// </summary>
public sealed class MapperJy : BankedMapper
{
    readonly int _model; // 90, 209, 211
    readonly int[] _prgReg = new int[4];
    readonly int[] _chrLo = new int[8], _chrHi = new int[8];
    readonly int[] _ntLo = new int[4], _ntHi = new int[4];
    int _d000, _d001, _d002, _d003;
    int _mulA, _mulB, _accum, _test;
    int _prg6000;
    readonly int[] _latch = new int[2];
    readonly int[] _ntMap = new int[4]; // >=0: CIRAM page; <0: ~(1KB CHR bank) ROM nametable

    // IRQ
    bool _irqEnabled, _irq, _a12;
    int _irqMode, _irqPrescaler, _irqCounter, _irqXor;

    public MapperJy(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _model = cart.MapperNumber;
        Init();
    }
    public override string Name => $"J.Y. Company ({_model})";
    public override bool Irq => _irq;

    void Init()
    {
        Array.Clear(_prgReg); Array.Clear(_chrLo); Array.Clear(_chrHi); Array.Clear(_ntLo); Array.Clear(_ntHi);
        _d000 = _d001 = _d002 = _d003 = 0; _mulA = _mulB = _accum = _test = 0;
        _latch[0] = _latch[1] = 0; _irqEnabled = _irq = _a12 = false; _irqMode = _irqPrescaler = _irqCounter = _irqXor = 0;
        UpdateAll();
    }
    public override void Reset(bool hard) { if (hard) Init(); }

    // ---------------- register access ----------------
    public override int CpuRead(ushort addr)
    {
        if (addr >= 0x8000) return Cart.Prg[PrgMap[(addr >> 13) & 3] + (addr & 0x1FFF)];
        if (addr >= 0x6000)
        {
            if ((_d000 & 0x80) != 0) return Cart.Prg[_prg6000 + (addr & 0x1FFF)];
            return PrgRam[(addr - 0x6000) % PrgRam.Length];
        }
        if (addr >= 0x5000 && addr < 0x6000)
        {
            switch (addr & 0xF803)
            {
                case 0x5000: return 0; // jumper / solder pad bits 7-6
                case 0x5800: return (_mulA * _mulB) & 0xFF;
                case 0x5801: return ((_mulA * _mulB) >> 8) & 0xFF;
                case 0x5802: return _accum & 0xFF;
                case 0x5803: return _test;
            }
        }
        return -1;
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x8000) { WriteReg(addr, value); return; }
        if (addr >= 0x6000)
        {
            if ((_d000 & 0x80) == 0) PrgRam[(addr - 0x6000) % PrgRam.Length] = value;
        }
        else if (addr >= 0x5000 && addr < 0x6000)
        {
            switch (addr & 0xF803)
            {
                case 0x5800: _mulA = value; break;
                case 0x5801: _mulB = value; break;
                case 0x5802: _accum = (_accum + value) & 0xFF; break;
                case 0x5803: _accum = 0; _test = value; break;
            }
        }
    }

    protected override void WriteReg(ushort addr, byte v)
    {
        int idx = addr & 7;
        switch (addr & 0xF000)
        {
            case 0x8000: if ((addr & 0x800) == 0) { _prgReg[addr & 3] = v; UpdatePrg(); } break;
            case 0x9000: if ((addr & 0x800) == 0) { _chrLo[idx] = v; UpdateChr(); } break;
            case 0xA000: if ((addr & 0x800) == 0) { _chrHi[idx] = v; UpdateChr(); } break;
            case 0xB000: if ((addr & 0x800) == 0) { if (idx < 4) _ntLo[idx] = v; else _ntHi[idx - 4] = v; UpdateNt(); } break;
            case 0xC000:
                switch (addr & 7)
                {
                    // disabling acknowledges, inhibits counting and resets the prescaler (NESdev wiki "J.Y. Company ASIC")
                    case 0: if ((v & 1) != 0) _irqEnabled = true; else DisableIrq(); break;
                    case 1: _irqMode = v; break;
                    case 2: DisableIrq(); break;
                    case 3: _irqEnabled = true; break;
                    case 4: _irqPrescaler = (v ^ _irqXor) & 0xFF; break;
                    case 5: _irqCounter = (v ^ _irqXor) & 0xFF; break;
                    case 6: _irqXor = v; break;
                }
                break;
            case 0xD000:
                if ((addr & 0x800) != 0) break;
                switch (addr & 3)
                {
                    case 0: _d000 = v; UpdateAll(); break;
                    case 1: _d001 = v; UpdateNt(); break;
                    case 2: _d002 = v; UpdateNt(); break;
                    case 3: _d003 = v; UpdateAll(); break;
                }
                break;
        }
    }

    void UpdateAll() { UpdatePrg(); UpdateChr(); UpdateNt(); }

    // ---------------- PRG ----------------
    static int Rev7(int b)
    {
        int r = 0;
        for (int i = 0; i < 7; i++) if ((b & (1 << i)) != 0) r |= 1 << (6 - i);
        return r;
    }

    void UpdatePrg()
    {
        int mode = _d000 & 3;
        int outer = ((_d003 >> 1) & 3) << 6; // 512KB units, in 8KB banks
        int last = (_d000 & 4) != 0 ? _prgReg[3] : 0x7F;
        int R(int b) => mode == 3 ? Rev7(b & 0x7F) : b;
        switch (mode)
        {
            case 0:
                {
                    int b = outer | ((last & 0x0F) << 2);
                    for (int i = 0; i < 4; i++) SetPrg8(i, b + i);
                    _prg6000 = ((int)((uint)(b + 3) % (uint)Prg8Count)) * 0x2000;
                    break;
                }
            case 1:
                {
                    int lo = outer | ((_prgReg[1] & 0x1F) << 1), hi = outer | ((last & 0x1F) << 1);
                    SetPrg8(0, lo); SetPrg8(1, lo + 1); SetPrg8(2, hi); SetPrg8(3, hi + 1);
                    _prg6000 = ((int)((uint)(outer | (((last & 0x1F) << 1) + 1)) % (uint)Prg8Count)) * 0x2000;
                    break;
                }
            default:
                SetPrg8(0, outer | (R(_prgReg[0]) & 0x3F));
                SetPrg8(1, outer | (R(_prgReg[1]) & 0x3F));
                SetPrg8(2, outer | (R(_prgReg[2]) & 0x3F));
                SetPrg8(3, outer | (R(last) & 0x3F));
                _prg6000 = ((int)((uint)(outer | (R(_prgReg[3]) & 0x3F)) % (uint)Prg8Count)) * 0x2000;
                break;
        }
        // $6000 maps the bank selected by $8003 (not "last"), shifted per mode
        {
            int r3 = _prgReg[3];
            int b = mode switch { 0 => ((r3 & 0x0F) << 2) + 3, 1 => ((r3 & 0x1F) << 1) + 1, _ => R(r3) & 0x3F };
            _prg6000 = ((int)((uint)(outer | b) % (uint)Prg8Count)) * 0x2000;
        }
    }

    // ---------------- CHR ----------------
    int ChrBank1K(int i, int unitsPerBank)
    {
        // value in units of (unitsPerBank) KB, converted to a 1KB bank number
        int lo = _chrLo[i], hi = _chrHi[i];
        if ((_d003 & 0x20) == 0)
        {
            int outer256 = (((_d003 >> 3) & 3) << 1) | (_d003 & 1);
            return (outer256 << 8) | ((lo * unitsPerBank) & 0xFF);
        }
        int outer512 = (_d003 >> 3) & 3;
        return (outer512 << 9) | ((((hi & 1) << 8 | lo) * unitsPerBank) & 0x1FF);
    }

    void UpdateChr()
    {
        switch ((_d000 >> 3) & 3)
        {
            case 0: { int b = ChrBank1K(0, 8); for (int i = 0; i < 8; i++) SetChr1(i, b + i); break; }
            case 1:
                {
                    bool mmc4 = (_d003 & 0x80) != 0;
                    int l = mmc4 ? _latch[0] * 2 : 0, r = mmc4 ? 4 + _latch[1] * 2 : 4;
                    int b0 = ChrBank1K(l, 4), b1 = ChrBank1K(r, 4);
                    for (int i = 0; i < 4; i++) { SetChr1(i, b0 + i); SetChr1(4 + i, b1 + i); }
                    break;
                }
            case 2:
                for (int s = 0; s < 4; s++) { int b = ChrBank1K(s * 2, 2); SetChr1(s * 2, b); SetChr1(s * 2 + 1, b + 1); }
                break;
            default:
                for (int i = 0; i < 8; i++) SetChr1(i, ChrBank1K(i, 1));
                break;
        }
    }

    public override byte ChrRead(ushort addr)
    {
        byte v = ChrRaw(addr);
        if ((_d003 & 0x80) != 0 && ((_d000 >> 3) & 3) == 1)
        {
            int lo = addr & 0x0FFF, side = (addr >> 12) & 1, nl = -1;
            if (lo >= 0xFD8 && lo <= 0xFDF) nl = 0;
            else if (lo >= 0xFE8 && lo <= 0xFEF) nl = 1;
            if (nl >= 0 && _latch[side] != nl) { _latch[side] = nl; UpdateChr(); }
        }
        return v;
    }

    // ---------------- nametables ----------------
    void UpdateNt()
    {
        bool romNt = _model == 211 || (_model == 209 && (_d000 & 0x20) != 0);
        bool ext = _model == 211 || (_model == 209 && (_d001 & 8) != 0);
        if (!romNt && !ext)
            Mirroring = (_d001 & 3) switch { 0 => MirrorMode.Vertical, 1 => MirrorMode.Horizontal, 2 => MirrorMode.SingleScreenA, _ => MirrorMode.SingleScreenB };
        for (int i = 0; i < 4; i++)
        {
            if (romNt)
            {
                bool rom = (_d000 & 0x40) != 0 || ((_ntLo[i] ^ _d002) & 0x80) != 0;
                if (rom) { _ntMap[i] = ~((int)((uint)(_ntLo[i] | (_ntHi[i] << 8)) % (uint)Chr1Count)); continue; }
                _ntMap[i] = _ntLo[i] & 1;
            }
            else if (ext) _ntMap[i] = _ntLo[i] & 1;
            else
            {
                int m = _d001 & 3;
                _ntMap[i] = m switch { 0 => i & 1, 1 => i >> 1, 2 => 0, _ => 1 };
            }
        }
    }

    protected override byte ReadNametable(ushort addr)
    {
        int t = (addr >> 10) & 3, m = _ntMap[t];
        if (m >= 0) return Ciram[m * 0x400 + (addr & 0x3FF)];
        return Cart.Chr[(~m) * 0x400 + (addr & 0x3FF)];
    }
    protected override void WriteNametable(ushort addr, byte value)
    {
        int t = (addr >> 10) & 3, m = _ntMap[t];
        if (m >= 0) Ciram[m * 0x400 + (addr & 0x3FF)] = value;
    }

    // ---------------- IRQ ----------------
    // Clock sources ($C001 bits 0-1): 0 = every M2 cycle, 1 = PPU A12 rise (unfiltered), 2 = PPU reads (/RD strobes:
    // rendering fetches and $2007 reads, not mere address changes), 3 = CPU write cycles (any address).
    void DisableIrq() { _irqEnabled = false; _irq = false; _irqPrescaler = 0; }

    public override void CpuCycle()
    {
        int src = _irqMode & 3;
        if (src == 0 || (src == 3 && Nes.CycleIsWrite)) ClockIrq();
    }

    public override byte PpuRead(ushort addr)
    {
        if ((_irqMode & 3) == 2) ClockIrq();
        return base.PpuRead(addr);
    }

    public override void PpuAddressChanged(ushort addr)
    {
        bool high = (addr & 0x1000) != 0;
        if ((_irqMode & 3) == 1 && high && !_a12) ClockIrq();
        _a12 = high;
    }

    /// <summary>
    /// One tick of the selected source (NESdev wiki "J.Y. Company ASIC"): nothing counts while the IRQ is disabled; the masked
    /// prescaler steps in the $C001 direction and clocks the counter when it wraps (to 0 counting up, to the mask counting down);
    /// the counter's own wrap ($00 up, $FF down) raises the IRQ. Mesen 2 / MesenCE differ: they keep counting while disabled and
    /// clock the counter one tick early counting down (prescaler 1 -> 0), so their raster IRQs land one A12 rise (8 dots) earlier.
    /// </summary>
    void ClockIrq()
    {
        if (!_irqEnabled) return;
        int dir = (_irqMode >> 6) & 3;
        if (dir == 0 || dir == 3) return;
        int mask = (_irqMode & 4) != 0 ? 7 : 0xFF;
        int pre = _irqPrescaler & mask;
        bool clock = false;
        if (dir == 1) { pre = (pre + 1) & mask; clock = pre == 0; }
        else { pre = (pre - 1) & mask; clock = pre == mask; }
        _irqPrescaler = (_irqPrescaler & ~mask) | pre;
        if (!clock) return;
        if (dir == 1) { _irqCounter = (_irqCounter + 1) & 0xFF; if (_irqCounter == 0) _irq = true; }
        else { _irqCounter = (_irqCounter - 1) & 0xFF; if (_irqCounter == 0xFF) _irq = true; }
    }
}
