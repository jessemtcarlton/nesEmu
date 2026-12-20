namespace BeamRacer.Sdk;

/// <summary>
/// A named address space of a core: <see cref="Size"/> bytes at offsets 0..Size-1, shown to users from
/// <see cref="BaseAddress"/>. Reads never change the console; writes change memory without side effects where they can.
/// Offsets outside the space read 0 and ignore writes. Called by the app between frames, on its emulation thread.
/// </summary>
public sealed class MemoryRegion
{
    readonly Func<int, byte> _peek;
    readonly Action<int, byte>? _poke;

    /// <param name="name">Short lower-case name, unique in the core ("ram", "vram").</param>
    /// <param name="kind">What it is.</param>
    /// <param name="size">Size in bytes.</param>
    /// <param name="peek">Side-effect-free read of an offset inside the space.</param>
    /// <param name="poke">Write of an offset inside the space, or null for a read-only space.</param>
    /// <param name="baseAddress">The address of offset 0 as users see it.</param>
    /// <param name="searchable">RAM search looks here (game variables live in it).</param>
    public MemoryRegion(string name, MemoryRegionKind kind, int size, Func<int, byte> peek, Action<int, byte>? poke = null,
        int baseAddress = 0, bool searchable = false)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(peek);
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        Name = name; Kind = kind; Size = size; BaseAddress = baseAddress; Searchable = searchable;
        _peek = peek; _poke = poke;
    }

    /// <summary>A space backed by an array (RAM): readable and writable.</summary>
    public static MemoryRegion OfArray(string name, MemoryRegionKind kind, byte[] data, int baseAddress = 0, bool searchable = false)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new MemoryRegion(name, kind, data.Length, a => data[a], (a, v) => data[a] = v, baseAddress, searchable);
    }

    public string Name { get; }
    public MemoryRegionKind Kind { get; }
    public int Size { get; }
    public int BaseAddress { get; }
    public bool Searchable { get; }
    public bool CanWrite => _poke != null;

    /// <summary>The byte at <paramref name="offset"/> (0 outside the space).</summary>
    public byte Peek(int offset) => (uint)offset < (uint)Size ? _peek(offset) : (byte)0;

    /// <summary>Writes the byte at <paramref name="offset"/> (ignored outside the space or when read-only).</summary>
    public void Poke(int offset, byte value)
    {
        if ((uint)offset < (uint)Size) _poke?.Invoke(offset, value);
    }
}
