using System.Buffers.Binary;
using NesCore;

namespace AtariCore;

/// <summary>The cartridge boards of the 400/800/XL/XE this core maps (the .car header's type numbers).</summary>
public enum Atari8CartType
{
    None = 0,
    /// <summary>8 KB at A000h-BFFFh (the left slot).</summary>
    Standard8 = 1,
    /// <summary>16 KB at 8000h-BFFFh.</summary>
    Standard16 = 2,
    /// <summary>XEGS 32 / 64 / 128 KB: the last 8 KB fixed at A000h, a bank chosen by writing D5xxh at 8000h.</summary>
    Xegs32 = 12, Xegs64 = 13, Xegs128 = 14,
    /// <summary>8 KB in the 800's right slot (8000h-9FFFh).</summary>
    Right8 = 21,
}

/// <summary>
/// A computer cartridge: the image, its board and the bank register. Raw images (.rom / .bin) are told by size: 8 KB standard,
/// 16 KB standard, 32 / 64 / 128 KB XEGS. A .car file's 16-byte header ("CART", the type as a big-endian word, a checksum)
/// names the board; the types listed in <see cref="Atari8CartType"/> are built (others are refused with their number).
/// <para>Cartridge areas (Altirra Hardware Reference Manual, chapter 8): left A000h-BFFFh, right 8000h-9FFFh, the control area
/// D500h-D5FFh. The XEGS board is mapped as it is publicly described (bank = the value written to D5xxh, modulo the bank
/// count; unverified against a board).</para>
/// </summary>
public sealed class Atari8Cart
{
    [NonState] public readonly byte[] Rom;
    [NonState] public readonly Atari8CartType Type;
    public int Bank;
    /// <summary>The cartridge is switched off (XEGS boards with a high bit: not built; always on here).</summary>
    public bool Off;

    Atari8Cart(byte[] rom, Atari8CartType type)
    {
        Rom = rom;
        Type = type;
    }

    public static bool IsCar(ReadOnlySpan<byte> d) => d.Length >= 16 && d[0] == 'C' && d[1] == 'A' && d[2] == 'R' && d[3] == 'T';

    /// <summary>The cartridge in a file; throws for an unknown board.</summary>
    public static Atari8Cart Open(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (IsCar(file))
        {
            int type = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(4));
            var rom = file.AsSpan(16).ToArray();
            if (!Enum.IsDefined((Atari8CartType)type) || type == 0)
                throw new InvalidDataException($"This cartridge's board (.car type {type}) is not supported");
            return new Atari8Cart(rom, (Atari8CartType)type);
        }
        return file.Length switch
        {
            0x2000 => new Atari8Cart(file, Atari8CartType.Standard8),
            0x4000 => new Atari8Cart(file, Atari8CartType.Standard16),
            0x8000 => new Atari8Cart(file, Atari8CartType.Xegs32),
            0x10000 => new Atari8Cart(file, Atari8CartType.Xegs64),
            0x20000 => new Atari8Cart(file, Atari8CartType.Xegs128),
            _ => throw new InvalidDataException($"A {file.Length}-byte file is not a cartridge this machine knows (8 or 16 KB, or a .car file)"),
        };
    }

    public bool MapsLeft => Type is not Atari8CartType.Right8 && !Off;
    public bool MapsRight => Type is Atari8CartType.Standard16 or Atari8CartType.Right8 or Atari8CartType.Xegs32 or Atari8CartType.Xegs64 or Atari8CartType.Xegs128 && !Off;

    int Banks => Math.Max(1, Rom.Length / 0x2000);

    /// <summary>A read at A000h-BFFFh.</summary>
    public byte ReadLeft(int a) => Type switch
    {
        Atari8CartType.Standard8 => At(a & 0x1FFF),
        Atari8CartType.Standard16 => At(0x2000 + (a & 0x1FFF)),
        _ => At((Banks - 1) * 0x2000 + (a & 0x1FFF)),
    };

    /// <summary>A read at 8000h-9FFFh.</summary>
    public byte ReadRight(int a) => Type switch
    {
        Atari8CartType.Standard16 or Atari8CartType.Right8 => At(a & 0x1FFF),
        _ => At(Bank % Banks * 0x2000 + (a & 0x1FFF)),
    };

    byte At(int o) => (uint)o < (uint)Rom.Length ? Rom[o] : (byte)0xFF;

    /// <summary>A write to the control area D500h-D5FFh.</summary>
    public void WriteControl(int a, byte v)
    {
        if (Type is Atari8CartType.Xegs32 or Atari8CartType.Xegs64 or Atari8CartType.Xegs128) Bank = v % Banks;
    }

    public void Reset() => Bank = 0;
}
