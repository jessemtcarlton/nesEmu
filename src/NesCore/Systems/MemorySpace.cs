namespace NesCore.Systems;

/// <summary>
/// A named address space of a core, for Lua, RAM search, cheats-by-address and achievements: <see cref="Size"/> bytes at
/// offsets 0..Size-1, shown to users from <see cref="BaseAddress"/> (the NES's cartridge RAM is offset 0 = $6000).
/// <see cref="Peek"/> never changes the console; <see cref="Read"/> and <see cref="Write"/> have the side effects a CPU access
/// would (registers that clear on read), without clocking anything; <see cref="Poke"/> changes memory without side effects
/// where it can. Offsets outside the space read 0 and ignore writes. Call under the host's emulation lock.
/// </summary>
public sealed class MemorySpace
{
    readonly Func<int, byte> _peek;
    readonly Action<int, byte>? _poke;
    readonly Func<int, byte>? _read;
    readonly Action<int, byte>? _write;
    // the array behind a space made by OfArray: block copies go straight to it (libretro memory mirrors copy whole spaces per frame)
    byte[]? _array;

    /// <param name="name">Short lower-case name ("cpu", "ram", "save", "vram"); unique within a core.</param>
    /// <param name="kind">What the space is.</param>
    /// <param name="size">Size in bytes.</param>
    /// <param name="peek">Side-effect-free read of an offset (only called with offsets inside the space).</param>
    /// <param name="poke">Side-effect-free write, or null when the space cannot be changed that way.</param>
    /// <param name="read">Read with side effects; null = same as <paramref name="peek"/>.</param>
    /// <param name="write">Write with side effects; null = same as <paramref name="poke"/>.</param>
    /// <param name="baseAddress">Address of offset 0 as users see it.</param>
    /// <param name="searchable">RAM search looks here (game variables live in it).</param>
    public MemorySpace(string name, MemoryKind kind, int size, Func<int, byte> peek, Action<int, byte>? poke = null,
        Func<int, byte>? read = null, Action<int, byte>? write = null, int baseAddress = 0, bool searchable = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        Name = name; Kind = kind; Size = size; BaseAddress = baseAddress; Searchable = searchable;
        _peek = peek; _poke = poke; _read = read; _write = write;
    }

    /// <summary>A space backed directly by an array (RAM), writable, peeks and pokes without side effects.</summary>
    public static MemorySpace OfArray(string name, MemoryKind kind, byte[] data, int baseAddress = 0, bool searchable = false, int? size = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        int n = Math.Min(size ?? data.Length, data.Length);
        return new MemorySpace(name, kind, n, a => data[a], (a, v) => data[a] = v, baseAddress: baseAddress, searchable: searchable) { _array = data };
    }

    public string Name { get; }
    public MemoryKind Kind { get; }
    public int Size { get; }
    public int BaseAddress { get; }
    public bool Searchable { get; }
    public bool CanWrite => _poke != null || _write != null;

    public byte Peek(int offset) => (uint)offset < (uint)Size ? _peek(offset) : (byte)0;
    public void Poke(int offset, byte value) { if ((uint)offset < (uint)Size) (_poke ?? _write)?.Invoke(offset, value); }
    public byte Read(int offset) => (uint)offset < (uint)Size ? (_read ?? _peek)(offset) : (byte)0;
    public void Write(int offset, byte value) { if ((uint)offset < (uint)Size) (_write ?? _poke)?.Invoke(offset, value); }

    /// <summary>Peeks <paramref name="dest"/>.Length bytes from <paramref name="offset"/>; returns how many were inside the space.</summary>
    public int PeekBlock(int offset, Span<byte> dest)
    {
        if ((uint)offset >= (uint)Size) return 0;
        int n = Math.Min(dest.Length, Size - offset);
        if (_array != null) { _array.AsSpan(offset, n).CopyTo(dest); return n; }
        for (int i = 0; i < n; i++) dest[i] = _peek(offset + i);
        return n;
    }

    /// <summary>Pokes <paramref name="src"/> from <paramref name="offset"/> (without side effects where the space allows, as
    /// <see cref="Poke"/>); returns how many bytes were inside the space.</summary>
    public int PokeBlock(int offset, ReadOnlySpan<byte> src)
    {
        if ((uint)offset >= (uint)Size || !CanWrite) return 0;
        int n = Math.Min(src.Length, Size - offset);
        if (_array != null) { src[..n].CopyTo(_array.AsSpan(offset, n)); return n; }
        for (int i = 0; i < n; i++) Poke(offset + i, src[i]);
        return n;
    }

    /// <summary>A copy of the whole space (side-effect free).</summary>
    public byte[] Snapshot()
    {
        var b = new byte[Size];
        PeekBlock(0, b);
        return b;
    }
}
