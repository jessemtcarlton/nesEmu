namespace SnesCore;

/// <summary>
/// The Super FX (GSU-1 and GSU-2): the RISC coprocessor that runs a game's own program from the cartridge's ROM and RAM
/// (Star Fox, Yoshi's Island). This file holds the chip's registers, flags, caches, ROM and RAM access and clock; the
/// instruction set is in <c>SnesSuperFx.Ops.cs</c>, the Super NES side of its register window in <c>SnesSuperFx.Ports.cs</c>,
/// the pixel cache and PLOT in <c>SnesSuperFx.Pixels.cs</c>, and the cartridge bus (RON / RAN, the schedule) in
/// <c>SnesSuperFx.Bus.cs</c>. Written from the public documentation listed in docs/cleanroom/SNESCHIPS.md (fullsnes, the
/// "SNES Cart GSU-n" chapters); the clocks are the documented counts, and what is not documented is marked there.
/// Clocks are GSU clocks (10.7 MHz or 21.4 MHz, CLSR bit 0).
/// </summary>
public sealed partial class SnesSuperFx
{
    /// <summary>SFR bits (fullsnes "3030h SFR"). Z = bit 1, CY = bit 2, S = bit 3, OV = bit 4, GO = bit 5.</summary>
    public const ushort FlagZ = 1 << 1;
    /// <summary>Carry (no borrow for subtraction).</summary>
    public const ushort FlagCy = 1 << 2;
    /// <summary>Sign (bit 15 of a result; bit 7 for the byte operations that say so).</summary>
    public const ushort FlagS = 1 << 3;
    /// <summary>Signed overflow.</summary>
    public const ushort FlagOv = 1 << 4;
    /// <summary>GSU is running; cleared by STOP or by a write of 0 from the SNES.</summary>
    public const ushort FlagGo = 1 << 5;
    /// <summary>ROM[R14] is being read.</summary>
    public const ushort FlagR = 1 << 6;
    /// <summary>ALT1 prefix (3Dh or 3Fh) is pending for the next opcode.</summary>
    public const ushort FlagAlt1 = 1 << 8;
    /// <summary>ALT2 prefix (3Eh or 3Fh) is pending for the next opcode.</summary>
    public const ushort FlagAlt2 = 1 << 9;
    /// <summary>WITH prefix (2nh): the next 1nh / Bnh bytes are MOVE / MOVES.</summary>
    public const ushort FlagB = 1 << 12;
    /// <summary>Interrupt to the Super NES: set by STOP, read-cleared by the SNES.</summary>
    public const ushort FlagIrq = 1 << 15;

    readonly ushort[] _r = new ushort[16];
    ushort _sfr;
    byte _pbr, _romb, _cfgr, _clsr, _latch, _vcr;
    int _ramb;
    ushort _cbr;
    /// <summary>The source and destination registers chosen by the TO / WITH / FROM prefixes (R0 when none).</summary>
    int _sreg, _dreg;
    /// <summary>A jump (branch, JMP, LOOP or a write to R15) takes effect after the next opcode byte, which is still read
    /// from the address after the jump (fullsnes "Jump Notes").</summary>
    bool _jumpPending, _jumpIsLong;
    ushort _jumpTarget;
    byte _jumpBank;
    long _clock, _romReadyAt;
    /// <summary>The GSU clock at which the RAM write buffer's last write (a store's) has reached game RAM (SNES Development
    /// Manual book II 7.2.1, the "RAM buffering system"): until then a store, a load, a pixel cache row or RAMB waits.</summary>
    long _ramBusyUntil;
    /// <summary>The timing the loads and the pixel cache follow (see <see cref="SuperFxTiming"/>); set from
    /// <see cref="DefaultTiming"/> when the cartridge is inserted, and kept in the save state so a state replays as made.</summary>
    public SuperFxTiming Timing = DefaultTiming;
    /// <summary>The host's setting, taken by the next cartridge inserted.</summary>
    public static SuperFxTiming DefaultTiming { get; set; } = SuperFxTiming.Emulators;
    /// <summary>The ROM buffer: the byte at [ROMBR:R14] fetched when R14 last changed (fullsnes "ROM-Read-Data Cache").</summary>
    byte _romBuffer;
    /// <summary>The last RAM address used by a load or store (bank bit and address), for SBK.</summary>
    uint _lastRamAddr;
    /// <summary>The 512-byte code cache (also the RAM at PBR:0000-01FF) and whether each 16-byte line holds code.</summary>
    readonly byte[] _cache = new byte[512];
    readonly bool[] _cacheValid = new bool[32];
    [NesCore.NonState] byte[]? _rom;
    [NesCore.NonState] byte[]? _ram;

    /// <summary>A chip with its version code register (VCR at 303Bh: 4 on the GSU-2 boards, see fullsnes).</summary>
    public SnesSuperFx(byte version)
    {
        _vcr = version;
        Reset();
    }

    /// <summary>The GSU clock count so far.</summary>
    public long Clock => _clock;

    /// <summary>GO is set: the chip runs its program.</summary>
    public bool Running => (_sfr & FlagGo) != 0;

    /// <summary>The IRQ line to the Super NES is raised (set by STOP, cleared when the SNES reads SFR).</summary>
    public bool IrqRaised => (_sfr & FlagIrq) != 0;

    /// <summary>Register <paramref name="n"/> (R0-R15).</summary>
    public ushort GetRegister(int n) => _r[n & 15];

    /// <summary>The status register (SFR).</summary>
    public ushort Sfr => _sfr;

    /// <summary>The program bank (PBR).</summary>
    public byte ProgramBank => _pbr;

    /// <summary>The cartridge's ROM (read-only; banks 00-5Fh, LoROM mapping below 40h, HiROM above). Null or empty reads as open bus.</summary>
    public void Attach(byte[]? rom, byte[]? ram)
    {
        _rom = rom;
        _ram = ram;
    }

    /// <summary>Power-on state (and the console's reset line): registers and flags zero, the cache empty, GO clear.</summary>
    public override void Reset()
    {
        _masterSynced = _masterOwed = 0;
        Array.Clear(_r);
        _sfr = 0;
        _pbr = 0; _romb = 0; _ramb = 0; _cfgr = 0; _clsr = 0; _latch = 0;
        _cbr = 0;
        _sreg = _dreg = 0;
        _jumpPending = _jumpIsLong = false;
        _jumpTarget = 0; _jumpBank = 0;
        _clock = 0; _romReadyAt = 0; _ramBusyUntil = 0; _romBuffer = 0; _lastRamAddr = 0;
        Array.Clear(_cache);
        Array.Clear(_cacheValid);
        _colr = _por = _scbr = _scmr = _bramr = 0;
        Array.Clear(_pix);
        _pixFlags = 0; _pixX = _pixY = 0; _pixBusyUntil = 0;
        _jumpApplied = false;
    }

    /// <summary>Runs the program for at least <paramref name="clocks"/> GSU clocks, or until GO is cleared (an instruction is
    /// never split, so the run can end a few clocks late); returns the clocks that passed. A GSU that needs a bus the Super NES
    /// holds waits out the rest of the run (SnesSuperFx.Bus.cs).</summary>
    public long Run(long clocks)
    {
        long start = _clock, end = _clock + clocks;
        // SCMR only changes between runs (a Super NES write), so the bus check is needed only when a bus is the Super NES's
        bool owned = RomOwned && RamOwned;
        while (Running && _clock < end)
        {
            if (!owned && BusBlocked())
            {
                _clock = end;
                break;
            }
            Step();
        }
        return _clock - start;
    }

    /// <summary>Runs the chip up to the console's master clock <paramref name="master"/>: one GSU clock per master clock at
    /// 21.4 MHz, one per two at 10.7 MHz, the remainder carried to the next call. A stopped chip owes nothing.</summary>
    internal void RunTo(long master)
    {
        long delta = master - _masterSynced;
        _masterSynced = master;
        if (!Running)
        {
            _masterOwed = 0;
            return;
        }
        if (delta > 0) _masterOwed += delta;
        int shift = FastClock ? 0 : 1;
        long clocks = _masterOwed >> shift;
        if (clocks > 0) _masterOwed -= Run(clocks) << shift;
    }

    /// <summary>Diagnostics: called before every opcode byte is fetched when set (PBR, R15).</summary>
    [NesCore.NonState] public Action<int, int>? StepHook;

    /// <summary>The Lua hook (NesCore.Scripting): opcodes at PBR:R15 and the data loads and stores in RAM (70:0000-71:FFFF).</summary>
    [NesCore.NonState] internal NesCore.Scripting.ScriptCpuHook? Script;

    void Step()
    {
        StepHook?.Invoke(_pbr, _r[15]);
        if (Debug != null && !PrefixPending) Debug.Exec((long)_pbr << 16 | _r[15]); // the processor debugger (SnesSuperFx.Debug.cs)
        Script?.Exec((long)_pbr << 16 | _r[15]);
        int op = NextByte();
        if (op >= 0x05 && op <= 0x0F)
        {
            // Bxx: the prefixes stay pending for the instruction after the branch (fullsnes "GSU Prefix Opcodes").
            Branch(op);
            return;
        }
        if (op >= 0x10 && op <= 0x1F && !Flag(FlagB)) { _dreg = op & 15; Spend(1); return; } // TO Rn
        if (op >= 0x20 && op <= 0x2F) { _sreg = _dreg = op & 15; _sfr |= FlagB; Spend(1); return; } // WITH Rn
        if (op >= 0xB0 && op <= 0xBF && !Flag(FlagB)) { _sreg = op & 15; Spend(1); return; } // FROM Rn
        if (op is 0x3D or 0x3E or 0x3F)
        {
            _sfr |= op switch { 0x3D => FlagAlt1, 0x3E => FlagAlt2, _ => (ushort)(FlagAlt1 | FlagAlt2) };
            Spend(1);
            return;
        }
        Execute(op);
        // every other opcode resets the prefixes, including the jumps (fullsnes "GSU Prefix Opcodes")
        _sfr &= unchecked((ushort)~(FlagAlt1 | FlagAlt2 | FlagB));
        _sreg = _dreg = 0;
    }

    void Branch(int op)
    {
        int offset = (sbyte)NextByte();
        ushort after = _r[15];
        bool taken = op switch
        {
            0x05 => true,
            0x06 => Flag(FlagS) == Flag(FlagOv),
            0x07 => Flag(FlagS) != Flag(FlagOv),
            0x08 => !Flag(FlagZ),
            0x09 => Flag(FlagZ),
            0x0A => !Flag(FlagS),
            0x0B => Flag(FlagS),
            0x0C => !Flag(FlagCy),
            0x0D => Flag(FlagCy),
            0x0E => !Flag(FlagOv),
            _ => Flag(FlagOv),
        };
        Spend(2);
        if (taken) JumpTo((ushort)(after + offset), false, 0);
    }

    /// <summary>Reads the next code byte at R15 and moves R15 on. The byte after a pending jump is read from the old address
    /// and the jump is applied to R15 at once, so the operands of a multi-byte opcode come from the jump target.</summary>
    byte NextByte()
    {
        ushort pc = _r[15];
        byte v = CodeByte(pc);
        _jumpApplied = _jumpPending;
        if (_jumpPending) ApplyJump();
        else _r[15] = (ushort)(pc + 1);
        return v;
    }

    /// <summary>The last code byte read was a jump's delay byte (the jump was applied as it was read): STOP's R15 rule.</summary>
    bool _jumpApplied;

    void JumpTo(ushort target, bool isLong, byte bank)
    {
        _jumpPending = true;
        _jumpTarget = target;
        _jumpIsLong = isLong;
        _jumpBank = bank;
    }

    void ApplyJump()
    {
        _jumpPending = false;
        _r[15] = _jumpTarget;
        if (!_jumpIsLong) return;
        // LJMP: the bank and the code cache base change with the jump (fullsnes "CACHE", "LJMP")
        _pbr = _jumpBank;
        _cbr = (ushort)(_jumpTarget & 0xFFF0);
        InvalidateCache();
    }

    /// <summary>A code byte at <paramref name="pc"/> of PBR: from the code cache when <paramref name="pc"/> is in the 512 bytes at
    /// CBR, else from ROM / RAM (uncached, slower). A miss in the cache loads its whole 16-byte line. The cache has no bank: a
    /// change of PBR keeps the lines (fullsnes "Code-Cache Loading Notes": one must clear the cache by writing GO = 0 when PBR
    /// changed), and with CBR = 0 the lines the Super NES wrote at 3100-32FF are the code at PBR:0000-01FF. A byte from ROM or
    /// RAM costs <see cref="UncachedExtra"/> clocks on top of the opcode's own (cache) figure, and waits for the bus it needs
    /// (the ROM buffer's load, the RAM write buffer); a line load costs that for each of its 16 bytes, since the hardware loads
    /// the whole line as the code runs through it, and after a jump the rest of the line and the bytes before the target
    /// (fullsnes "Code-Cache Loading Notes"), charged at the miss.</summary>
    byte CodeByte(ushort pc)
    {
        if ((ushort)(pc - _cbr) < 0x200)
        {
            int line = (pc >> 4) & 31;
            if (!_cacheValid[line])
            {
                CodeBusWait();
                _clock += 16 * UncachedExtra;
                ushort start = (ushort)(pc & 0xFFF0);
                for (int k = 0; k < 16; k++)
                {
                    ushort a = (ushort)(start + k);
                    _cache[a & 0x1FF] = CodeMemory(_pbr, a);
                }
                _cacheValid[line] = true;
            }
            return _cache[pc & 0x1FF];
        }
        CodeBusWait();
        _clock += UncachedExtra;
        return CodeMemory(_pbr, pc);
    }

    /// <summary>The clocks an opcode byte read from ROM or RAM costs more than one from the cache: the book II instruction pages
    /// give 3 clocks from ROM or RAM against 1 from the cache at 10.7 MHz (the chip of that manual); at 21.4 MHz the byte is taken
    /// to cost the documented ROM read, 5 clocks (book II 7.1.1; fullsnes "Uncached ROM/RAM-Read-Timings" asks whether it is 3
    /// at both clocks; unverified).</summary>
    long UncachedExtra => FastClock ? 4 : 2;

    /// <summary>An opcode fetch from ROM waits for the ROM buffer's load, one from RAM for the RAM write buffer (book II 7.1.2 and
    /// 7.2.2).</summary>
    void CodeBusWait()
    {
        if (_pbr < 0x60) { if (_clock < _romReadyAt) _clock = _romReadyAt; }
        else RamWait();
    }

    /// <summary>Waits until game RAM is free: the RAM write buffer's last store and the pixel cache's last row have been written
    /// (book II 7.2.1: a store "will wait until the data are written to game pak RAM"; fullsnes "Other Caches" asks whether loads
    /// wait too, taken as yes here, unverified).</summary>
    void RamWait()
    {
        long free = Math.Max(_ramBusyUntil, _pixBusyUntil);
        if (_clock < free) _clock = free;
    }

    /// <summary>The clocks of a load from game RAM without the prefix byte: at 10.7 MHz the book II page's figure
    /// (<paramref name="slow"/>, prefix taken off), at 21.4 MHz the opcode's bytes plus the RAM read, 10 clocks for a word and 5 for
    /// a byte (fullsnes's "RAM-word 6/10" and "byte 3/5" guess; book II 7.3 example 5 gives LM 14 clocks at 21.4 MHz, which this
    /// matches; the byte figure and LDW / LMS at 21.4 MHz are unverified). With <see cref="SuperFxTiming.Emulators"/> a load
    /// costs its opcode bytes only, at either clock (the references' LDW 1.1, LM 4.1 clocks with the prefix).</summary>
    long LoadClocks(int slow, int bytes, bool word) =>
        Timing == SuperFxTiming.Emulators ? bytes : FastClock ? bytes + (word ? 10 : 5) : slow;

    /// <summary>The clocks the RAM write buffer needs for a store: a word 10 at 21.4 MHz (book II 7.2.1 examples 3 and 4: a second
    /// STW right after a first takes 10 clocks, one 3 clocks later 7) and 6 at 10.7 MHz (the instruction pages' "1-6" for STW,
    /// "4-9" for SM); a byte the ROM read figure, 5 or 3 (fullsnes's guess; unverified).</summary>
    long WriteClocks(bool word) => word ? (FastClock ? 10 : 6) : (FastClock ? 5 : 3);

    void InvalidateCache() => Array.Clear(_cacheValid);

    /// <summary>A byte of the chip's address space (ROM in banks 00-5F, RAM in 70-71) without side effects.</summary>
    public byte PeekCode(long address) => CodeMemory((byte)(address >> 16), (ushort)address);

    byte CodeMemory(byte bank, ushort addr)
    {
        if (bank < 0x60) return RomByte(bank, addr);
        if (bank is 0x70 or 0x71) return RamByte(bank & 1, addr);
        return 0xFF;
    }

    /// <summary>A byte of the cartridge ROM at bank 00-5Fh: LoROM mapping in 00-3F (the 0000-7FFF half mirrors 8000-FFFF),
    /// HiROM in 40-5F; the image wraps when it is smaller than the addressed space.</summary>
    byte RomByte(int bank, ushort addr)
    {
        byte[]? rom = _rom;
        if (rom is null || rom.Length == 0 || bank >= 0x60) return 0xFF;
        long linear = bank < 0x40 ? bank * 0x8000L + (addr & 0x7FFF) : (bank - 0x40) * 0x10000L + addr;
        return rom[linear % rom.Length];
    }

    /// <summary>A byte of the cartridge RAM: bank 70h (bank = 0) or 71h (bank = 1).</summary>
    byte RamByte(int bank, ushort addr)
    {
        byte[]? ram = _ram;
        if (ram is null || ram.Length == 0) return 0xFF;
        return ram[(bank * 0x10000L + addr) % ram.Length];
    }

    void RamWrite(int bank, ushort addr, byte value)
    {
        byte[]? ram = _ram;
        if (ram is null || ram.Length == 0) return;
        ram[(bank * 0x10000L + addr) % ram.Length] = value;
    }

    /// <summary>A word load from RAM. A word at an odd address reads the aligned word with its bytes swapped (fullsnes "GSU
    /// MOV Opcodes").</summary>
    ushort LoadWord(int bank, ushort a)
    {
        RamWait();
        ushort e = (ushort)(a & ~1);
        byte b0 = RamByte(bank, e), b1 = RamByte(bank, (ushort)(e + 1));
        _lastRamAddr = (uint)(bank << 16 | a);
        ushort v = (a & 1) == 0 ? (ushort)(b0 | b1 << 8) : (ushort)(b1 | b0 << 8);
        if (Debug is { WatchesAccess: true } d) d.Access(0x700000 | bank << 16 | a, v, false, 2);
        if (Script is { Access: true } s) v = (ushort)s.Read(0x700000 | bank << 16 | a, v, 2);
        return v;
    }

    /// <summary>A word store through the RAM write buffer: it waits for the buffer's last write, and the opcode goes on while this
    /// one is written (<see cref="WriteClocks"/>).</summary>
    void StoreWord(int bank, ushort a, ushort value)
    {
        RamWait();
        _ramBusyUntil = _clock + WriteClocks(true);
        ushort e = (ushort)(a & ~1);
        _lastRamAddr = (uint)(bank << 16 | a);
        if (Debug is { WatchesAccess: true } d) d.Access(0x700000 | bank << 16 | a, value, true, 2);
        if (Script is { Access: true } s) s.Write(0x700000 | bank << 16 | a, value, 2);
        if ((a & 1) == 0)
        {
            RamWrite(bank, e, (byte)value);
            RamWrite(bank, (ushort)(e + 1), (byte)(value >> 8));
        }
        else
        {
            RamWrite(bank, (ushort)(e + 1), (byte)value);
            RamWrite(bank, e, (byte)(value >> 8));
        }
    }

    byte LoadByte(int bank, ushort a)
    {
        RamWait();
        _lastRamAddr = (uint)(bank << 16 | a);
        byte v = RamByte(bank, a);
        if (Debug is { WatchesAccess: true } d) d.Access(0x700000 | bank << 16 | a, v, false, 1);
        return Script is { Access: true } s ? (byte)s.Read(0x700000 | bank << 16 | a, v) : v;
    }

    void StoreByte(int bank, ushort a, byte value)
    {
        RamWait();
        _ramBusyUntil = _clock + WriteClocks(false);
        _lastRamAddr = (uint)(bank << 16 | a);
        if (Debug is { WatchesAccess: true } d) d.Access(0x700000 | bank << 16 | a, value, true, 1);
        if (Script is { Access: true } s) s.Write(0x700000 | bank << 16 | a, value);
        RamWrite(bank, a, value);
    }

    /// <summary>A read of the ROM buffer (the GETx opcodes): waits until the buffer has loaded (fullsnes "ROM-Read-Data
    /// Cache"). The clock is advanced to the load's end when the read comes too early.</summary>
    byte RomData()
    {
        if (_clock < _romReadyAt) _clock = _romReadyAt;
        // the debugger sees the byte read at ROMBR:R14 (R14 reloads the buffer whenever it changes)
        if (Debug is { WatchesAccess: true } d) d.Access((long)_romb << 16 | _r[14], _romBuffer, false, 1);
        return _romBuffer;
    }

    /// <summary>R14 changed: the ROM buffer fetches [ROMBR:R14]. A later change of ROMBR does not refetch, so a GETx after ROMB
    /// alone still reads the old bank (fullsnes "ROM-Read-Data Cache").</summary>
    void LoadRomBuffer()
    {
        _romReadyAt = _clock + RomLatency;
        _romBuffer = RomByte(_romb, _r[14]);
    }

    void Spend(long clocks) => _clock += clocks;

    /// <summary>Clocks of a ROM byte read, which fill the ROM buffer: 5 at 21.4 MHz, 3 at 10.7 MHz (fullsnes "Uncached
    /// ROM/RAM-Read-Timings").</summary>
    long RomLatency => (_clsr & 1) != 0 ? 5 : 3;

    /// <summary>Writes R<paramref name="n"/>. Writing R15 jumps (after the next opcode byte); writing R14 starts the ROM
    /// buffer load.</summary>
    void SetReg(int n, ushort value)
    {
        if (n == 15)
        {
            JumpTo(value, false, 0);
            return;
        }
        _r[n] = value;
        if (n == 14) LoadRomBuffer();
    }

    bool Flag(ushort f) => (_sfr & f) != 0;

    void SetFlag(ushort f, bool on) => _sfr = on ? (ushort)(_sfr | f) : (ushort)(_sfr & ~f);

    void SetZs(ushort result)
    {
        SetFlag(FlagZ, result == 0);
        SetFlag(FlagS, (result & 0x8000) != 0);
    }

    /// <summary>Adds with carry and sets CY, OV, S and Z (fullsnes "GSU ALU Opcodes": ADD and ADC).</summary>
    ushort AddWithCarry(ushort a, ushort b, int carry)
    {
        int sum = a + b + carry;
        ushort r = (ushort)sum;
        SetFlag(FlagCy, sum > 0xFFFF);
        SetFlag(FlagOv, ((a ^ r) & (b ^ r) & 0x8000) != 0);
        SetZs(r);
        return r;
    }

    /// <summary>Subtracts with a borrow (1 = borrow in). CY is set when there is no borrow.</summary>
    ushort SubWithBorrow(ushort a, ushort b, int borrow)
    {
        int diff = a - b - borrow;
        ushort r = (ushort)diff;
        SetFlag(FlagCy, diff >= 0);
        SetFlag(FlagOv, ((a ^ b) & (a ^ r) & 0x8000) != 0);
        SetZs(r);
        return r;
    }
}
