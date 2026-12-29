namespace SnesCore;

/// <summary>
/// The Super FX on the cartridge (fullsnes "SNES Cart GSU-n Memory Map" and "GSU Interrupt Vectors"; SNES Development Manual
/// book II chapter 5): the Super NES reaches the register window, the ROM and the game RAM through the cartridge map's chip
/// pages (<see cref="SnesCartridge"/>'s Super FX map numbers them <see cref="RomRegister"/> + ROM offset, <see cref="RamRegister"/>
/// + RAM offset, and the window by its address). SCMR's RON and RAN give the ROM and RAM buses to the GSU: while the GSU runs
/// with RON set, the Super NES reads the manual's dummy data instead of ROM (its interrupt vectors point to 00:0100-010C), and
/// while it runs with RAN set the Super NES's RAM reads are open bus and its writes are lost (not documented; unverified). A
/// GSU that needs a bus it does not have waits until the Super NES gives it back (manual 5.3). The chip runs in step with the
/// console: <see cref="Snes"/> catches it up to the master clock after every CPU step and whenever the Super NES touches its
/// window, or its ROM or RAM while it runs (Snes.SuperFx.cs).
/// </summary>
public sealed partial class SnesSuperFx : SnesCoprocessor
{
    /// <summary>Register numbers of the cartridge map: ROM offsets from here, RAM offsets from <see cref="RamRegister"/>; below,
    /// the window's addresses (3000-3FFF).</summary>
    public const int RomRegister = 0x1000000, RamRegister = 0x2000000;

    /// <summary>The console that runs the chip (null for a chip run alone, as the tests do).</summary>
    [NesCore.NonState] readonly Snes? _host;
    /// <summary>The master clock up to which the chip has been run, and the master clocks it is still owed (negative when the
    /// last instruction ran past the target).</summary>
    long _masterSynced, _masterOwed;

    /// <summary>The chip of a cartridge: GSU-2 (VCR 4) when the ROM is over 1 MB, else GSU-1 (VCR 1: fullsnes gives 1 for the
    /// first Mario Chip and no value for the GSU-1; unverified). The cartridge RAM is the GSU's game RAM.</summary>
    internal SnesSuperFx(SnesCartridge cart, Snes host) : this(cart.Rom.Length > 0x100000 ? (byte)4 : (byte)1)
    {
        Attach(cart.Rom, cart.Sram);
        _host = host;
    }

    /// <summary>Two frames of master clocks: the most a loaded state's schedule may be behind (or owed) the console.</summary>
    const long StateSlack = 2 * 1364 * 312;

    /// <summary>A loaded state's chip fields are in the ranges the chip itself keeps them in, so a damaged or hostile state is
    /// refused (<see cref="Snes.LoadState"/>) instead of throwing on the next frame or stalling the chip: the array lengths, the
    /// register numbers of the prefixes, the RAM bank, and the timing setting, the clocks of the ROM buffer, the RAM write buffer, the pixel cache and the schedule
    /// against the console's <paramref name="master"/> clock.</summary>
    internal bool StateIsConsistent(long master) =>
        _r.Length == 16 && _cache.Length == 512 && _cacheValid.Length == 32 && _pix.Length == 8
        && _sreg is >= 0 and <= 15 && _dreg is >= 0 and <= 15 && _ramb is 0 or 1 && _lastRamAddr >> 16 <= 1
        && _clock >= 0 && _clock < long.MaxValue / 4
        && _romReadyAt >= 0 && _romReadyAt - _clock <= 64
        && _pixBusyUntil >= 0 && _pixBusyUntil - _clock <= 512
        && _ramBusyUntil >= 0 && _ramBusyUntil - _clock <= 64
        && Timing is SuperFxTiming.Emulators or SuperFxTiming.Documentation
        && _masterOwed >= -StateSlack && _masterOwed <= StateSlack
        && _masterSynced >= 0 && master - _masterSynced is >= 0 and <= StateSlack;

    /// <inheritdoc/>
    public override byte Read(int register, byte openBus)
    {
        if (register < RomRegister)
        {
            _host?.CatchUpSuperFx();
            byte v = ReadPort(register, openBus);
            _host?.SuperFxIrqChanged(); // a read of SFR's high byte clears the IRQ
            return v;
        }
        if (Running) _host?.CatchUpSuperFx();
        if (register >= RamRegister) return Running && RamOwned ? openBus : RamLinear(register - RamRegister);
        return Running && RomOwned ? DummyRom(register) : RomLinear(register - RomRegister);
    }

    /// <inheritdoc/>
    public override void Write(int register, byte value)
    {
        if (register < RomRegister)
        {
            _host?.CatchUpSuperFx();
            WritePort(register, value);
            _host?.SuperFxIrqChanged(); // CFGR's mask and a GO = 0 write
            return;
        }
        if (register < RamRegister) return; // ROM
        if (Running) _host?.CatchUpSuperFx();
        if (!(Running && RamOwned)) RamLinearWrite(register - RamRegister, value);
    }

    /// <summary>A read without side effects or bus ownership (the debugger, RAM search): what the ROM, RAM or register holds.</summary>
    public byte Peek(int register, byte openBus)
    {
        if (register < RomRegister) return PeekPort(register, openBus);
        return register >= RamRegister ? RamLinear(register - RamRegister) : RomLinear(register - RomRegister);
    }

    /// <summary>What the Super NES reads from ROM while the GSU has it: by the low 4 bits of the address, 0 / 2 / 6 / 8 / C give
    /// 00h, 4 gives 04h, A gives 08h, E gives 0Ch and odd addresses 01h (manual book II table 2-5-2), so the vectors read
    /// 0100h-010Ch.</summary>
    static byte DummyRom(int register) => (register & 0xF) switch
    {
        0x4 => 0x04,
        0xA => 0x08,
        0xE => 0x0C,
        var n when (n & 1) != 0 => 0x01,
        _ => 0x00,
    };

    byte RomLinear(long a)
    {
        byte[]? rom = _rom;
        return rom is null || rom.Length == 0 ? (byte)0xFF : rom[a % rom.Length];
    }

    /// <summary>The next instruction needs a bus the Super NES holds (RON or RAN clear): its code fetch from ROM or RAM outside
    /// the cache, or its data (ROM for GETx and GETC; RAM for the loads, stores, PLOT and RPIX). Checked before each opcode, so
    /// a wait starts at an instruction's start, not in its middle (a simplification).</summary>
    bool BusBlocked()
    {
        ushort pc = _r[15];
        byte op;
        if ((ushort)(pc - _cbr) < 0x200 && _cacheValid[(pc >> 4) & 31]) op = _cache[pc & 0x1FF];
        else
        {
            if (_pbr < 0x60 ? !RomOwned : _pbr is 0x70 or 0x71 && !RamOwned) return true;
            op = CodeMemory(_pbr, pc);
        }
        int alt = ResolveAlt(op);
        bool ram = op switch
        {
            >= 0x30 and <= 0x3B => true,
            >= 0x40 and <= 0x4C => true,
            0x90 => true,
            >= 0xA0 and <= 0xAF or >= 0xF0 => alt is 1 or 2,
            _ => false,
        };
        if (ram) return !RamOwned;
        bool rom = op == 0xEF || (op == 0xDF && alt is 0 or 1);
        return rom && !RomOwned;
    }
}
