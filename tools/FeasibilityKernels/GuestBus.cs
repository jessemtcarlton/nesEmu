using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Feasibility;

/// <summary>
/// A guest address space shaped like the buses of our cores: a page table (64 KB pages over the full 32 bits) that sends each
/// access to RAM / ROM (a byte array, with the page's wait states added to <see cref="Waits"/>) or to the I/O handler (a
/// switch over device registers, as a console's Read/Write does). Stores to a page that holds recompiled code are seen
/// (<see cref="CodeWritten"/>), which is what a recompiler's self-modifying-code check costs. Byte order is per bus.
/// </summary>
public sealed class GuestBus
{
    /// <summary>Page size, log 2.</summary>
    public const int PageShift = 16;
    const int Pages = 1 << (32 - PageShift);

    readonly byte[]?[] _mem = new byte[]?[Pages];
    readonly int[] _off = new int[Pages];
    readonly byte[] _wait = new byte[Pages];
    readonly bool[] _code = new bool[Pages];

    /// <summary>Big-endian guest (68k, SH, PowerPC, N64 MIPS, Jaguar); false for little-endian (PS1/PS2 MIPS, ARM, V810).</summary>
    public readonly bool BigEndian;
    /// <summary>Wait states added by accesses since start (the CPU adds them to its own cycle count).</summary>
    public long Waits;
    /// <summary>I/O register accesses (device stub reads and writes).</summary>
    public long IoAccesses;
    /// <summary>Set when a store hit a page marked as holding code; the recompiler drops its blocks.</summary>
    public bool CodeWritten;

    // the device registers behind the I/O pages: a counter, a status word and a small register file
    uint _ioCounter, _ioStatus;
    readonly uint[] _ioRegs = new uint[64];

    public GuestBus(bool bigEndian) => BigEndian = bigEndian;

    /// <summary>Maps <paramref name="size"/> bytes (a multiple of the page size) at <paramref name="address"/> to
    /// <paramref name="mem"/> from <paramref name="offset"/>, with <paramref name="wait"/> wait states per access.</summary>
    public void Map(uint address, int size, byte[] mem, int offset = 0, int wait = 0)
    {
        ArgumentNullException.ThrowIfNull(mem);
        for (long a = address; a < (long)address + size; a += 1 << PageShift)
        {
            int p = (int)(a >> PageShift);
            _mem[p] = mem;
            _off[p] = offset + (int)(a - address) % mem.Length;
            _wait[p] = (byte)wait;
        }
    }

    /// <summary>Marks the pages of a range as holding recompiled code (stores to them are reported).</summary>
    public void MarkCode(uint address, int size, bool on)
    {
        for (long a = address; a < (long)address + size; a += 1 << PageShift) _code[(int)(a >> PageShift)] = on;
    }

    /// <summary>The bytes behind an address (tests).</summary>
    public Span<byte> Span(uint address, int length)
    {
        int p = (int)(address >> PageShift);
        var m = _mem[p] ?? throw new ArgumentOutOfRangeException(nameof(address));
        return m.AsSpan(_off[p] + (int)(address & 0xFFFF), length);
    }

    // ---------------------------------------------------------------- fetch (no wait states: instruction cache hits)

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Fetch32(uint a)
    {
        int p = (int)(a >> PageShift);
        var m = _mem[p];
        if (m == null) return 0;
        var s = m.AsSpan(_off[p] + (int)(a & 0xFFFC));
        return BigEndian ? BinaryPrimitives.ReadUInt32BigEndian(s) : BinaryPrimitives.ReadUInt32LittleEndian(s);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort Fetch16(uint a)
    {
        int p = (int)(a >> PageShift);
        var m = _mem[p];
        if (m == null) return 0;
        var s = m.AsSpan(_off[p] + (int)(a & 0xFFFE));
        return BigEndian ? BinaryPrimitives.ReadUInt16BigEndian(s) : BinaryPrimitives.ReadUInt16LittleEndian(s);
    }

    // ---------------------------------------------------------------- data

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte Read8(uint a)
    {
        int p = (int)(a >> PageShift);
        var m = _mem[p];
        if (m == null) return (byte)ReadIo(a);
        Waits += _wait[p];
        return m[_off[p] + (int)(a & 0xFFFF)];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort Read16(uint a)
    {
        int p = (int)(a >> PageShift);
        var m = _mem[p];
        if (m == null) return (ushort)ReadIo(a);
        Waits += _wait[p];
        var s = m.AsSpan(_off[p] + (int)(a & 0xFFFE));
        return BigEndian ? BinaryPrimitives.ReadUInt16BigEndian(s) : BinaryPrimitives.ReadUInt16LittleEndian(s);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Read32(uint a)
    {
        int p = (int)(a >> PageShift);
        var m = _mem[p];
        if (m == null) return ReadIo(a);
        Waits += _wait[p];
        var s = m.AsSpan(_off[p] + (int)(a & 0xFFFC));
        return BigEndian ? BinaryPrimitives.ReadUInt32BigEndian(s) : BinaryPrimitives.ReadUInt32LittleEndian(s);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong Read64(uint a)
    {
        int p = (int)(a >> PageShift);
        var m = _mem[p];
        if (m == null) return ReadIo(a);
        Waits += _wait[p];
        var s = m.AsSpan(_off[p] + (int)(a & 0xFFF8));
        return BigEndian ? BinaryPrimitives.ReadUInt64BigEndian(s) : BinaryPrimitives.ReadUInt64LittleEndian(s);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write8(uint a, byte v)
    {
        int p = (int)(a >> PageShift);
        var m = _mem[p];
        if (m == null) { WriteIo(a, v); return; }
        Waits += _wait[p];
        if (_code[p]) CodeWritten = true;
        m[_off[p] + (int)(a & 0xFFFF)] = v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write16(uint a, ushort v)
    {
        int p = (int)(a >> PageShift);
        var m = _mem[p];
        if (m == null) { WriteIo(a, v); return; }
        Waits += _wait[p];
        if (_code[p]) CodeWritten = true;
        var s = m.AsSpan(_off[p] + (int)(a & 0xFFFE));
        if (BigEndian) BinaryPrimitives.WriteUInt16BigEndian(s, v); else BinaryPrimitives.WriteUInt16LittleEndian(s, v);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write32(uint a, uint v)
    {
        int p = (int)(a >> PageShift);
        var m = _mem[p];
        if (m == null) { WriteIo(a, v); return; }
        Waits += _wait[p];
        if (_code[p]) CodeWritten = true;
        var s = m.AsSpan(_off[p] + (int)(a & 0xFFFC));
        if (BigEndian) BinaryPrimitives.WriteUInt32BigEndian(s, v); else BinaryPrimitives.WriteUInt32LittleEndian(s, v);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write64(uint a, ulong v)
    {
        int p = (int)(a >> PageShift);
        var m = _mem[p];
        if (m == null) { WriteIo(a, (uint)v); return; }
        Waits += _wait[p];
        if (_code[p]) CodeWritten = true;
        var s = m.AsSpan(_off[p] + (int)(a & 0xFFF8));
        if (BigEndian) BinaryPrimitives.WriteUInt64BigEndian(s, v); else BinaryPrimitives.WriteUInt64LittleEndian(s, v);
    }

    // ---------------------------------------------------------------- I/O: what a console's register switch costs

    [MethodImpl(MethodImplOptions.NoInlining)]
    uint ReadIo(uint a)
    {
        IoAccesses++;
        Waits += 4;
        switch ((a >> 8) & 0xF)
        {
            case 0: return ++_ioCounter;
            case 1: return _ioStatus;
            case 2: _ioStatus &= ~1u; return _ioStatus | 0x80;
            default: return _ioRegs[(a >> 2) & 63];
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void WriteIo(uint a, uint v)
    {
        IoAccesses++;
        Waits += 2;
        switch ((a >> 8) & 0xF)
        {
            case 0: _ioCounter = v; break;
            case 1: _ioStatus = v; break;
            case 2: _ioStatus |= 1; break;
            default: _ioRegs[(a >> 2) & 63] = v; break;
        }
    }
}
