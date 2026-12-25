namespace SnesCore;

/// <summary>
/// The Super NES side of the Super FX register window (fullsnes "SNES Cart GSU-n I/O Map"): R0-R15 at 3000-301F, the status
/// and control registers at 3030-303F and the code cache at 3100-32FF, with the mirrors of fullsnes's "Full I/O Map with
/// Mirrors for GSU2": 3020-302F mirrors 3030-303F, 3040-30FF and 3300-34FF mirror 3000-303F, and 3500-3FFF is open bus. The
/// GSU-1 boards are taken to mirror the same way (fullsnes lists only the GSU-2's and the first Mario Chip's; unverified).
/// </summary>
public sealed partial class SnesSuperFx
{
    byte _bramr;

    /// <summary>The window address <paramref name="a"/> (low 16 bits) with its mirror folded onto 3000-303F, or -1 for open bus.
    /// The cache (3100-32FF) is returned as it is.</summary>
    static int FoldPort(int a)
    {
        if (a is >= 0x3100 and <= 0x32FF) return a;
        if (a is < 0x3000 or >= 0x3500) return -1;
        int r = (a - 0x3000) & 0x3F;
        if (r is >= 0x20 and < 0x30) r += 0x10;
        return 0x3000 + r;
    }

    /// <summary>A Super NES read of the register window at <paramref name="address"/> (its low 16 bits). The write-only
    /// registers and the unused ones of 3030-303F read 00h (fullsnes, GSU-2); <paramref name="openBus"/> outside the
    /// window.</summary>
    public byte ReadPort(int address, byte openBus)
    {
        int a = FoldPort(address & 0xFFFF);
        if (a < 0) return openBus;
        if (a is >= 0x3100 and <= 0x32FF) return _cache[a - 0x3100];
        if (a is >= 0x3000 and <= 0x301F)
        {
            ushort v = _r[(a - 0x3000) >> 1];
            return (a & 1) == 0 ? (byte)v : (byte)(v >> 8);
        }
        switch (a)
        {
            case 0x3030: return (byte)_sfr;
            case 0x3031:
                {
                    // the IRQ flag is bit 15 and is cleared when it is read (SNES Development Manual book II 5.4.2), so by a
                    // read of the high byte
                    byte v = (byte)(_sfr >> 8);
                    SetFlag(FlagIrq, false);
                    return v;
                }
            case 0x3034: return _pbr;
            case 0x3036: return _romb;
            case 0x303B: return _vcr;
            case 0x303C: return (byte)_ramb;
            case 0x303E: return (byte)_cbr;
            case 0x303F: return (byte)(_cbr >> 8);
            default: return 0;
        }
    }

    /// <summary>A read of the window without side effects (the debugger, RAM search): SFR's IRQ flag stays.</summary>
    public byte PeekPort(int address, byte openBus)
    {
        int a = FoldPort(address & 0xFFFF);
        return a == 0x3031 ? (byte)(_sfr >> 8) : ReadPort(address, openBus);
    }

    /// <summary>A Super NES write to the register window at <paramref name="address"/>.</summary>
    public void WritePort(int address, byte value)
    {
        int a = FoldPort(address & 0xFFFF);
        if (a < 0) return;
        if (a is >= 0x3100 and <= 0x32FF)
        {
            // a line is marked as holding code by writing its last byte (fullsnes "Writing to Code-Cache")
            int i = a - 0x3100;
            _cache[i] = value;
            if ((i & 0xF) == 0xF) _cacheValid[i >> 4] = true;
            return;
        }
        if (a is >= 0x3000 and <= 0x301F)
        {
            int r = (a - 0x3000) >> 1;
            if ((a & 1) == 0)
            {
                _latch = value;
                return;
            }
            ushort v = (ushort)(_latch | value << 8);
            if (r == 15)
            {
                // a write of R15's high byte starts the chip (fullsnes "General I/O Ports")
                _jumpPending = false;
                _r[15] = v;
                SetFlag(FlagGo, true);
            }
            else
            {
                _r[r] = v;
                if (r == 14) LoadRomBuffer(); // (unverified: fullsnes leaves open whether a Super NES write prefetches)
            }
            return;
        }
        switch (a)
        {
            case 0x3030:
                // bits 1-5 are writable; GO = 0 stops the chip and empties the code cache (CBR = 0), per fullsnes and the
                // manual (book II 5.2.2)
                _sfr = (ushort)((_sfr & ~0x3E) | (value & 0x3E));
                if (!Flag(FlagGo))
                {
                    _cbr = 0;
                    InvalidateCache();
                }
                break;

            case 0x3033: _bramr = (byte)(value & 1); break; // no board has the backup RAM it guards (fullsnes "BRAMR")
            case 0x3034: _pbr = value; break;
            case 0x3037: _cfgr = (byte)(value & 0xA0); break;
            case 0x3038: _scbr = value; break;
            case 0x3039: _clsr = (byte)(value & 1); break;
            case 0x303A: _scmr = (byte)(value & 0x3F); break;
            // the read-only registers (VCR, RAMBR, CBR, ROMBR) ignore writes, as do the addresses the chip does not answer
            default: break;
        }
    }

    /// <summary>SCMR's RON bit: the GSU has the ROM bus.</summary>
    public bool RomOwned => (_scmr & 0x10) != 0;

    /// <summary>SCMR's RAN bit: the GSU has the RAM bus.</summary>
    public bool RamOwned => (_scmr & 0x08) != 0;

    /// <summary>CFGR bit 7: the IRQ to the Super NES is masked (the SFR flag is still set by STOP).</summary>
    public bool IrqMasked => (_cfgr & 0x80) != 0;

    /// <summary>CLSR bit 0: the chip runs at 21.4 MHz (one GSU clock per master clock), else at 10.7 MHz (one per two).</summary>
    public bool FastClock => (_clsr & 1) != 0;

    /// <summary>BRAMR bit 0 as last written (no board has the backup RAM it guards).</summary>
    public bool BackupRamEnabled => _bramr != 0;
}
