namespace NesCore.Mappers;

using NesCore.Audio;

/// <summary>Shared Konami VRC IRQ counter (VRC4 / VRC6 / VRC7): 8-bit up counter with 341/3 scanline prescaler or CPU-cycle mode.</summary>
public sealed class VrcIrq
{
    public byte Latch, Counter;
    public bool Enabled, EnableAfterAck, CycleMode, Pending;
    int _prescaler = 341;

    public void WriteControl(byte v)
    {
        EnableAfterAck = (v & 1) != 0;
        Enabled = (v & 2) != 0;
        CycleMode = (v & 4) != 0;
        Pending = false;
        if (Enabled) { Counter = Latch; _prescaler = 341; }
    }

    public void Acknowledge() { Pending = false; Enabled = EnableAfterAck; }

    /// <summary>Call once per CPU cycle.</summary>
    public void Clock()
    {
        if (!Enabled) return;
        if (CycleMode) Tick();
        else
        {
            _prescaler -= 3;
            if (_prescaler <= 0) { _prescaler += 341; Tick(); }
        }
    }

    void Tick()
    {
        if (Counter == 0xFF) { Counter = Latch; Pending = true; }
        else Counter++;
    }

    public void Reset() { Latch = Counter = 0; Enabled = EnableAfterAck = CycleMode = Pending = false; _prescaler = 341; }
}

/// <summary>VRC2 / VRC4: mappers 21, 22, 23, 25.</summary>
public sealed class MapperVrc24 : BankedMapper
{
    readonly int _mapper, _sub;
    readonly bool _isVrc4;
    readonly VrcIrq _irq = new();
    readonly int[] _chr = new int[8];
    int _prg0, _prg1;
    bool _swap;

    public MapperVrc24(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _mapper = cart.MapperNumber;
        _sub = cart.SubMapper; // NES 2.0 header or game database (0 = unknown wiring)
        // VRC2: 22, and NES 2.0 submapper 3 of 23/25. Others are VRC4 (a VRC2 simply never uses the extra registers).
        _isVrc4 = _mapper != 22 && !(_sub == 3 && (_mapper == 23 || _mapper == 25));
        Init();
    }

    public override string Name => _isVrc4 ? "VRC4" : "VRC2";

    // VRC2 boards without PRG-RAM have a 1-bit latch at $6000-$6FFF (the chip's "microwire" pins, NESdev wiki VRC2):
    // a write stores D0, a read returns it in D0 with open bus in D1-D7. Contra (J) and Wai Wai World use it
    // (copy-protection check); with the game database marking these boards RAM-less, plain open bus broke them.
    int _wramLatch;
    bool HasLatch => !_isVrc4 && !Cart.HasPrgRam;

    public override int CpuRead(ushort addr)
    {
        if (addr is >= 0x6000 and < 0x7000 && HasLatch) return (Nes.OpenBus & 0xFE) | _wramLatch;
        return base.CpuRead(addr);
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr is >= 0x6000 and < 0x7000 && HasLatch) { _wramLatch = value & 1; return; }
        base.CpuWrite(addr, value);
    }
    public override bool Irq => _irq.Pending;
    public override void CpuCycle() => _irq.Clock();
    public override void Reset(bool hard) { if (hard) Init(); }

    void Init()
    {
        _irq.Reset(); Array.Clear(_chr); _prg0 = _prg1 = 0; _swap = false;
        PrgRamEnabled = true; PrgRamWritable = true;
        Update();
    }

    static int Pair(int a, int lo, int hi)
    {
        int x = (a >> lo) & 1, y = (a >> hi) & 1;
        return x | (y << 1);
    }

    /// <summary>Decodes the two register-select address lines into a 0-3 value (all known wirings OR-ed when the submapper is unknown).</summary>
    int Decode(int a)
    {
        switch (_mapper)
        {
            case 21:
                if (_sub == 1) return Pair(a, 1, 2);
                if (_sub == 2) return Pair(a, 6, 7);
                return Pair(a, 1, 2) | Pair(a, 6, 7);
            case 22: return Pair(a, 1, 0);
            case 23:
                if (_sub == 1 || _sub == 3) return Pair(a, 0, 1);
                if (_sub == 2) return Pair(a, 2, 3);
                return Pair(a, 0, 1) | Pair(a, 2, 3);
            default: // 25
                if (_sub == 1 || _sub == 3) return Pair(a, 1, 0);
                if (_sub == 2) return Pair(a, 3, 2);
                return Pair(a, 1, 0) | Pair(a, 3, 2);
        }
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        int reg = Decode(addr);
        switch (addr & 0xF000)
        {
            case 0x8000: _prg0 = value & 0x1F; Update(); break;
            case 0xA000: _prg1 = value & 0x1F; Update(); break;
            case 0x9000:
                if (reg < 2)
                {
                    if (!FourScreen)
                    {
                        int m = _isVrc4 ? value & 3 : value & 1;
                        Mirroring = m switch { 0 => MirrorMode.Vertical, 1 => MirrorMode.Horizontal, 2 => MirrorMode.SingleScreenA, _ => MirrorMode.SingleScreenB };
                    }
                }
                else if (_isVrc4)
                {
                    PrgRamEnabled = (value & 1) != 0;
                    _swap = (value & 2) != 0;
                    Update();
                }
                break;
            case 0xB000: case 0xC000: case 0xD000: case 0xE000:
            {
                int i = ((addr >> 12) - 0xB) * 2 + (reg >> 1);
                if ((reg & 1) == 0) _chr[i] = (_chr[i] & 0x1F0) | (value & 0xF);
                else _chr[i] = (_chr[i] & 0x00F) | ((value & 0x1F) << 4);
                Update();
                break;
            }
            case 0xF000:
                if (!_isVrc4) break;
                switch (reg)
                {
                    case 0: _irq.Latch = (byte)((_irq.Latch & 0xF0) | (value & 0xF)); break;
                    case 1: _irq.Latch = (byte)((_irq.Latch & 0x0F) | (value << 4)); break;
                    case 2: _irq.WriteControl(value); break;
                    default: _irq.Acknowledge(); break;
                }
                break;
        }
    }

    void Update()
    {
        int prg0 = _prg0, prg1 = _prg1; // 5 bits on VRC2 as well (256KB: Ganbare Goemon Gaiden, 25.3)
        if (!_swap) { SetPrg8(0, prg0); SetPrg8(2, LastPrg8 - 1); }
        else { SetPrg8(0, LastPrg8 - 1); SetPrg8(2, prg0); }
        SetPrg8(1, prg1);
        SetPrg8(3, LastPrg8);
        for (int i = 0; i < 8; i++) SetChr1(i, _mapper == 22 ? _chr[i] >> 1 : _chr[i]);
    }
}

/// <summary>VRC6: mappers 24 (VRC6a) and 26 (VRC6b, A0/A1 swapped). Banking + IRQ + expansion audio (<see cref="Vrc6Audio"/>).</summary>
public sealed class MapperVrc6 : BankedMapper
{
    readonly Vrc6Audio _audio = new();
    readonly bool _swapLines;
    readonly VrcIrq _irq = new();
    readonly int[] _chr = new int[8];
    int _prg16, _prg8, _ctrl;

    public MapperVrc6(Nes nes, Cartridge cart) : base(nes, cart) { _swapLines = cart.MapperNumber == 26; Init(); }
    public override string Name => "VRC6";
    public override bool Irq => _irq.Pending;
    public override bool HasExpansionAudio => true;
    public override float ExpansionAudio => _audio.Output;
    public override void CpuCycle() { _irq.Clock(); _audio.Clock(); }
    public override void Reset(bool hard) { if (hard) Init(); }

    void Init()
    {
        _irq.Reset(); _audio.Reset(); Array.Clear(_chr); _prg16 = _prg8 = _ctrl = 0;
        PrgRamEnabled = false; PrgRamWritable = true;
        Update();
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        int reg = addr & 3;
        if (_swapLines) reg = ((reg & 1) << 1) | (reg >> 1);
        switch (addr & 0xF000)
        {
            case 0x9000: case 0xA000: _audio.Write((addr >> 12) - 9, reg, value); break;
            case 0x8000: _prg16 = value & 0xF; break;
            case 0xC000: _prg8 = value & 0x1F; break;
            case 0xB000:
                if (reg == 3) { _ctrl = value; PrgRamEnabled = (value & 0x80) != 0; }
                else _audio.Write(2, reg, value);
                break;
            case 0xD000: _chr[reg] = value; break;
            case 0xE000: _chr[4 + reg] = value; break;
            case 0xF000:
                switch (reg)
                {
                    case 0: _irq.Latch = value; break;
                    case 1: _irq.WriteControl(value); break;
                    case 2: _irq.Acknowledge(); break;
                }
                break;
        }
        Update();
    }

    void Update()
    {
        SetPrg16(0, _prg16); SetPrg8(2, _prg8); SetPrg8(3, LastPrg8);
        switch (_ctrl & 3)
        {
            case 0: for (int i = 0; i < 8; i++) SetChr1(i, _chr[i]); break;
            case 1: for (int i = 0; i < 4; i++) SetChr2(i * 2, _chr[i] >> 1); break;
            default:
                for (int i = 0; i < 4; i++) SetChr1(i, _chr[i]);
                SetChr2(4, _chr[4] >> 1); SetChr2(6, _chr[5] >> 1);
                break;
        }
        if (!FourScreen)
            Mirroring = ((_ctrl >> 2) & 3) switch { 0 => MirrorMode.Vertical, 1 => MirrorMode.Horizontal, 2 => MirrorMode.SingleScreenA, _ => MirrorMode.SingleScreenB };
    }
}

/// <summary>VRC7 (mapper 85): banking + IRQ + FM audio (<see cref="Vrc7Audio"/>).</summary>
public sealed class MapperVrc7 : BankedMapper
{
    readonly Vrc7Audio _audio = new();
    readonly VrcIrq _irq = new();
    readonly int[] _chr = new int[8];
    readonly int[] _prg = new int[3];

    public MapperVrc7(Nes nes, Cartridge cart) : base(nes, cart) { Init(); }
    public override string Name => "VRC7";
    public override bool Irq => _irq.Pending;
    public override bool HasExpansionAudio => true;
    public override float ExpansionAudio => _audio.Output;
    public override void CpuCycle() { _irq.Clock(); _audio.Clock(); }
    public override void Reset(bool hard) { if (hard) Init(); }

    void Init()
    {
        _irq.Reset(); _audio.Reset(); Array.Clear(_chr); Array.Clear(_prg);
        PrgRamEnabled = false; PrgRamWritable = true;
        Update();
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        int reg = (addr & 0x18) != 0 ? 1 : 0; // A3 (VRC7b) or A4 (VRC7a)
        switch (addr & 0xF000)
        {
            case 0x8000: _prg[reg] = value & 0x3F; break;
            case 0x9000:
                if (reg == 0) _prg[2] = value & 0x3F;
                else if ((addr & 0x20) != 0) _audio.WriteData(value); // $9030 / $9028
                else _audio.WriteAddress(value);                      // $9010 / $9008
                break;
            case 0xA000: case 0xB000: case 0xC000: case 0xD000:
                _chr[((addr >> 12) - 0xA) * 2 + reg] = value; break;
            case 0xE000:
                if (reg == 0)
                {
                    if (!FourScreen)
                        Mirroring = (value & 3) switch { 0 => MirrorMode.Vertical, 1 => MirrorMode.Horizontal, 2 => MirrorMode.SingleScreenA, _ => MirrorMode.SingleScreenB };
                    PrgRamEnabled = (value & 0x80) != 0;
                }
                else _irq.Latch = value;
                break;
            case 0xF000:
                if (reg == 0) _irq.WriteControl(value); else _irq.Acknowledge();
                break;
        }
        Update();
    }

    void Update()
    {
        SetPrg8(0, _prg[0]); SetPrg8(1, _prg[1]); SetPrg8(2, _prg[2]); SetPrg8(3, LastPrg8);
        for (int i = 0; i < 8; i++) SetChr1(i, _chr[i]);
    }
}

/// <summary>VRC1 (mapper 75).</summary>
public sealed class MapperVrc1 : BankedMapper
{
    readonly int[] _prg = new int[3];
    int _chr0, _chr1, _hi;

    public MapperVrc1(Nes nes, Cartridge cart) : base(nes, cart) { Update(); }
    public override string Name => "VRC1";

    protected override void WriteReg(ushort addr, byte value)
    {
        switch (addr & 0xF000)
        {
            case 0x8000: _prg[0] = value & 0xF; break;
            case 0xA000: _prg[1] = value & 0xF; break;
            case 0xC000: _prg[2] = value & 0xF; break;
            case 0x9000:
                if (!FourScreen) Mirroring = (value & 1) != 0 ? MirrorMode.Horizontal : MirrorMode.Vertical;
                _hi = (value >> 1) & 3;
                break;
            case 0xE000: _chr0 = value & 0xF; break;
            case 0xF000: _chr1 = value & 0xF; break;
        }
        Update();
    }

    void Update()
    {
        SetPrg8(0, _prg[0]); SetPrg8(1, _prg[1]); SetPrg8(2, _prg[2]); SetPrg8(3, LastPrg8);
        SetChr4(0, _chr0 | ((_hi & 1) << 4));
        SetChr4(4, _chr1 | ((_hi & 2) << 3));
    }
}

/// <summary>VRC3 (mapper 73): 16KB PRG, CHR-RAM, 16-bit CPU-cycle IRQ counter.</summary>
public sealed class MapperVrc3 : BankedMapper
{
    int _latch, _counter;
    bool _enabled, _enableAfterAck, _mode8, _pending;

    public MapperVrc3(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg16(0, 0); SetPrg16(2, Prg8Count / 2 - 1); SetChr8(0); }
    public override string Name => "VRC3";
    public override bool Irq => _pending;

    public override void CpuCycle()
    {
        if (!_enabled) return;
        if (_mode8)
        {
            if ((_counter & 0xFF) == 0xFF) { _counter = (_counter & 0xFF00) | (_latch & 0xFF); _pending = true; }
            else _counter++;
        }
        else
        {
            if (_counter == 0xFFFF) { _counter = _latch; _pending = true; }
            else _counter++;
        }
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        switch (addr & 0xF000)
        {
            case 0x8000: _latch = (_latch & 0xFFF0) | (value & 0xF); break;
            case 0x9000: _latch = (_latch & 0xFF0F) | ((value & 0xF) << 4); break;
            case 0xA000: _latch = (_latch & 0xF0FF) | ((value & 0xF) << 8); break;
            case 0xB000: _latch = (_latch & 0x0FFF) | ((value & 0xF) << 12); break;
            case 0xC000:
                _enableAfterAck = (value & 1) != 0;
                _enabled = (value & 2) != 0;
                _mode8 = (value & 4) != 0;
                _pending = false;
                if (_enabled) _counter = _latch;
                break;
            case 0xD000: _pending = false; _enabled = _enableAfterAck; break;
            case 0xF000: SetPrg16(0, value & 7); break;
        }
    }
}
