using NesCore;

namespace MsxCore;

/// <summary>
/// The cassette deck with a .cas image: the bytes of the tape's blocks, each block after the 8-byte header mark
/// (1Fh A6h DEh BAh CCh 13h 7Dh 74h). The BIOS's tape routines read it at <see cref="Position"/>; the image is host data, the
/// position and the motor are state.
/// </summary>
public sealed class MsxCassette
{
    static readonly byte[] Mark = [0x1F, 0xA6, 0xDE, 0xBA, 0xCC, 0x13, 0x7D, 0x74];

    [NonState] byte[]? _data;
    public int Position;
    public bool Motor;

    /// <summary>A tape is in the deck.</summary>
    public bool Inserted => _data != null;

    /// <summary>Puts a tape in (null: takes it out) at a position.</summary>
    public void Insert(byte[]? data, int position = 0)
    {
        _data = data;
        Position = data == null ? 0 : Math.Clamp(position, 0, data.Length);
    }

    public void Rewind() { Position = 0; Motor = false; }

    /// <summary>Moves past the next header mark; false at the end of the tape.</summary>
    public bool NextHeader()
    {
        if (_data == null) return false;
        for (int i = Position; i + Mark.Length <= _data.Length; i++)
        {
            if (!_data.AsSpan(i, Mark.Length).SequenceEqual(Mark)) continue;
            Position = i + Mark.Length;
            return true;
        }
        Position = _data.Length;
        return false;
    }

    /// <summary>The bytes from <see cref="Position"/> up to the next header mark (or the end), consumed.</summary>
    public byte[] ReadBlock()
    {
        if (_data == null) return [];
        int end = _data.Length;
        for (int i = Position; i + Mark.Length <= _data.Length; i++)
            if (_data.AsSpan(i, Mark.Length).SequenceEqual(Mark)) { end = i; break; }
        var r = _data.AsSpan(Position, end - Position).ToArray();
        Position = end;
        return r;
    }

    /// <summary>The next byte, or -1 at the end.</summary>
    public int ReadByte() => _data != null && Position < _data.Length ? _data[Position++] : -1;

    /// <summary>Tells whether a file is a .cas image (it starts with the header mark).</summary>
    public static bool IsCas(ReadOnlySpan<byte> data) => data.Length >= 8 && data[..8].SequenceEqual(Mark);
}
