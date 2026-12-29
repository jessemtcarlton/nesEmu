using System.Buffers.Binary;

namespace VbCore;

// The 27-bit bus (Memory Map): VIP 0, VSU 1, miscellaneous hardware 2, unmapped 3, game pak expansion 4, WRAM 5, game pak
// RAM 6, game pak ROM 7; the upper 5 address bits are ignored. Accesses are aligned down to their size. The game pak's 16-bit
// bus pays the wait controller's 2 (or 1) waits per transfer; a word is two transfers.
public sealed partial class Vb
{
    static uint Mem(byte[] m, uint o, int size) => size switch
    {
        1 => m[o],
        2 => BinaryPrimitives.ReadUInt16LittleEndian(m.AsSpan((int)o, 2)),
        _ => BinaryPrimitives.ReadUInt32LittleEndian(m.AsSpan((int)o, 4)),
    };

    static void MemWrite(byte[] m, uint o, uint v, int size)
    {
        switch (size)
        {
            case 1: m[o] = (byte)v; break;
            case 2: BinaryPrimitives.WriteUInt16LittleEndian(m.AsSpan((int)o, 2), (ushort)v); break;
            default: BinaryPrimitives.WriteUInt32LittleEndian(m.AsSpan((int)o, 4), v); break;
        }
    }

    /// <summary>A read without wait states (the CPU's reads add them; registers here have no read side effects).</summary>
    uint ReadRaw(uint a, int size)
    {
        a &= 0x07FFFFFF & ~(uint)(size - 1);
        switch (a >> 24)
        {
            case 0: return Vip.Read(a, size);
            case 2: return ReadMisc(a);
            case 5: return Mem(_wram, a & 0xFFFF, size);
            case 6: return Mem(_sram, a & (SramSize - 1), size);
            case 7: return Mem(_rom, a & _romMask, size);
            // VSU reads are undefined; the unmapped range and the (unused) expansion read zero
            default: return 0;
        }
    }

    void WriteRaw(uint a, uint v, int size)
    {
        a &= 0x07FFFFFF & ~(uint)(size - 1);
        switch (a >> 24)
        {
            case 0: Vip.Write(a, v, size); break;
            case 1: Vsu.Write(Cpu.Cycles, a, (byte)v); break;
            case 2: WriteMisc(a, (byte)v); break;
            case 5: MemWrite(_wram, a & 0xFFFF, v, size); break;
            case 6:
                MemWrite(_sram, a & (SramSize - 1), v, size);
                _sramUsed = true;
                break;
        }
    }

    int Waits(uint a, int size)
    {
        uint region = (a >> 24) & 7;
        if (region == 7) return ((_wcr & 1) != 0 ? 1 : 2) * (size == 4 ? 2 : 1);
        if (region == 4) return ((_wcr & 2) != 0 ? 1 : 2) * (size == 4 ? 2 : 1);
        return 0;
    }

    // the CPU's loads and stores; Lua hooks (NesCore.Scripting) see them at the 27-bit bus address
    internal uint Read8(uint a) { Cpu.Cycles += Waits(a, 1); uint v = ReadRaw(a, 1); Watch(a, v, false, 1); return Cpu.Script is { Access: true } s ? (uint)s.Read(a & 0x07FFFFFF, (int)v, 1) & 0xFF : v; }
    internal uint Read16(uint a) { Cpu.Cycles += Waits(a, 2); uint v = ReadRaw(a, 2); Watch(a, v, false, 2); return Cpu.Script is { Access: true } s ? (uint)s.Read(a & 0x07FFFFFF, (int)v, 2) & 0xFFFF : v; }
    internal uint Read32(uint a) { Cpu.Cycles += Waits(a, 4); uint v = ReadRaw(a, 4); Watch(a, v, false, 4); return Cpu.Script is { Access: true } s ? (uint)s.Read(a & 0x07FFFFFF, (int)v, 4) : v; }
    internal void Write8(uint a, uint v) { Cpu.Cycles += Waits(a, 1); Watch(a, v & 0xFF, true, 1); Cpu.Script?.WriteIf(a & 0x07FFFFFF, (int)(v & 0xFF), 1); WriteByte(a, v); }
    internal void Write16(uint a, uint v) { Cpu.Cycles += Waits(a, 2); Watch(a, v & 0xFFFF, true, 2); Cpu.Script?.WriteIf(a & 0x07FFFFFF, (int)(v & 0xFFFF), 2); WriteRaw(a, v, 2); }
    internal void Write32(uint a, uint v) { Cpu.Cycles += Waits(a, 4); Watch(a, v, true, 4); Cpu.Script?.WriteIf(a & 0x07FFFFFF, (int)v, 4); WriteRaw(a, v, 4); }

    /// <summary>The processor debugger's read and write breakpoints and code/data log (Vb.Debug.cs), at 27-bit bus addresses.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    void Watch(uint a, uint v, bool write, int size)
    {
        if (Cpu.Debug is { WatchesAccess: true } d) d.Access(a & 0x07FFFFFF, (int)v, write, size);
    }

    /// <summary>A byte write: VIP registers take the whole source register (byte writes to them act as halfword writes).</summary>
    void WriteByte(uint a, uint v)
    {
        a &= 0x07FFFFFF;
        if (a >> 24 == 0) Vip.WriteByte(a, v);
        else WriteRaw(a, v, 1);
    }

    /// <summary>An instruction fetch: from the game pak it pays the wait states unless the instruction cache is on (the cache
    /// is not modelled; with it on every fetch counts as a hit).</summary>
    internal uint Fetch16(uint a, bool cached)
    {
        a &= 0x07FFFFFE;
        if (a >> 24 == 7)
        {
            if (!cached) Cpu.Cycles += (_wcr & 1) != 0 ? 1 : 2;
            return Mem(_rom, a & _romMask, 2);
        }
        return ReadRaw(a, 2);
    }

    /// <summary>A byte of the bus without side effects (debuggers, RAM viewers).</summary>
    public byte Peek(uint address) => (byte)ReadRaw(address, 1);

    /// <summary>Writes a byte as the CPU would (no wait states).</summary>
    public void Poke(uint address, byte value) => WriteByte(address, value);
}
