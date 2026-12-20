namespace SnesCore;

/// <summary>
/// The Capcom Cx4 (a Hitachi HG51B169; Mega Man X2 and X3): a 24-bit processor that runs a program from the game ROM (the
/// games' wireframe, sprite scaling and rotation routines), with 3 KiB of data RAM, a DMA from cartridge ROM and a 3 KiB data
/// ROM of tables inside the chip. The instruction set follows fullsnes ("Capcom CX4 - Opcodes", "I/O Ports"); where fullsnes
/// leaves a detail open it was settled from the operation's name and what the games need (docs/cleanroom/SNESCHIPS.md). The
/// internal data ROM (reciprocals, square roots, sines, arcsines, tangents, cosines) is rebuilt from the formulas fullsnes
/// gives, not copied (<see cref="DataRom"/>). Programs run to their stop instruction when they are started (the chip's timing
/// is not documented; the games wait for the busy flag, which is then already clear).
/// </summary>
public sealed class SnesCx4 : SnesCoprocessor
{
    /// <summary>Register numbers: 0000-0BFF the data RAM, 1F00-1FFF the I/O ports at 7F00-7FFF.</summary>
    const int IoBase = 0x1F00;

    readonly byte[] _ram = new byte[0xC00];
    /// <summary>The I/O ports 7F00-7FFF as last written (R0-R15 at 80-AF).</summary>
    readonly byte[] _io = new byte[0x100];

    // the processor
    int _a, _mh, _ml, _extData, _romData, _ramData, _extPtr, _ramPtr;
    /// <summary>The program page register (the target page of far jumps and calls).</summary>
    int _p;
    /// <summary>Program counter: the page (256 words) and the word in it.</summary>
    int _page, _pc;
    bool _n, _z, _c, _v;
    readonly int[] _stack = new int[8];
    int _sp;

    [NesCore.NonState] readonly SnesCartridge _cart;
    /// <summary>Diagnostics: called with each executed instruction (page, pc, opcode) when set.</summary>
    [NesCore.NonState] public Action<int, int, int>? Trace;

    /// <summary>The longest program run, in instructions; a program that runs away stops there (no game program comes near).</summary>
    const int MaxSteps = 4_000_000;

    /// <summary>A Cx4 on <paramref name="cart"/> (the chip reads its program and DMA data from the cartridge ROM).</summary>
    public SnesCx4(SnesCartridge cart) => _cart = cart;

    /// <inheritdoc/>
    public override void Reset()
    {
        Array.Clear(_io);
        _a = _mh = _ml = _extData = _romData = _ramData = _extPtr = _ramPtr = _p = _page = _pc = _sp = 0;
        _n = _z = _c = _v = false;
        Array.Clear(_stack);
    }

    /// <inheritdoc/>
    public override byte Read(int register, byte openBus)
    {
        if (register < _ram.Length) return _ram[register];
        if (register < IoBase) return openBus;
        int r = register - IoBase;
        if (r == 0x5E) return 0; // status: bit 6 busy; programs finish when they are started
        return _io[r];
    }

    /// <inheritdoc/>
    public override void Write(int register, byte value)
    {
        if (register < _ram.Length) { _ram[register] = value; return; }
        if (register < IoBase) return;
        int r = register - IoBase;
        _io[r] = value;
        switch (r)
        {
            case 0x47: Dma(); break;
            case 0x4F:
                _page = _io[0x4D] | _io[0x4E] << 8;
                _pc = value;
                Run();
                break;
        }
    }

    /// <summary>R0-R15 as the I/O ports hold them (7F80 + 3n, little-endian).</summary>
    int GetR(int n) => _io[0x80 + n * 3] | _io[0x81 + n * 3] << 8 | _io[0x82 + n * 3] << 16;

    void SetR(int n, int v)
    {
        _io[0x80 + n * 3] = (byte)v;
        _io[0x81 + n * 3] = (byte)(v >> 8);
        _io[0x82 + n * 3] = (byte)(v >> 16);
    }

    /// <summary>A byte of the S-CPU's address space as the chip sees it on the cartridge bus (the cartridge ROM).</summary>
    byte Bus(int address) => _cart.Read((uint)(address & 0xFFFFFF), 0);

    /// <summary>7F47 write: copies the DMA length from the cartridge (7F40-7F42, a LoROM address) into the data RAM (7F45-7F46,
    /// 6000h = the first byte).</summary>
    void Dma()
    {
        int src = _io[0x40] | _io[0x41] << 8 | _io[0x42] << 16;
        int len = _io[0x43] | _io[0x44] << 8;
        int dst = (_io[0x45] | _io[0x46] << 8) - 0x6000;
        for (int i = 0; i < len; i++)
        {
            int d = (dst + i) & 0xFFFF;
            if (d < _ram.Length) _ram[d] = Bus(src + i);
        }
    }

    // ---------------------------------------------------------------- the processor

    /// <summary>The program word at page:pc: base (7F49-7F4B) + (page * 256 + pc) * 2.</summary>
    int Fetch()
    {
        int baseAddr = _io[0x49] | _io[0x4A] << 8 | _io[0x4B] << 16;
        int addr = LoRomAdd(baseAddr, (_page * 256 + _pc) * 2);
        return Bus(addr) | Bus(LoRomAdd(addr, 1)) << 8;
    }

    /// <summary>A LoROM address plus a byte offset (counting through the 32 KiB ROM halves of the banks).</summary>
    static int LoRomAdd(int address, int offset)
    {
        int linear = ((address >> 16) & 0x7F) * 0x8000 + (address & 0x7FFF) + offset;
        return (linear / 0x8000 & 0x7F) << 16 | 0x8000 | (linear & 0x7FFF);
    }

    void Run()
    {
        _sp = 0;
        for (int steps = 0; steps < MaxSteps; steps++)
        {
            int op = Fetch();
            Trace?.Invoke(_page, _pc, op);
            if (++_pc > 0xFF) { _pc = 0; _page = (_page + 1) & 0xFFFF; }
            if (!Step(op)) return;
        }
    }

    const int Mask = 0xFFFFFF;

    static int Sign24(int v) => (v & 0x800000) != 0 ? v | ~Mask : v & Mask;

    /// <summary>The operand register or constant selected by the low byte.</summary>
    int Operand(int sel)
    {
        switch (sel)
        {
            case 0x00: return _a;
            case 0x01: return _mh;
            case 0x02: return _ml;
            case 0x03: return _extData;
            case 0x08: return _romData;
            case 0x0C: return _ramData;
            case 0x13: return _extPtr;
            case 0x1C: return _ramPtr;
            case 0x2E: return Bus(_extPtr);
            case 0x50: return 0x000000;
            case 0x51: return 0xFFFFFF;
            case 0x52: return 0x00FF00;
            case 0x53: return 0xFF0000;
            case 0x54: return 0x00FFFF;
            case 0x55: return 0xFFFF00;
            case 0x56: return 0x800000;
            case 0x57: return 0x7FFFFF;
            case 0x58: return 0x008000;
            case 0x59: return 0x007FFF;
            case 0x5A: return 0xFF7FFF;
            case 0x5B: return 0xFFFF7F;
            case 0x5C: return 0x010000;
            case 0x5D: return 0xFEFFFF;
            case 0x5E: return 0x000100;
            case 0x5F: return 0x00FEFF;
            default:
                if (sel is >= 0x60 and <= 0x6F) return GetR(sel & 0x0F);
                return 0;
        }
    }

    void SetOperand(int sel, int v)
    {
        v &= Mask;
        switch (sel)
        {
            case 0x00: _a = v; break;
            case 0x01: _mh = v; break;
            case 0x02: _ml = v; break;
            case 0x03: _extData = v; break;
            case 0x08: _romData = v; break;
            case 0x0C: _ramData = v; break;
            case 0x13: _extPtr = v; break;
            case 0x1C: _ramPtr = v; break;
            default:
                if (sel is >= 0x60 and <= 0x6F) SetR(sel & 0x0F, v);
                break;
        }
    }

    /// <summary>A shifted as the "ss" bits select: A, A*2, A*100h, A*10000h (24 bits).</summary>
    int ShiftedA(int ss) => ss switch { 0 => _a, 1 => (_a << 1) & Mask, 2 => (_a << 8) & Mask, _ => (_a << 16) & Mask };

    void SetNz(int v)
    {
        _n = (v & 0x800000) != 0;
        _z = (v & Mask) == 0;
    }

    /// <summary>x - y with the flags (carry set when there is no borrow, fullsnes "CX4 CPU Misc").</summary>
    int Subtract(int x, int y)
    {
        int r = x - y;
        _c = r >= 0;
        _v = ((x ^ y) & (x ^ r) & 0x800000) != 0;
        SetNz(r);
        return r & Mask;
    }

    int Add(int x, int y)
    {
        int r = x + y;
        _c = r > Mask;
        _v = (~(x ^ y) & (x ^ r) & 0x800000) != 0;
        SetNz(r);
        return r & Mask;
    }

    int RamByte(int address)
    {
        address &= 0xFFF;
        return address < _ram.Length ? _ram[address] : 0;
    }

    void Jump(int op, bool taken, bool call)
    {
        if (!taken) return;
        if (call)
        {
            if (_sp < _stack.Length) _stack[_sp++] = _page << 8 | _pc;
            else { Array.Copy(_stack, 1, _stack, 0, _stack.Length - 1); _stack[^1] = _page << 8 | _pc; }
        }
        if ((op & 0x0200) != 0) _page = _p;
        _pc = op & 0xFF;
    }

    /// <summary>Runs one instruction; false when it was the stop instruction.</summary>
    bool Step(int op)
    {
        int sel = op & 0xFF, nn = op >> 8 & 3;
        switch (op >> 10)
        {
            case 0x00: break;                                            // nop
            case 0x02: Jump(op, true, false); break;                     // jmp
            case 0x03: Jump(op, _z, false); break;                       // jz
            case 0x04: Jump(op, _c, false); break;                       // jc
            case 0x05: Jump(op, _n, false); break;                       // js
            case 0x07: break;                                            // finish the external read (ext_dta is read at once)
            case 0x09:                                                   // skip the next instruction when a flag is as bit 0 says
            {
                bool flag = nn switch { 0 => _v, 1 => _c, 2 => _z, _ => _n };
                if (flag == ((op & 1) != 0) && ++_pc > 0xFF) { _pc = 0; _page = (_page + 1) & 0xFFFF; }
                break;
            }
            case 0x0A: Jump(op, true, true); break;                      // call
            case 0x0B: Jump(op, _z, true); break;                        // callz
            case 0x0C: Jump(op, _c, true); break;                        // callc
            case 0x0D: Jump(op, _n, true); break;                        // calls
            case 0x0F:                                                   // ret
                if (_sp > 0) { int t = _stack[--_sp]; _page = t >> 8; _pc = t & 0xFF; }
                break;
            case 0x10: _extPtr = (_extPtr + 1) & Mask; break;             // inc ext_ptr
            case 0x12: Subtract(Operand(sel), ShiftedA(nn)); break;       // cmp op, A
            case 0x13: Subtract(sel, ShiftedA(nn)); break;                // cmp imm, A
            case 0x14: Subtract(ShiftedA(nn), Operand(sel)); break;       // cmp A, op
            case 0x15: Subtract(ShiftedA(nn), sel); break;                // cmp A, imm
            case 0x16:                                                   // sign-extend A from 8 or 16 bits
                if (nn == 1) _a = Sign24((sbyte)_a) & Mask;
                else if (nn == 2) _a = Sign24((short)_a) & Mask;
                SetNz(_a);
                break;
            case 0x18: Move(nn, Operand(sel)); break;                    // mov A / ext_dta / ram_ptr / P, op
            case 0x19: Move(nn, sel); break;                             // mov ..., imm
            case 0x1A: SetByte(ref _ramData, nn, RamByte(Operand(sel))); break;        // movb ram_dta.byte, ram[op]
            case 0x1B: SetByte(ref _ramData, nn, RamByte(_ramPtr + sel)); break;       // movb ram_dta.byte, ram[ram_ptr + imm]
            case 0x1C: _romData = DataRom[Operand(sel) & 0x3FF]; break;  // mov rom_dta, data ROM[op]
            case 0x1E:                                                   // mov P.lsb / P.msb, op
            case 0x1F:
            {
                int v = (op >> 10) == 0x1E ? Operand(sel) : sel;
                _p = (op & 0x100) == 0 ? (_p & 0xFF00) | (v & 0xFF) : (_p & 0x00FF) | (v & 0xFF) << 8;
                break;
            }
            case 0x20: _a = Add(ShiftedA(nn), Operand(sel)); break;
            case 0x21: _a = Add(ShiftedA(nn), sel); break;
            case 0x22: _a = Subtract(Operand(sel), ShiftedA(nn)); break;
            case 0x23: _a = Subtract(sel, ShiftedA(nn)); break;
            case 0x24: _a = Subtract(ShiftedA(nn), Operand(sel)); break;
            case 0x25: _a = Subtract(ShiftedA(nn), sel); break;
            case 0x26: Multiply(Operand(sel)); break;
            case 0x27: Multiply(sel); break;
            case 0x28: _a = Logic(~(ShiftedA(nn) ^ Operand(sel))); break; // xnor
            case 0x29: _a = Logic(~(ShiftedA(nn) ^ sel)); break;
            case 0x2A: _a = Logic(ShiftedA(nn) ^ Operand(sel)); break;
            case 0x2B: _a = Logic(ShiftedA(nn) ^ sel); break;
            case 0x2C: _a = Logic(ShiftedA(nn) & Operand(sel)); break;
            case 0x2D: _a = Logic(ShiftedA(nn) & sel); break;
            case 0x2E: _a = Logic(ShiftedA(nn) | Operand(sel)); break;
            case 0x2F: _a = Logic(ShiftedA(nn) | sel); break;
            case 0x30: _a = Logic(Shr(Operand(sel))); break;
            case 0x31: _a = Logic(Shr(sel)); break;
            case 0x32: _a = Logic(Sar(Operand(sel))); break;
            case 0x33: _a = Logic(Sar(sel)); break;
            case 0x34: _a = Logic(Ror(Operand(sel))); break;
            case 0x35: _a = Logic(Ror(sel)); break;
            case 0x36: _a = Logic(Shl(Operand(sel))); break;
            case 0x37: _a = Logic(Shl(sel)); break;
            case 0x38: SetOperand(sel, _a); break;                       // mov op, A
            case 0x3A: RamWrite(Operand(sel), nn); break;                 // movb ram[op], ram_dta.byte
            case 0x3B: RamWrite(_ramPtr + sel, nn); break;                // movb ram[ram_ptr + imm], ram_dta.byte
            case 0x3C:                                                   // xchg op, A
            {
                int t = Operand(sel);
                SetOperand(sel, _a);
                _a = t & Mask;
                break;
            }
            case 0x3F: return false;                                     // stop
            default: break;                                              // not used by the games' programs
        }
        return true;
    }

    void Move(int nn, int v)
    {
        v &= Mask;
        switch (nn)
        {
            case 0: _a = v; break;
            case 1: _extData = v; break;
            case 2: _ramPtr = v; break;
            default: _p = v & 0xFFFF; break;
        }
    }

    static void SetByte(ref int reg, int which, int b)
    {
        if (which > 2) return;
        int shift = which * 8;
        reg = (reg & ~(0xFF << shift) | (b & 0xFF) << shift) & Mask;
    }

    void RamWrite(int address, int which)
    {
        address &= 0xFFF;
        if (address < _ram.Length && which <= 2) _ram[address] = (byte)(_ramData >> (which * 8));
    }

    int Logic(int v)
    {
        v &= Mask;
        SetNz(v);
        return v;
    }

    int Shr(int n) => n >= 24 ? 0 : _a >> n;
    int Sar(int n) => (Sign24(_a) >> Math.Min(n, 23)) & Mask;
    int Shl(int n) => n >= 24 ? 0 : (_a << n) & Mask;

    int Ror(int n)
    {
        n %= 24;
        return n == 0 ? _a : ((_a >> n) | (_a << (24 - n))) & Mask;
    }

    /// <summary>Signed 24 x 24 multiply into MH:ML (48 bits).</summary>
    void Multiply(int v)
    {
        long r = (long)Sign24(_a) * Sign24(v & Mask);
        _ml = (int)(r & Mask);
        _mh = (int)((r >> 24) & Mask);
    }

    // ---------------------------------------------------------------- the data ROM

    /// <summary>The chip's 1024-entry table of 24-bit values, built from the formulas in fullsnes "CX4ROM": 800000h / N, 100000h *
    /// sqrt(N), and over a quarter turn in 128 steps 1000000h * sin, 800000h / 90° * asin(N / 128), 10000h * tan and 1000000h *
    /// cos (the first divide and the first cosine are capped at FFFFFFh). Built with + - * / only, so identical everywhere.</summary>
    static readonly int[] DataRom = BuildDataRom();

    /// <summary>The data ROM as built (diagnostics and tests).</summary>
    public static ReadOnlySpan<int> DataTable => DataRom;

    static int[] BuildDataRom()
    {
        var t = new int[1024];
        t[0] = 0xFFFFFF;
        for (int i = 1; i < 256; i++) t[i] = 0x800000 / i;
        for (int i = 0; i < 256; i++) t[0x100 + i] = (int)Math.Min(0xFFFFFF, ISqrt((long)i << 40));
        for (int i = 0; i < 128; i++)
        {
            double x = i * Math.PI / 256;
            double s = SinSeries(x), c = SinSeries(Math.PI / 2 - x);
            t[0x200 + i] = Fixed(s * 0x1000000);
            t[0x280 + i] = Fixed(Asin(i / 128.0) / (Math.PI / 2) * 0x800000);
            t[0x300 + i] = Fixed(s / c * 0x10000);
            t[0x380 + i] = Fixed(c * 0x1000000);
        }
        return t;
    }

    static int Fixed(double v) => v >= 0xFFFFFF ? 0xFFFFFF : (int)v;

    static long ISqrt(long n)
    {
        long x = 0;
        for (long bit = 1L << 62; bit != 0; bit >>= 2)
        {
            if (n >= x + bit) { n -= x + bit; x = (x >> 1) + bit; }
            else x >>= 1;
        }
        return x;
    }

    static double SinSeries(double x)
    {
        double term = x, sum = x;
        for (int k = 1; k < 16; k++) { term *= -x * x / ((2 * k) * (2 * k + 1)); sum += term; }
        return sum;
    }

    /// <summary>asin by Newton's method on <see cref="SinSeries"/>.</summary>
    static double Asin(double v)
    {
        double y = v;
        for (int k = 0; k < 60; k++)
        {
            double c = SinSeries(Math.PI / 2 - y);
            if (c <= 0) break;
            y -= (SinSeries(y) - v) / c;
        }
        return y;
    }
}
