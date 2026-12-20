namespace NesCore.Mappers;

using NesCore.Audio;

static class Mir
{
    public static MirrorMode FromBits(int v) => (v & 3) switch { 0 => MirrorMode.Vertical, 1 => MirrorMode.Horizontal, 2 => MirrorMode.SingleScreenA, _ => MirrorMode.SingleScreenB };
}

/// <summary>Sunsoft FME-7 / 5A/5B (mapper 69): banking, $6000 ROM/RAM, 16-bit CPU-cycle down counter IRQ, 5B expansion audio.</summary>
public sealed class Mapper069 : BankedMapper
{
    readonly Sunsoft5BAudio _audio = new();
    int _cmd, _ctl6, _counter;
    bool _irqEnable, _counterEnable, _pending;
    readonly int[] _prg = new int[3];

    public Mapper069(Nes nes, Cartridge cart) : base(nes, cart) { Init(); }
    public override string Name => "Sunsoft FME-7";
    public override bool Irq => _pending;
    public override bool HasExpansionAudio => true;
    public override float ExpansionAudio => _audio.Output;
    public override void Reset(bool hard) { if (hard) Init(); }

    void Init()
    {
        _cmd = _ctl6 = _counter = 0; _irqEnable = _counterEnable = _pending = false;
        _audio.Reset();
        Array.Clear(_prg);
        for (int i = 0; i < 8; i++) SetChr1(i, i);
        Prg();
    }

    public override void CpuCycle()
    {
        _audio.Clock();
        if (!_counterEnable) return;
        _counter = (_counter - 1) & 0xFFFF;
        if (_counter == 0xFFFF && _irqEnable) _pending = true;
    }

    void Prg()
    {
        SetPrg8(0, _prg[0]); SetPrg8(1, _prg[1]); SetPrg8(2, _prg[2]); SetPrg8(3, LastPrg8);
    }

    public override int CpuRead(ushort addr)
    {
        if (addr >= 0x6000 && addr < 0x8000)
        {
            int off = addr & 0x1FFF;
            if ((_ctl6 & 0x40) == 0) return Cart.Prg[(int)((uint)(_ctl6 & 0x3F) % (uint)Prg8Count) * 0x2000 + off];
            if ((_ctl6 & 0x80) != 0) return PrgRam[off % PrgRam.Length];
            return -1;
        }
        return base.CpuRead(addr);
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x6000 && addr < 0x8000)
        {
            if ((_ctl6 & 0xC0) == 0xC0) PrgRam[(addr & 0x1FFF) % PrgRam.Length] = value;
            return;
        }
        base.CpuWrite(addr, value);
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        if (addr < 0xA000) { _cmd = value & 0xF; return; }
        if (addr >= 0xC000) { if (addr < 0xE000) _audio.WriteSelect(value); else _audio.WriteData(value); return; } // 5B audio
        int p = value;
        switch (_cmd)
        {
            case 0: case 1: case 2: case 3: case 4: case 5: case 6: case 7: SetChr1(_cmd, p); break;
            case 8: _ctl6 = p; break;
            case 9: _prg[0] = p & 0x3F; Prg(); break;
            case 0xA: _prg[1] = p & 0x3F; Prg(); break;
            case 0xB: _prg[2] = p & 0x3F; Prg(); break;
            case 0xC: if (!FourScreen) Mirroring = Mir.FromBits(p); break;
            case 0xD: _irqEnable = (p & 1) != 0; _counterEnable = (p & 0x80) != 0; _pending = false; break;
            case 0xE: _counter = (_counter & 0xFF00) | p; break;
            case 0xF: _counter = (_counter & 0x00FF) | (p << 8); break;
        }
    }
}

/// <summary>Namco 163 (mapper 19): banking, CIRAM-as-CHR / nametable selection, 15-bit IRQ, wavetable audio (<see cref="Namco163Audio"/>; its 128-byte RAM is the $4800 port).</summary>
public sealed class Mapper019 : BankedMapper
{
    readonly int[] _chr = new int[8], _nt = new int[4], _prg = new int[3];
    readonly Namco163Audio _audio = new();
    int _irqCounter;
    bool _pending, _dis0, _dis1;

    public Mapper019(Nes nes, Cartridge cart) : base(nes, cart) { Init(); }
    public override string Name => "Namco 163";
    public override bool Irq => _pending;
    public override bool HasExpansionAudio => true;
    public override float ExpansionAudio => _audio.Output;
    public override void Reset(bool hard) { if (hard) Init(); }

    void Init()
    {
        Array.Clear(_chr); Array.Clear(_nt); Array.Clear(_prg); _audio.Reset();
        _irqCounter = 0; _pending = _dis0 = _dis1 = false;
        SetPrgs();
    }

    void SetPrgs() { SetPrg8(0, _prg[0]); SetPrg8(1, _prg[1]); SetPrg8(2, _prg[2]); SetPrg8(3, LastPrg8); }

    public override void CpuCycle()
    {
        _audio.Clock();
        if ((_irqCounter & 0x8000) != 0 && (_irqCounter & 0x7FFF) != 0x7FFF)
        {
            _irqCounter++;
            if ((_irqCounter & 0x7FFF) == 0x7FFF) _pending = true;
        }
    }

    public override int CpuPeek(ushort addr)
    {
        if (addr >= 0x6000) return base.CpuRead(addr);
        if (addr >= 0x5800) return (_irqCounter >> 8) & 0xFF;
        if (addr >= 0x5000) return _irqCounter & 0xFF;
        if (addr >= 0x4800) return _audio.Ram[_audio.Addr];
        return -1;
    }

    public override int CpuRead(ushort addr)
    {
        int v = CpuPeek(addr);
        if (addr >= 0x4800 && addr < 0x5000) _audio.ReadData();
        return v;
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x6000) { base.CpuWrite(addr, value); return; }
        if (addr >= 0x5800) { _irqCounter = (_irqCounter & 0xFF) | (value << 8); _pending = false; }
        else if (addr >= 0x5000) { _irqCounter = (_irqCounter & 0xFF00) | value; _pending = false; }
        else if (addr >= 0x4800) _audio.WriteData(value);
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        switch (addr & 0xF800)
        {
            case 0x8000: case 0x8800: case 0x9000: case 0x9800: case 0xA000: case 0xA800: case 0xB000: case 0xB800:
                _chr[(addr - 0x8000) >> 11] = value; break;
            case 0xC000: case 0xC800: case 0xD000: case 0xD800:
                _nt[(addr - 0xC000) >> 11] = value; break;
            case 0xE000: _prg[0] = value & 0x3F; _audio.Disabled = (value & 0x40) != 0; SetPrgs(); break;
            case 0xE800: _prg[1] = value & 0x3F; _dis0 = (value & 0x40) != 0; _dis1 = (value & 0x80) != 0; SetPrgs(); break;
            case 0xF000: _prg[2] = value & 0x3F; SetPrgs(); break;
            case 0xF800: _audio.Addr = value & 0x7F; _audio.AutoInc = (value & 0x80) != 0; break;
        }
    }

    bool IsCiramChr(int slot) => _chr[slot] >= 0xE0 && !(slot < 4 ? _dis0 : _dis1);

    public override byte ChrRead(ushort addr)
    {
        int slot = (addr >> 10) & 7;
        if (IsCiramChr(slot)) return Ciram[((_chr[slot] & 1) << 10) | (addr & 0x3FF)];
        return Cart.Chr[(int)((uint)_chr[slot] % (uint)Chr1Count) * 0x400 + (addr & 0x3FF)];
    }
    public override byte ChrPeek(ushort addr) => ChrRead(addr);
    public override void ChrWrite(ushort addr, byte value)
    {
        int slot = (addr >> 10) & 7;
        if (IsCiramChr(slot)) Ciram[((_chr[slot] & 1) << 10) | (addr & 0x3FF)] = value;
        else if (Cart.ChrIsRam) Cart.Chr[(int)((uint)_chr[slot] % (uint)Chr1Count) * 0x400 + (addr & 0x3FF)] = value;
    }

    protected override byte ReadNametable(ushort addr)
    {
        int v = _nt[(addr >> 10) & 3], off = addr & 0x3FF;
        if (v >= 0xE0) return Ciram[((v & 1) << 10) | off];
        return Cart.Chr[(int)((uint)v % (uint)Chr1Count) * 0x400 + off];
    }
    protected override void WriteNametable(ushort addr, byte value)
    {
        int v = _nt[(addr >> 10) & 3];
        if (v >= 0xE0) Ciram[((v & 1) << 10) | (addr & 0x3FF)] = value;
    }
}

/// <summary>Bandai FCG / LZ93D50 (mapper 16, 159; NESdev "Bandai FCG board"). The LZ93D50 boards with a battery save to a
/// serial EEPROM on an I2C bus: an X24C01 (128 bytes, mapper 159) or a 24C02 (256 bytes, mapper 16). The CPU drives SCL and SDA
/// with $800D bits 5 and 6 and reads the EEPROM's SDA as bit 4 of $6000-$7FFF; the contents are kept in the first bytes of
/// <see cref="Mapper.SaveRam"/>, so they are saved like battery RAM. Mapper 157 is the Datach Joint ROM System: unbanked CHR RAM
/// and the main unit's 24C02; its barcode reader and Battle Rush's second EEPROM are not emulated. Mapper 153 (Famicom Jump II):
/// 8 KiB battery WRAM enabled by $800D bit 5, unbanked CHR RAM, and $8000-$8003 bit 0 selecting the 256 KiB half of the PRG ROM.</summary>
public sealed class Mapper016 : BankedMapper
{
    int _latch, _counter;
    bool _enabled, _pending;

    // the EEPROM: 0 none, 128 (X24C01: the first byte after a start is the word address and R/W) or 256 (24C02: a device byte
    // 1010xxx R/W comes first, a write's next byte is the word address)
    readonly int _eeprom;
    readonly bool _datach, _sram;
    int _inner, _outer;
    bool _scl = true, _sda = true, _out = true;
    int _phase, _bit, _shift, _address;
    const int Idle = 0, Device = 1, Word = 2, Write = 3, Read = 4, Ignore = 5;
    bool _ackClock, _sendingAck;

    public Mapper016(Nes nes, Cartridge cart) : base(nes, cart)
    {
        PrgRamEnabled = false;
        SetPrg16(0, 0); SetPrg16(2, Prg8Count / 2 - 1);
        for (int i = 0; i < 8; i++) SetChr1(i, i);
        _datach = cart.MapperNumber == 157;
        _sram = cart.MapperNumber == 153;
        // NESdev: Famicom Jump II freezes on a black screen when its WRAM is all zeros, as a new emulated save would be; real
        // SRAM that never held a save is not, so it starts at 0xFF (a loaded save replaces it)
        if (_sram) { UpdatePrg(); Array.Fill(PrgRam, (byte)0xFF); }
        _eeprom = cart.MapperNumber == 159 ? 128 : _datach || (cart.HasBattery && cart.SubMapper != 4) ? 256 : 0;
    }
    public override string Name => "Bandai FCG";
    public override bool Irq => _pending;

    public override void CpuCycle()
    {
        if (!_enabled) return;
        if (_counter == 0) _pending = true;
        _counter = (_counter - 1) & 0xFFFF;
    }

    public override int CpuRead(ushort addr)
        => _sram ? base.CpuRead(addr) : addr >= 0x6000 && addr < 0x8000 ? _eeprom == 0 ? 0x10 : (Nes.OpenBus & 0xEF) | (_out ? 0x10 : 0) : base.CpuRead(addr);
    public override int CpuPeek(ushort addr) => CpuRead(addr);

    protected override void WriteLowReg(ushort addr, byte value)
    {
        if (!_sram) WriteReg(addr, value);
    }

    void UpdatePrg()
    {
        SetPrg16(0, _outer << 4 | _inner);
        SetPrg16(2, _outer << 4 | 15);
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        switch (addr & 0xF)
        {
            case 0: case 1: case 2: case 3: case 4: case 5: case 6: case 7:
                if (_sram) { if ((addr & 4) == 0) { _outer = value & 1; UpdatePrg(); } }
                else if (!_datach) SetChr1(addr & 7, value);
                break;
            case 8:
                if (_sram) { _inner = value & 0xF; UpdatePrg(); }
                else SetPrg16(0, value & 0xF);
                break;
            case 9: if (!FourScreen) Mirroring = Mir.FromBits(value); break;
            case 0xA: _enabled = (value & 1) != 0; _pending = false; _counter = _latch; break;
            case 0xB: _latch = (_latch & 0xFF00) | value; break;
            case 0xC: _latch = (_latch & 0x00FF) | (value << 8); break;
            case 0xD:
                if (_sram) PrgRamEnabled = (value & 0x20) != 0;
                else if (_eeprom != 0) Bus((value & 0x20) != 0, (value & 0x40) != 0);
                break;
        }
    }

    /// <summary>One change of the I2C lines. SDA falling while SCL is high is a start, rising while SCL is high a stop; data
    /// moves MSB first, sampled while SCL rises and changed while it is low; the receiver pulls SDA low in the ninth clock to
    /// acknowledge (the I2C protocol of the 24Cxx data sheets).</summary>
    void Bus(bool scl, bool sda)
    {
        if (_scl && scl && _sda && !sda) { _phase = _eeprom == 128 ? Word : Device; _bit = 0; _shift = 0; _out = true; _ackClock = false; }
        else if (_scl && scl && !_sda && sda) { _phase = Idle; _out = true; }
        else if (!_scl && scl) Rise(sda);
        else if (_scl && !scl) Fall();
        _scl = scl; _sda = sda;
    }

    void Rise(bool sda)
    {
        if (_phase is Idle or Ignore) return;
        if (_ackClock)
        {
            // in a read the master acknowledges each byte; without it the EEPROM stops sending
            if (!_sendingAck && _phase == Read && sda) _phase = Ignore;
            return;
        }
        if (_phase != Read && _bit < 8) { _shift = (_shift << 1) | (sda ? 1 : 0); _bit++; }
    }

    void Fall()
    {
        if (_phase is Idle or Ignore) { _out = true; return; }
        var mem = PrgRam;
        if (_ackClock)
        {
            // the ninth clock is over: release SDA, start the next byte
            _ackClock = false; _out = true; _bit = 0; _shift = 0;
            if (_phase == Read) { _shift = mem[_address]; _out = (_shift & 0x80) != 0; _bit = 1; }
            return;
        }
        if (_phase == Read)
        {
            if (_bit < 8) { _out = (_shift & (0x80 >> _bit)) != 0; _bit++; }
            else { _out = true; _ackClock = true; _sendingAck = false; _address = (_address + 1) % _eeprom; }
            return;
        }
        if (_bit < 8) return;
        // a whole byte received: act on it and acknowledge
        int b = _shift & 0xFF;
        bool ack = true;
        switch (_phase)
        {
            case Device:
                if ((b & 0xF0) != 0xA0) { ack = false; _phase = Ignore; }
                else _phase = (b & 1) != 0 ? Read : Word;
                break;
            case Word when _eeprom == 128:
                _address = (b >> 1) & 0x7F; _phase = (b & 1) != 0 ? Read : Write;
                break;
            case Word:
                _address = b; _phase = Write;
                break;
            case Write:
                mem[_address] = (byte)b;
                int page = _eeprom == 128 ? 4 : 8; // a write wraps inside its page
                _address = (_address & ~(page - 1)) | ((_address + 1) & (page - 1));
                break;
        }
        if (ack) { _out = false; _ackClock = true; _sendingAck = true; }
        else _out = true;
    }
}

/// <summary>Irem H3001 (mapper 65).</summary>
public sealed class Mapper065 : BankedMapper
{
    int _reload, _counter;
    bool _enabled, _pending;

    public Mapper065(Nes nes, Cartridge cart) : base(nes, cart)
    {
        SetPrg8(0, 0); SetPrg8(1, 1); SetPrg8(2, Prg8Count - 2); SetPrg8(3, LastPrg8);
        for (int i = 0; i < 8; i++) SetChr1(i, i);
    }
    public override string Name => "Irem H3001";
    public override bool Irq => _pending;

    public override void CpuCycle()
    {
        if (_enabled && _counter > 0 && --_counter == 0) { _pending = true; _enabled = false; }
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        switch (addr)
        {
            case 0x8000: SetPrg8(0, value); return;
            case 0xA000: SetPrg8(1, value); return;
            case 0xC000: SetPrg8(2, value); return;
            case 0x9001: if (!FourScreen) Mirroring = (value & 0x80) != 0 ? MirrorMode.Horizontal : MirrorMode.Vertical; return;
            case 0x9003: _enabled = (value & 0x80) != 0; _pending = false; return;
            case 0x9004: _counter = _reload; _pending = false; return;
            case 0x9005: _reload = (_reload & 0x00FF) | (value << 8); return;
            case 0x9006: _reload = (_reload & 0xFF00) | value; return;
        }
        if (addr >= 0xB000 && addr <= 0xB007) SetChr1(addr & 7, value);
    }
}

/// <summary>Sunsoft-4 (mapper 68), including CHR-ROM nametables. Submapper 1 is the Sunsoft Dual Cartridge System (Nantettatte!!
/// Baseball, NESdev "INES Mapper 068"): the dump holds the 128 KiB game and then the option cartridge's ROM. $F000 bit 3 = 1 maps a
/// game bank at $8000, 0 an option ROM bank; $C000 stays on the game's last bank. The option cartridge's licensing timer: writes
/// to $6000-$7FFF while WRAM is disabled restart it, and 107520 M2 cycles later the option ROM reads as open bus (the game checks
/// that it does).</summary>
public sealed class Mapper068 : BankedMapper
{
    readonly int[] _ntReg = new int[2];
    bool _chrNt;
    int _mir;

    // 16 KiB banks of the game and of the option ROM (0: none)
    readonly int _game, _option;
    bool _external;
    int _licence;
    const int LicenceCycles = 107520;

    public Mapper068(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _game = Prg8Count / 2;
        if (cart.SubMapper == 1 && _game > 8) { _option = _game - 8; _game = 8; }
        SetPrg16(0, 0); SetPrg16(2, _game - 1);
        PrgRamEnabled = false;
    }
    public override string Name => "Sunsoft-4";

    protected override void WriteReg(ushort addr, byte value)
    {
        switch (addr & 0xF000)
        {
            case 0x8000: SetChr2(0, value); break;
            case 0x9000: SetChr2(2, value); break;
            case 0xA000: SetChr2(4, value); break;
            case 0xB000: SetChr2(6, value); break;
            case 0xC000: _ntReg[0] = value | 0x80; break;
            case 0xD000: _ntReg[1] = value | 0x80; break;
            case 0xE000:
                _mir = value & 3; _chrNt = (value & 0x10) != 0;
                if (!FourScreen) Mirroring = Mir.FromBits(value);
                break;
            case 0xF000:
                _external = _option > 0 && (value & 8) == 0;
                SetPrg16(0, _option > 0 ? _external ? _game + (value & 7) % _option : value & 7 : value & 0xF);
                PrgRamEnabled = (value & 0x10) != 0;
                break;
        }
    }

    protected override void WriteLowReg(ushort addr, byte value)
    {
        if (_option > 0 && !PrgRamEnabled) _licence = LicenceCycles;
    }

    public override void CpuCycle()
    {
        if (_licence > 0) _licence--;
    }

    public override int CpuRead(ushort addr)
        => _external && _licence == 0 && addr is >= 0x8000 and < 0xC000 ? -1 : base.CpuRead(addr);
    public override int CpuPeek(ushort addr) => CpuRead(addr);

    int NtSel(int table) => _mir switch { 0 => table & 1, 1 => table >> 1, 2 => 0, _ => 1 };

    protected override byte ReadNametable(ushort addr)
    {
        if (!_chrNt) return base.ReadNametable(addr);
        int bank = _ntReg[NtSel((addr >> 10) & 3)];
        return Cart.Chr[(int)((uint)bank % (uint)Chr1Count) * 0x400 + (addr & 0x3FF)];
    }
    protected override void WriteNametable(ushort addr, byte value)
    {
        if (!_chrNt) base.WriteNametable(addr, value);
    }
}

/// <summary>TxSROM (mapper 118): MMC3 where CHR register bit 7 selects the CIRAM page of the nametable.</summary>
public sealed class Mapper118 : Mapper004
{
    public Mapper118(Nes nes, Cartridge cart) : base(nes, cart) { }
    public override string Name => "TxSROM";
    int Page(ushort addr) => (RawChrBank((addr >> 10) & 3) >> 7) & 1;
    protected override byte ReadNametable(ushort addr) => Ciram[Page(addr) * 0x400 + (addr & 0x3FF)];
    protected override void WriteNametable(ushort addr, byte value) => Ciram[Page(addr) * 0x400 + (addr & 0x3FF)] = value;
}

/// <summary>TQROM (mapper 119): MMC3 where CHR bank bit 6 selects 8KB CHR-RAM instead of CHR-ROM.</summary>
public sealed class Mapper119 : Mapper004
{
    readonly byte[] _chrRam = new byte[0x2000];
    public Mapper119(Nes nes, Cartridge cart) : base(nes, cart) { }
    public override string Name => "TQROM";

    public override byte ChrRead(ushort addr)
    {
        int raw = RawChrBank((addr >> 10) & 7);
        if ((raw & 0x40) != 0) return _chrRam[((raw & 7) << 10) | (addr & 0x3FF)];
        return Cart.Chr[(int)((uint)(raw & 0x3F) % (uint)Chr1Count) * 0x400 + (addr & 0x3FF)];
    }
    public override byte ChrPeek(ushort addr) => ChrRead(addr);
    public override void ChrWrite(ushort addr, byte value)
    {
        int raw = RawChrBank((addr >> 10) & 7);
        if ((raw & 0x40) != 0) _chrRam[((raw & 7) << 10) | (addr & 0x3FF)] = value;
    }
}

/// <summary>UNROM-180: $8000 fixed to the first bank, $C000 switchable.</summary>
public sealed class Mapper180 : BankedMapper
{
    public Mapper180(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg16(0, 0); SetPrg16(2, 0); SetChr8(0); }
    public override string Name => "UNROM (180)";
    protected override void WriteReg(ushort addr, byte value) => SetPrg16(2, value);
}

/// <summary>NINA-03/06 (79) and Sachen/AVE variant (113): registers at $4100-$5FFF (addr &amp; $E100 == $4100).</summary>
public sealed class Mapper079 : BankedMapper
{
    readonly bool _m113;
    public Mapper079(Nes nes, Cartridge cart) : base(nes, cart) { _m113 = cart.MapperNumber == 113; SetPrg32(0); SetChr8(0); }
    public override string Name => _m113 ? "NINA-03/06 (113)" : "NINA-03/06";
    protected override void WriteReg(ushort addr, byte value) { }
    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x4020 && addr < 0x6000)
        {
            if ((addr & 0xE100) != 0x4100) return;
            if (_m113)
            {
                SetPrg32((value >> 3) & 7);
                SetChr8((value & 7) | ((value >> 3) & 8));
                if (!FourScreen) Mirroring = (value & 0x80) != 0 ? MirrorMode.Vertical : MirrorMode.Horizontal;
            }
            else { SetPrg32((value >> 3) & 1); SetChr8(value & 7); }
            return;
        }
        base.CpuWrite(addr, value);
    }
}

/// <summary>Simple $6000-$7FFF latch boards: 87, 140, 184.</summary>
public sealed class MapperLow6000 : BankedMapper
{
    readonly int _m;
    public MapperLow6000(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _m = cart.MapperNumber; PrgRamEnabled = false;
        SetPrg32(0);
        if (_m == 184) { SetChr4(0, 0); SetChr4(4, 4); } else SetChr8(0);
    }
    public override string Name => _m switch { 87 => "Jaleco JF-05 (87)", 140 => "Jaleco JF-11 (140)", _ => "Sunsoft-1 (184)" };
    protected override void WriteReg(ushort addr, byte value) { }
    protected override void WriteLowReg(ushort addr, byte value)
    {
        switch (_m)
        {
            case 87: SetChr8(((value & 1) << 1) | ((value >> 1) & 1)); break;
            case 140: SetPrg32((value >> 4) & 3); SetChr8(value & 0xF); break;
            default: SetChr4(0, value & 7); SetChr4(4, 4 | ((value >> 4) & 7)); break;
        }
    }
}

/// <summary>Camerica Quattro (232): outer 64KB block at $8000-$9FFF, inner page at $C000-$FFFF.</summary>
public sealed class Mapper232 : BankedMapper
{
    int _block, _page;
    public Mapper232(Nes nes, Cartridge cart) : base(nes, cart) { Update(); SetChr8(0); }
    public override string Name => "Camerica Quattro";
    protected override void WriteReg(ushort addr, byte value)
    {
        if (addr < 0xC000) _block = (value >> 3) & 3; else _page = value & 3;
        Update();
    }
    void Update() { SetPrg16(0, _block * 4 + _page); SetPrg16(2, _block * 4 + 3); }
}

/// <summary>Mapper 240: $4020-$5FFF latch, PRG 32KB = high nibble, CHR 8KB = low nibble.</summary>
public sealed class Mapper240 : BankedMapper
{
    public Mapper240(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg32(0); SetChr8(0); }
    public override string Name => "Mapper 240";
    protected override void WriteReg(ushort addr, byte value) { }
    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x4020 && addr < 0x6000) { SetPrg32(value >> 4); SetChr8(value & 0xF); return; }
        base.CpuWrite(addr, value);
    }
}
