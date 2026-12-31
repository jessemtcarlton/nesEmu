using System.Runtime.CompilerServices;

namespace NesCore.Systems;

/// <summary>
/// One frame of input for any system: <see cref="Size"/> raw bytes whose meaning the core's <see cref="InputLayout"/> gives (the
/// button bitmask of each port, the reset / power request flags, and system extras such as the NES light gun). Movies, netplay
/// and rollback store and send frames without knowing what is in them. A frame of zeros is "nothing pressed".
/// For the NES the bytes are exactly <see cref="PortInput"/>'s serialisation (<see cref="PortInput.ToFrame"/>), so NES movies
/// and netplay datagrams are unchanged. The first <see cref="PadBytes"/> (12) bytes hold every console's pads and devices (Super
/// NES 5 ports x 2 bytes + flags, GBA 2 + flags); the <see cref="TailBytes"/> after them carry what the home computers add: a
/// keyboard (<see cref="InputKeyboard"/>, a bit per key), the pads of a multitap, light guns, mice and other devices
/// (<see cref="InputDeviceSlot"/>, <see cref="InputPlug"/>). Movies store the tail only when a frame uses it, so files of the
/// consoles are unchanged; netplay sends whole frames (protocol 21; 64 bytes since protocol 31, which made room for multitaps and
/// pointing devices: a movie's 20-byte tail of before is read into the same bytes, its media command into the new place).
/// </summary>
public struct InputFrame : IEquatable<InputFrame>
{
    /// <summary>Bytes in a frame.</summary>
    public const int Size = 64;
    /// <summary>The first bytes, where every console's pads, devices and reset / power flags live (the frame before keyboards; the
    /// plugin SDK's frame).</summary>
    public const int PadBytes = 12;
    /// <summary>The bytes after <see cref="PadBytes"/> (keyboards, multitap pads, devices).</summary>
    public const int TailBytes = Size - PadBytes;
    /// <summary>The last two bytes carry a removable-media command (<see cref="Media.MediaCommand"/>: insert, eject, swap a disk or
    /// tape) for cores with media slots, so media changes replay in movies and netplay like key presses. Keyboards end before them.</summary>
    public const int MediaOffset = Size - 2;
    /// <summary>The frame's size before protocol 31 (movies of earlier builds store the 20 bytes after <see cref="PadBytes"/>, the
    /// last two of them the media command).</summary>
    public const int EarlierSize = 32;

    [InlineArray(Size)]
    struct Bytes { byte _first; }

    Bytes _b;

    public byte this[int index]
    {
        readonly get => _b[index];
        set => _b[index] = value;
    }

    /// <summary>The raw bytes (for serialisation).</summary>
    public readonly void WriteTo(Span<byte> dest) => ((ReadOnlySpan<byte>)_b).CopyTo(dest);

    /// <summary>A frame from up to <see cref="Size"/> raw bytes (a shorter span, such as the 12 bytes of a console's frame, leaves
    /// the rest zero; bytes past <see cref="Size"/> are ignored).</summary>
    public static InputFrame ReadFrom(ReadOnlySpan<byte> src)
    {
        var f = new InputFrame();
        src[..Math.Min(src.Length, Size)].CopyTo(f._b);
        return f;
    }

    public readonly bool IsEmpty => ((ReadOnlySpan<byte>)_b).IndexOfAnyExcept((byte)0) < 0;

    /// <summary>Nothing set in the bytes after <see cref="PadBytes"/>.</summary>
    public readonly bool TailEmpty => ((ReadOnlySpan<byte>)_b)[PadBytes..].IndexOfAnyExcept((byte)0) < 0;

    public readonly bool Equals(InputFrame other) => ((ReadOnlySpan<byte>)_b).SequenceEqual(other._b);
    public override readonly bool Equals(object? obj) => obj is InputFrame f && Equals(f);
    public override readonly int GetHashCode()
    {
        var h = new HashCode();
        h.AddBytes(_b);
        return h.ToHashCode();
    }
    public static bool operator ==(InputFrame a, InputFrame b) => a.Equals(b);
    public static bool operator !=(InputFrame a, InputFrame b) => !a.Equals(b);
}
