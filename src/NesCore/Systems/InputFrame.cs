using System.Runtime.CompilerServices;

namespace NesCore.Systems;

/// <summary>
/// One frame of input for any system: <see cref="Size"/> raw bytes whose meaning the core's <see cref="InputLayout"/> gives (the
/// button bitmask of each port, the reset / power request flags, and system extras such as the NES light gun). Movies, netplay
/// and rollback store and send frames without knowing what is in them. A frame of zeros is "nothing pressed".
/// For the NES the bytes are exactly <see cref="PortInput"/>'s serialisation (<see cref="PortInput.ToFrame"/>), so NES movies
/// and netplay datagrams are unchanged. 12 bytes hold every planned system: Super NES 5 ports x 2 bytes + flags, GBA 2 + flags.
/// </summary>
public struct InputFrame : IEquatable<InputFrame>
{
    public const int Size = 12;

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

    /// <summary>A frame from <see cref="Size"/> raw bytes.</summary>
    public static InputFrame ReadFrom(ReadOnlySpan<byte> src)
    {
        var f = new InputFrame();
        src[..Size].CopyTo(f._b);
        return f;
    }

    public readonly bool IsEmpty => ((ReadOnlySpan<byte>)_b).IndexOfAnyExcept((byte)0) < 0;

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
