namespace NesCore.Media;

/// <summary>
/// One disk, tape or CD image of a game as the emulated machine sees it: <see cref="Data"/> is a working copy of the user's file
/// (unzipped, never written back to it); the machine's writes go through <see cref="Write(int, byte)"/>, which marks the
/// <see cref="BlockSize"/>-byte blocks it changes. Those changed blocks are the image's <b>overlay</b>: what save states carry
/// (<see cref="WriteState"/>, small: only the changed blocks) and what the app keeps per game next to its saves
/// (<see cref="MediaOverlay"/>), so the user's image is never modified and a fresh copy plus the overlay is the image as written.
/// <see cref="Crc"/> identifies the original (states and netplay check it).
/// </summary>
public sealed class MediaImage
{
    /// <summary>Bytes per overlay block (a 1541 / Atari sector).</summary>
    public const int BlockSize = 256;
    /// <summary>The largest image held in memory (a CD's data is read from its file instead; 64 MiB is a hard disk).</summary>
    public const int MaxBytes = 64 << 20;

    readonly byte[] _original;
    // the working copy, made at the first write: until then an image that is only read holds one array, not two
    byte[]? _working; // Revert drops it again
    readonly bool[] _dirty;
    int _dirtyCount;

    /// <param name="name">For menus ("Disk 1 of 3").</param>
    /// <param name="fileName">The file (or zip entry) it came from: its extension says the format.</param>
    /// <param name="data">The image's bytes (kept as the original; the working copy is made at the first write).</param>
    public MediaImage(string name, string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxBytes) throw new InvalidDataException($"{fileName} is too large for a disk or tape image ({data.Length / (1 << 20)} MB)");
        Name = name; FileName = fileName; _original = data;
        _dirty = new bool[(data.Length + BlockSize - 1) / BlockSize];
        Crc = RomPatcher.Crc32(data);
    }

    public string Name { get; }
    public string FileName { get; }
    /// <summary>The format: the file's extension, lower case with the dot.</summary>
    public string Format => Path.GetExtension(FileName).ToLowerInvariant();
    /// <summary>CRC-32 of the original image.</summary>
    public uint Crc { get; }
    /// <summary>The image as the machine has it now (read freely; write through <see cref="Write(int, byte)"/>). It is the original's
    /// array until the first write, then the working copy: a holder that keeps the array across writes reads the original, so it
    /// reads through the image instead.</summary>
    public byte[] Data => _working ?? _original;
    public int Length => _original.Length;
    /// <summary>Sides of the medium (2 for a flippy disk or an FDS disk with two sides); a core that knows sets it.</summary>
    public int Sides { get; set; } = 1;
    /// <summary>The medium's own write protection (a tab, a read-only format). <see cref="MediaBay"/> also has the user's switch.</summary>
    public bool ReadOnly { get; init; }
    /// <summary>Blocks were written since the overlay was last saved (<see cref="MediaOverlay"/> clears it).</summary>
    public bool Modified { get; set; }
    /// <summary>The image's saved overlay could not be read this session (a locked file, not damage): no overlay is written for it, so
    /// the file is never replaced by the original's blocks. A new open of the game starts with it clear.</summary>
    public bool OverlayHeld { get; set; }
    /// <summary>The image differs from the original.</summary>
    public bool Changed => _dirtyCount > 0;

    /// <summary>The machine writes a byte (no effect when the value is the same).</summary>
    public void Write(int offset, byte value)
    {
        if ((uint)offset >= (uint)Data.Length || Data[offset] == value) return;
        Working[offset] = value;
        Mark(offset / BlockSize);
    }

    /// <summary>The machine writes a run of bytes.</summary>
    public void Write(int offset, ReadOnlySpan<byte> bytes)
    {
        if (offset < 0 || (long)offset + bytes.Length > Data.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        for (int i = 0; i < bytes.Length; i++) Write(offset + i, bytes[i]);
    }

    /// <summary>The working copy, made from the original at the first write.</summary>
    byte[] Working => _working ??= (byte[])_original.Clone();

    void Mark(int block)
    {
        Modified = true;
        if (_dirty[block]) return;
        _dirty[block] = true; _dirtyCount++;
    }

    /// <summary>Back to the original (the overlay is dropped).</summary>
    public void Revert()
    {
        _working = null;
        Array.Clear(_dirty); _dirtyCount = 0; Modified = true;
    }

    /// <summary>The overlay: u32 CRC of the original, i32 length, i32 count, then (i32 block, 256 bytes) per changed block (the last
    /// block may be shorter).</summary>
    public void WriteState(BinaryWriter w)
    {
        ArgumentNullException.ThrowIfNull(w);
        w.Write(Crc); w.Write(Data.Length); w.Write(_dirtyCount);
        for (int b = 0; b < _dirty.Length; b++)
        {
            if (!_dirty[b]) continue;
            w.Write(b);
            w.Write(Data, b * BlockSize, Math.Min(BlockSize, Data.Length - b * BlockSize));
        }
    }

    /// <summary>Reads an overlay written by <see cref="WriteState"/> and checks it fits this image; applies it only when
    /// <paramref name="apply"/> (a state is read once to check everything, then again to apply). Throws
    /// <see cref="InvalidDataException"/> when it is another image's or damaged.</summary>
    public void ReadState(BinaryReader r, bool apply)
    {
        ArgumentNullException.ThrowIfNull(r);
        uint crc = r.ReadUInt32(); int len = r.ReadInt32(); int n = r.ReadInt32();
        if (crc != Crc || len != Data.Length) throw new InvalidDataException($"The saved state is for another version of {Name} (CRC {crc:X8}, this one {Crc:X8})");
        if (n < 0 || n > _dirty.Length) throw new InvalidDataException("Bad media overlay");
        // a working copy is kept and reset in place: a state load (rewind, netplay rollback, run-ahead) makes no new array
        if (apply) { if (_working != null) _original.CopyTo(_working, 0); Array.Clear(_dirty); _dirtyCount = 0; }
        for (int i = 0; i < n; i++)
        {
            int b = r.ReadInt32();
            if ((uint)b >= (uint)_dirty.Length) throw new InvalidDataException("Bad media overlay block");
            int size = Math.Min(BlockSize, Data.Length - b * BlockSize);
            var bytes = r.ReadBytes(size);
            if (bytes.Length != size) throw new EndOfStreamException();
            if (!apply) continue;
            bytes.CopyTo(Working, b * BlockSize);
            if (!_dirty[b]) { _dirty[b] = true; _dirtyCount++; }
        }
        if (apply) Modified = true;
    }

    /// <summary>The overlay as bytes (<see cref="WriteState"/>).</summary>
    public byte[] OverlayBytes()
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms)) WriteState(w);
        return ms.ToArray();
    }

    /// <summary>Applies overlay bytes (<see cref="OverlayBytes"/>) after checking them.</summary>
    public void ApplyOverlay(byte[] overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        using (var r = new BinaryReader(new MemoryStream(overlay))) ReadState(r, false);
        using (var r = new BinaryReader(new MemoryStream(overlay))) ReadState(r, true);
    }
}
