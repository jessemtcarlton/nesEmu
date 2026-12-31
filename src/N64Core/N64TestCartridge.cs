using System.Buffers.Binary;

namespace N64Core;

/// <summary>
/// BeamRacer's own Nintendo 64 test cartridge (written here, free to share): a 2 MB image naming the game "N64TEST" (code "NT"),
/// an IPL3 area of zeros (no CIC the core knows: it starts the program itself) and a program at the entry that counts frames into
/// RDRAM at 7000h, then loops. It draws nothing. The selftests and the state checks run it where no game may be used.
/// </summary>
public static class N64TestCartridge
{
    /// <summary>The cartridge image in big-endian (.z64) byte order.</summary>
    public static byte[] Build(string code = "NT")
    {
        ArgumentNullException.ThrowIfNull(code);
        var rom = new byte[0x200000];
        BinaryPrimitives.WriteUInt32BigEndian(rom, 0x80371240);
        BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(8), 0x80001000); // the entry point
        "N64TEST             "u8.ToArray().CopyTo(rom, 0x20);
        rom[0x3B] = (byte)'N'; rom[0x3C] = (byte)code[0]; rom[0x3D] = (byte)code[1]; rom[0x3E] = (byte)'E';
        for (int i = 0x1000; i < rom.Length; i += 8) BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(i), 0x1000FFFF); // beq zero, zero, -1
        // lui t0, 8000h; lw t1, 7000h(t0); addiu t1, t1, 1; sw t1, 7000h(t0); beq zero, zero, -4; nop
        uint[] prog = [0x3C088000, 0x8D097000, 0x25290001, 0xAD097000, 0x1000FFFC, 0];
        for (int i = 0; i < prog.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(0x1000 + i * 4), prog[i]);
        return rom;
    }

    /// <summary>The same image in another byte order: .v64 (byte-swapped halfwords) or .n64 (little-endian words).</summary>
    public static byte[] InOrder(byte[] z64, bool wordSwapped)
    {
        ArgumentNullException.ThrowIfNull(z64);
        var r = new byte[z64.Length];
        for (int i = 0; i + 3 < z64.Length; i += 4)
        {
            if (wordSwapped) { r[i] = z64[i + 3]; r[i + 1] = z64[i + 2]; r[i + 2] = z64[i + 1]; r[i + 3] = z64[i]; }
            else { r[i] = z64[i + 1]; r[i + 1] = z64[i]; r[i + 2] = z64[i + 3]; r[i + 3] = z64[i + 2]; }
        }
        return r;
    }
}
