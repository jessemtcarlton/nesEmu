namespace SnesCore;

/// <summary>
/// The Super NES side of the Super FX register window (fullsnes "SNES Cart GSU-n I/O Map"): R0-R15 at 3000-301F, the status
/// and control registers at 3030-303F and the code cache at 3100-32FF. The bus calls these for the window's addresses; the
/// mirrors of the full I/O map (fullsnes "Full I/O Map with Mirrors") are not answered yet.
/// </summary>
public sealed partial class SnesSuperFx
{
    /// <summary>A Super NES read of the register window at <paramref name="address"/> (its low 16 bits). Write-only registers
    /// and addresses the chip does not answer give <paramref name="openBus"/>.</summary>
    public byte ReadPort(int address, byte openBus)
    {
        int a = address & 0xFFFF;
        if (a is >= 0x3100 and <= 0x32FF) return _cache[a - 0x3100];
        if (a is >= 0x3000 and <= 0x301F)
        {
            ushort v = _r[(a - 0x3000) >> 1];
            return (a & 1) == 0 ? (byte)v : (byte)(v >> 8);
        }
        switch (a)
        {
            case 0x3030:
            case 0x3031:
                {
                    // reading the status register clears the IRQ flag it reports (fullsnes "SFR"; which byte clears it, unverified)
                    byte v = a == 0x3030 ? (byte)_sfr : (byte)(_sfr >> 8);
                    SetFlag(FlagIrq, false);
                    return v;
                }
            case 0x3034: return _pbr;
            case 0x3036: return _romb;
            case 0x303B: return _vcr;
            case 0x303C: return (byte)_ramb;
            case 0x303E: return (byte)_cbr;
            case 0x303F: return (byte)(_cbr >> 8);
            default: return openBus;
        }
    }

    /// <summary>A Super NES write to the register window at <paramref name="address"/>.</summary>
    public void WritePort(int address, byte value)
    {
        int a = address & 0xFFFF;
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
                if (r == 14) _romReadyAt = _clock + RomLatency;
            }
            return;
        }
        switch (a)
        {
            case 0x3030:
                // bits 1-5 are writable; GO = 0 stops the chip and empties the code cache (CBR = 0), per fullsnes
                _sfr = (ushort)((_sfr & ~0x3E) | (value & 0x3E));
                if (!Flag(FlagGo))
                {
                    _cbr = 0;
                    InvalidateCache();
                    _cacheBank = _pbr;
                }
                break;

            case 0x3034: _pbr = value; break;
            case 0x3037: _cfgr = (byte)(value & 0xA0); break;
            case 0x3039: _clsr = (byte)(value & 1); break;
            // SCBR, SCMR and BRAMR (screen and back-up RAM, steps 2 and 3) are not stored yet; the read-only registers
            // (VCR, RAMBR, CBR, ROMBR) ignore writes, as do the addresses the chip does not answer
            default: break;
        }
    }
}
