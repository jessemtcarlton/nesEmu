using System.Runtime.InteropServices;

namespace BeamRacer.Libretro;

/// <summary>
/// A block of unmanaged memory that stands for one of a core's memories towards the frontend (retro_get_memory_data, the
/// memory map for achievements and cheats). A pointer the frontend keeps must never move, and a core may replace its arrays
/// (a state load), so the frontend gets this copy instead: <see cref="Pull"/> copies the core's memory in after every frame,
/// <see cref="Push"/> copies the bytes the frontend changed (a cheat, a loaded .srm) back before the next one. A byte the
/// frontend wrote is found by comparing with <see cref="_shadow"/>, the copy as last pulled.
/// </summary>
public sealed unsafe class MemoryMirror : IDisposable
{
    readonly Action<Span<byte>> _read;
    readonly Action<int, ReadOnlySpan<byte>>? _write;
    readonly byte[] _shadow;
    byte* _ptr;

    /// <param name="name">What it is (reports).</param>
    /// <param name="size">Its size in bytes.</param>
    /// <param name="read">Copies the core's memory into the span (its length is <paramref name="size"/>).</param>
    /// <param name="write">Writes changed bytes back (offset, bytes), or null when the frontend may only read it.</param>
    public MemoryMirror(string name, int size, Action<Span<byte>> read, Action<int, ReadOnlySpan<byte>>? write)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        Name = name; Size = size; _read = read; _write = write;
        _ptr = (byte*)NativeMemory.AllocZeroed((nuint)size);
        _shadow = new byte[size];
    }

    public string Name { get; }
    public int Size { get; }
    /// <summary>The fixed address the frontend sees.</summary>
    public IntPtr Pointer => (IntPtr)_ptr;
    Span<byte> Data => new(_ptr, Size);

    /// <summary>Copies the core's memory in (after a frame, a load, a state load).</summary>
    public void Pull()
    {
        _read(_shadow);
        _shadow.CopyTo(Data);
    }

    /// <summary>Copies what the frontend changed since the last <see cref="Pull"/> back into the core; true if anything was.</summary>
    public bool Push()
    {
        var d = Data;
        if (d.SequenceEqual(_shadow)) return false;
        if (_write == null) { _shadow.CopyTo(d); return false; }
        for (int i = 0; i < Size;)
        {
            if (d[i] == _shadow[i]) { i++; continue; }
            int j = i;
            while (j < Size && d[j] != _shadow[j]) j++;
            _write(i, d[i..j]);
            i = j;
        }
        d.CopyTo(_shadow);
        return true;
    }

    public void Dispose()
    {
        if (_ptr == null) return;
        NativeMemory.Free(_ptr);
        _ptr = null;
    }
}
