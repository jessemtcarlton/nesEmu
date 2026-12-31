using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using NesCore;

namespace GbaCore;

/// <summary>
/// The memory map with its timing (GBATEK "GBA Memory Map", "GBA System Control", "GBA GamePak Prefetch", "GBA Unpredictable
/// Things"). Each access adds 1 cycle plus the region's wait states; game pak accesses are 16 bits wide (a 32-bit access is an N
/// or S half followed by an S half) and are non-sequential at every 128 KiB boundary.
///
/// The game pak prefetch buffer is approximated: while prefetch is enabled and the CPU runs code from ROM, the buffer fills one
/// halfword per S access time in every cycle the CPU does not use the game pak bus (internal cycles, accesses to other memory),
/// up to 8 halfwords; an opcode fetch that finds its halfword in the buffer takes 1 cycle, and one that waits for the halfword
/// in flight takes what is left of its access. A data access to the game pak, or code run from elsewhere, empties it. With
/// prefetch disabled, an opcode fetch from ROM after an internal cycle is non-sequential (the "prefetch disable bug").
/// Not modelled: the extra cycle when the CPU and the PPU access video memory at the same time.
/// </summary>
public sealed partial class Gba
{
    // wait-state tables (cycles of a 16-bit access) for the three ROM regions, and the SRAM region
    readonly int[] _romN = new int[3], _romS = new int[3];
    int _sramCycles = 5;
    int _ewram16 = 3, _ewram32 = 6;
    /// <summary>The last opcode fetched from the BIOS (what other code reads there).</summary>
    uint _biosLatch;

    // prefetch buffer (see the class notes)
    bool _pfEnabled, _pfActive;
    uint _pfHead;
    int _pfCount, _pfProgress, _pfCost;
    /// <summary>An internal cycle happened since the last opcode fetch (for the prefetch disable bug).</summary>
    bool _idleSinceFetch;

    void ResetPrefetch()
    {
        _pfActive = false; _pfHead = 0; _pfCount = 0; _pfProgress = 0; _pfCost = 1; _idleSinceFetch = false;
        _biosLatch = 0;
    }

    void SetWaitcnt(ushort v)
    {
        ReadOnlySpan<int> first = [4, 3, 2, 8];
        _sramCycles = 1 + first[v & 3];
        _romN[0] = 1 + first[v >> 2 & 3]; _romS[0] = 1 + ((v & 0x10) != 0 ? 1 : 2);
        _romN[1] = 1 + first[v >> 5 & 3]; _romS[1] = 1 + ((v & 0x80) != 0 ? 1 : 4);
        _romN[2] = 1 + first[v >> 8 & 3]; _romS[2] = 1 + ((v & 0x400) != 0 ? 1 : 8);
        _pfEnabled = (v & 0x4000) != 0;
        if (!_pfEnabled) { _pfActive = false; _pfCount = 0; }
    }

    void SetMemoryControl(uint v)
    {
        int waits = 15 - (int)(v >> 24 & 0xF);
        if (waits < 1) waits = 1;
        _ewram16 = 1 + waits;
        _ewram32 = 2 * _ewram16;
    }

    /// <summary>CPU internal cycles (the prefetcher keeps going).</summary>
    public void Idle(int n)
    {
        _now += n;
        _idleSinceFetch = true;
        if (_pfActive) PrefetchRun(n);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Tick(int n)
    {
        _now += n;
        if (_pfActive) PrefetchRun(n);
    }

    void PrefetchRun(int n)
    {
        if (_pfCount >= 8) return;
        _pfProgress += n;
        while (_pfProgress >= _pfCost)
        {
            _pfProgress -= _pfCost;
            if (++_pfCount >= 8) { _pfProgress = 0; break; }
        }
    }

    /// <summary>A data (not opcode) access to the game pak: the prefetch buffer is emptied.</summary>
    void GamePakData() { _pfActive = false; _pfCount = 0; _pfProgress = 0; }

    int RomCycles(uint a, bool seq)
    {
        int ws = (int)(a >> 25) - 4; // 0x08/0x09 -> 0, 0x0A/0x0B -> 1, 0x0C/0x0D -> 2
        if ((a & 0x1FFFF) == 0) seq = false;
        return seq ? _romS[ws] : _romN[ws];
    }

    // ---------------------------------------------------------------- CPU data accesses

    public uint Read32(uint a, bool seq)
    {
        uint ua = a; a &= ~3u;
        switch (a >> 24)
        {
            case 0x00:
                Tick(1);
                return a < 0x4000 ? BiosRead32(a) : OpenBus();
            case 0x02: Tick(_ewram32); return BinaryPrimitives.ReadUInt32LittleEndian(_ewram.AsSpan((int)(a & 0x3FFFC)));
            case 0x03: Tick(1); return BinaryPrimitives.ReadUInt32LittleEndian(_iwram.AsSpan((int)(a & 0x7FFC)));
            case 0x04:
                Tick(1);
                return IoRead32(a);
            case 0x05: Tick(2); return BinaryPrimitives.ReadUInt32LittleEndian(Ppu.Palette.AsSpan((int)(a & 0x3FC)));
            case 0x06: Tick(2); return BinaryPrimitives.ReadUInt32LittleEndian(Ppu.Vram.AsSpan(VramOffset(a)));
            case 0x07: Tick(1); return BinaryPrimitives.ReadUInt32LittleEndian(Ppu.Oam.AsSpan((int)(a & 0x3FC)));
            case >= 0x08 and <= 0x0D:
            {
                GamePakData();
                _now += RomCycles(a, seq) + RomCycles(a + 2, true);
                return RomRead16(a) | (uint)RomRead16(a + 2) << 16;
            }
            case 0x0E: case 0x0F:
            {
                GamePakData();
                _now += _sramCycles;
                return BackupRead(ua) * 0x01010101u;
            }
            default:
                Tick(1);
                return OpenBus();
        }
    }

    public uint Read16(uint a, bool seq)
    {
        uint ua = a; a &= ~1u;
        switch (a >> 24)
        {
            case 0x00:
                Tick(1);
                return (a < 0x4000 ? BiosRead32(a & ~3u) : OpenBus()) >> (int)((a & 2) * 8) & 0xFFFF;
            case 0x02: Tick(_ewram16); return BinaryPrimitives.ReadUInt16LittleEndian(_ewram.AsSpan((int)(a & 0x3FFFE)));
            case 0x03: Tick(1); return BinaryPrimitives.ReadUInt16LittleEndian(_iwram.AsSpan((int)(a & 0x7FFE)));
            case 0x04: Tick(1); return IoRead16(a);
            case 0x05: Tick(1); return BinaryPrimitives.ReadUInt16LittleEndian(Ppu.Palette.AsSpan((int)(a & 0x3FE)));
            case 0x06: Tick(1); return BinaryPrimitives.ReadUInt16LittleEndian(Ppu.Vram.AsSpan(VramOffset(a)));
            case 0x07: Tick(1); return BinaryPrimitives.ReadUInt16LittleEndian(Ppu.Oam.AsSpan((int)(a & 0x3FE)));
            case >= 0x08 and <= 0x0D:
                GamePakData();
                _now += RomCycles(a, seq);
                return RomRead16(a);
            case 0x0E: case 0x0F:
                GamePakData();
                _now += _sramCycles;
                return BackupRead(ua) * 0x0101u;
            default:
                Tick(1);
                return OpenBus() >> (int)((a & 2) * 8) & 0xFFFF;
        }
    }

    public uint Read8(uint a, bool seq)
    {
        switch (a >> 24)
        {
            case 0x00:
                Tick(1);
                return (a < 0x4000 ? BiosRead32(a & ~3u) : OpenBus()) >> (int)((a & 3) * 8) & 0xFF;
            case 0x02: Tick(_ewram16); return _ewram[a & 0x3FFFF];
            case 0x03: Tick(1); return _iwram[a & 0x7FFF];
            case 0x04: Tick(1); return IoRead8(a);
            case 0x05: Tick(1); return Ppu.Palette[a & 0x3FF];
            case 0x06: Tick(1); return Ppu.Vram[VramOffset(a)];
            case 0x07: Tick(1); return Ppu.Oam[a & 0x3FF];
            case >= 0x08 and <= 0x0D:
                GamePakData();
                _now += RomCycles(a, seq);
                return (uint)(RomRead16(a & ~1u) >> (int)((a & 1) * 8)) & 0xFF;
            case 0x0E: case 0x0F:
                GamePakData();
                _now += _sramCycles;
                return BackupRead(a);
            default:
                Tick(1);
                return OpenBus() >> (int)((a & 3) * 8) & 0xFF;
        }
    }

    /// <summary>Strict mode (Gba.Strict.cs): work RAM written by anything, the DMA and the built-in BIOS's own routines included,
    /// which the processor's access hook does not see (address and size). Emulation thread.</summary>
    [NonState] internal Action<uint, int>? StrictWrote;

    public void Write32(uint a, uint v, bool seq)
    {
        uint ua = a; a &= ~3u;
        switch (a >> 24)
        {
            case 0x02: Tick(_ewram32); BinaryPrimitives.WriteUInt32LittleEndian(_ewram.AsSpan((int)(a & 0x3FFFC)), v); StrictWrote?.Invoke(a, 4); return;
            case 0x03: Tick(1); BinaryPrimitives.WriteUInt32LittleEndian(_iwram.AsSpan((int)(a & 0x7FFC)), v); StrictWrote?.Invoke(a, 4); return;
            case 0x04:
                Tick(1);
                IoWrite16(a, (ushort)v, 0xFFFF);
                IoWrite16(a + 2, (ushort)(v >> 16), 0xFFFF);
                return;
            case 0x05: Tick(2); BinaryPrimitives.WriteUInt32LittleEndian(Ppu.Palette.AsSpan((int)(a & 0x3FC)), v); return;
            case 0x06: Tick(2); BinaryPrimitives.WriteUInt32LittleEndian(Ppu.Vram.AsSpan(VramOffset(a)), v); return;
            case 0x07: Tick(1); BinaryPrimitives.WriteUInt32LittleEndian(Ppu.Oam.AsSpan((int)(a & 0x3FC)), v); Ppu.OamChanged(); return;
            case >= 0x08 and <= 0x0D:
                GamePakData();
                _now += RomCycles(a, seq) + RomCycles(a + 2, true);
                RomWrite16(a, (ushort)v);
                RomWrite16(a + 2, (ushort)(v >> 16));
                return;
            case 0x0E: case 0x0F:
                GamePakData();
                _now += _sramCycles;
                BackupWrite(ua, (byte)(v >> (int)((ua & 3) * 8)));
                return;
            default: Tick(1); return;
        }
    }

    public void Write16(uint a, ushort v, bool seq)
    {
        uint ua = a; a &= ~1u;
        switch (a >> 24)
        {
            case 0x02: Tick(_ewram16); BinaryPrimitives.WriteUInt16LittleEndian(_ewram.AsSpan((int)(a & 0x3FFFE)), v); StrictWrote?.Invoke(a, 2); return;
            case 0x03: Tick(1); BinaryPrimitives.WriteUInt16LittleEndian(_iwram.AsSpan((int)(a & 0x7FFE)), v); StrictWrote?.Invoke(a, 2); return;
            case 0x04: Tick(1); IoWrite16(a, v, 0xFFFF); return;
            case 0x05: Tick(1); BinaryPrimitives.WriteUInt16LittleEndian(Ppu.Palette.AsSpan((int)(a & 0x3FE)), v); return;
            case 0x06: Tick(1); BinaryPrimitives.WriteUInt16LittleEndian(Ppu.Vram.AsSpan(VramOffset(a)), v); return;
            case 0x07: Tick(1); BinaryPrimitives.WriteUInt16LittleEndian(Ppu.Oam.AsSpan((int)(a & 0x3FE)), v); Ppu.OamChanged(); return;
            case >= 0x08 and <= 0x0D:
                GamePakData();
                _now += RomCycles(a, seq);
                RomWrite16(a, v);
                return;
            case 0x0E: case 0x0F:
                GamePakData();
                _now += _sramCycles;
                BackupWrite(ua, (byte)(v >> (int)((ua & 1) * 8)));
                return;
            default: Tick(1); return;
        }
    }

    public void Write8(uint a, byte v, bool seq)
    {
        switch (a >> 24)
        {
            case 0x02: Tick(_ewram16); _ewram[a & 0x3FFFF] = v; StrictWrote?.Invoke(a, 1); return;
            case 0x03: Tick(1); _iwram[a & 0x7FFF] = v; StrictWrote?.Invoke(a, 1); return;
            case 0x04: Tick(1); IoWrite8(a, v); return;
            case 0x05:
                // 8-bit writes to palette RAM write the byte to both halves of the halfword
                Tick(1);
                Ppu.Palette[a & 0x3FE] = v; Ppu.Palette[(a & 0x3FE) + 1] = v;
                return;
            case 0x06:
            {
                Tick(1);
                int off = VramOffset(a);
                // 8-bit writes reach BG VRAM only (as both halves of the halfword); OBJ VRAM ignores them
                int objStart = Ppu.BitmapMode ? 0x14000 : 0x10000;
                if (off < objStart) { Ppu.Vram[off & ~1] = v; Ppu.Vram[off | 1] = v; }
                return;
            }
            case 0x07: Tick(1); return; // OAM ignores 8-bit writes
            case >= 0x08 and <= 0x0D:
                GamePakData();
                _now += RomCycles(a, seq);
                return;
            case 0x0E: case 0x0F:
                GamePakData();
                _now += _sramCycles;
                BackupWrite(a, v);
                return;
            default: Tick(1); return;
        }
    }

    // ---------------------------------------------------------------- opcode fetches

    public uint Fetch32(uint a, bool seq)
    {
        uint r = a >> 24;
        if (r is >= 0x08 and <= 0x0D)
        {
            uint lo = FetchRom(a, seq), hi = FetchRom(a + 2, true);
            return lo | hi << 16;
        }
        _pfActive = false;
        _idleSinceFetch = false;
        if (r == 0)
        {
            if (a < 0x4000)
            {
                Tick(1);
                return _biosLatch = BinaryPrimitives.ReadUInt32LittleEndian(_bios.AsSpan((int)(a & 0x3FFC)));
            }
        }
        return Read32(a, seq);
    }

    public uint Fetch16(uint a, bool seq)
    {
        uint r = a >> 24;
        if (r is >= 0x08 and <= 0x0D) return FetchRom(a, seq);
        _pfActive = false;
        _idleSinceFetch = false;
        if (r == 0 && a < 0x4000)
        {
            Tick(1);
            _biosLatch = BinaryPrimitives.ReadUInt32LittleEndian(_bios.AsSpan((int)(a & 0x3FFC)));
            return _biosLatch >> (int)((a & 2) * 8) & 0xFFFF;
        }
        return Read16(a, seq);
    }

    /// <summary>One halfword of opcode from the game pak, through the prefetch buffer.</summary>
    uint FetchRom(uint a, bool seq)
    {
        if (_pfActive && a == _pfHead)
        {
            if (_pfCount > 0)
            {
                _pfCount--;
                _pfHead += 2;
                _now += 1;
                PrefetchRun(1);
            }
            else
            {
                // the halfword is on its way: wait for the rest of its access
                int wait = _pfCost - _pfProgress;
                _now += wait < 1 ? 1 : wait;
                _pfProgress = 0;
                _pfHead += 2;
            }
            _idleSinceFetch = false;
            return RomRead16(a);
        }
        if (!_pfEnabled && _idleSinceFetch) seq = false;
        _idleSinceFetch = false;
        _now += RomCycles(a, seq);
        if (_pfEnabled)
        {
            _pfActive = true;
            _pfHead = a + 2;
            _pfCount = 0;
            _pfProgress = 0;
            _pfCost = RomCycles(a + 2, true);
        }
        return RomRead16(a);
    }

    // ---------------------------------------------------------------- regions

    static int VramOffset(uint a)
    {
        int off = (int)(a & 0x1FFFF);
        return off >= 0x18000 ? off - 0x8000 : off;
    }

    uint BiosRead32(uint a)
    {
        // the BIOS can only be read while the CPU executes in it; otherwise the last opcode fetched there is seen
        if (Cpu.R[15] < 0x4000 + 8) return BinaryPrimitives.ReadUInt32LittleEndian(_bios.AsSpan((int)(a & 0x3FFC)));
        return _biosLatch;
    }

    /// <summary>What a read of unused memory returns: the last opcode the CPU fetched (DMA, and the CPU's first instruction after a
    /// transfer: the last value it moved).</summary>
    internal uint OpenBus()
    {
        if (_dmaRunning || _dmaBusHeld) return _dmaLatch;
        if (!Cpu.T) return Cpu.LastFetched;
        uint pc = Cpu.R[15];
        uint last = Cpu.LastFetched & 0xFFFF;
        switch (pc >> 24)
        {
            case 0x00: case 0x07:
                // BIOS and OAM: the two halfwords of the 32-bit word fetched
                return (pc & 2) == 0 ? last | (PeekHalf(pc + 2) << 16) : (Cpu.PrevFetched & 0xFFFF) | last << 16;
            case 0x03:
                return (pc & 2) == 0 ? last | (Cpu.PrevFetched & 0xFFFF) << 16 : (Cpu.PrevFetched & 0xFFFF) | last << 16;
            default:
                return last | last << 16;
        }
    }

    uint PeekHalf(uint a) => (a >> 24) switch
    {
        0x00 => a < 0x4000 ? BinaryPrimitives.ReadUInt16LittleEndian(_bios.AsSpan((int)(a & 0x3FFE))) : 0u,
        0x07 => BinaryPrimitives.ReadUInt16LittleEndian(Ppu.Oam.AsSpan((int)(a & 0x3FE))),
        _ => 0u,
    };

    /// <summary>A halfword of the game pak at a CPU address (ROM, the GPIO port, the EEPROM, or open bus past the ROM's end; a
    /// mirror of the ROM there on the cartridges that repeat it).</summary>
    ushort RomRead16(uint a)
    {
        ushort w = RomHalfword(a);
        return _cheatPatches is { } cp ? cp.ApplyLittle16((int)(0x08000000 | (a & 0x1FFFFFE)), w) : w;
    }

    ushort RomHalfword(uint a)
    {
        var cart = Cart!;
        uint off = a & 0x1FFFFFE;
        if (Save.IsEeprom && cart.IsEepromAddress(a)) return Save.ReadBit();
        if (off is >= 0xC4 and <= 0xC9 && Gpio.ReadEnabled) return Gpio.Read(off);
        if (cart.Mirrored) off &= (uint)cart.Rom.Length - 1;
        if (off + 1 < (uint)cart.Rom.Length) return (ushort)(cart.Rom[off] | cart.Rom[off + 1] << 8);
        // no ROM there: the bus floats to the halfword address (the address lines double as data lines)
        return (ushort)(off >> 1);
    }

    void RomWrite16(uint a, ushort v)
    {
        var cart = Cart!;
        uint off = a & 0x1FFFFFE;
        if ((Save.IsEeprom || Save.Detecting) && cart.IsEepromAddress(a)) { Save.WriteBit(v, _now); return; }
        if (off is >= 0xC4 and <= 0xC9) Gpio.Write(off, v, _now);
    }

    uint BackupRead(uint a) => Save.IsEeprom ? 0xFFu : Save.Read(a & 0xFFFF, _now);

    void BackupWrite(uint a, byte v)
    {
        if (!Save.IsEeprom) Save.Write(a & 0xFFFF, v, _now);
    }

    // ---------------------------------------------------------------- debugger access

    /// <summary>Reads the CPU address space without timing or side effects (I/O reads as the registers' stored values).</summary>
    public byte PeekByte(uint a)
    {
        switch (a >> 24)
        {
            case 0x00: return a < 0x4000 ? _bios[a] : (byte)0;
            case 0x02: return _ewram[a & 0x3FFFF];
            case 0x03: return _iwram[a & 0x7FFF];
            case 0x04: return (a & 0xFFFFFF) < 0x400 ? (byte)(IoPeek16(a & ~1u) >> (int)((a & 1) * 8)) : (byte)0;
            case 0x05: return Ppu.Palette[a & 0x3FF];
            case 0x06: return Ppu.Vram[VramOffset(a)];
            case 0x07: return Ppu.Oam[a & 0x3FF];
            case >= 0x08 and <= 0x0D:
            {
                if (Cart == null) return 0;
                uint off = a & 0x1FFFFFF;
                // the same bytes the CPU reads (RomRead16): the Classic NES Series mirror is the cartridge's, not the CPU's
                if (Cart.Mirrored) off &= (uint)Cart.Rom.Length - 1;
                return off < (uint)Cart.Rom.Length ? Cart.Rom[off] : (byte)((off >> 1) >> (int)((off & 1) * 8));
            }
            case 0x0E: case 0x0F: return Save.Peek(a & 0xFFFF);
            default: return 0;
        }
    }

    /// <summary>Changes RAM at a CPU address without timing (work RAM, video memory, cartridge save memory).</summary>
    public void PokeByte(uint a, byte v)
    {
        switch (a >> 24)
        {
            case 0x02: _ewram[a & 0x3FFFF] = v; break;
            case 0x03: _iwram[a & 0x7FFF] = v; break;
            case 0x05: Ppu.Palette[a & 0x3FF] = v; break;
            case 0x06: Ppu.Vram[VramOffset(a)] = v; break;
            case 0x07: Ppu.Oam[a & 0x3FF] = v; Ppu.OamChanged(); break;
            case 0x0E: case 0x0F: Save.Poke(a & 0xFFFF, v); break;
        }
    }
}
