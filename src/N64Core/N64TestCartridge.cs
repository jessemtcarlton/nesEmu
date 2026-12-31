using System.Buffers.Binary;

namespace N64Core;

/// <summary>
/// BeamRacer's own Nintendo 64 test cartridge (written here, free to share): a 2 MB image naming the game "N64TEST" (code "NT"),
/// an IPL3 area of zeros (no CIC the core knows: it starts the program itself) and a program at the entry that counts frames into
/// RDRAM at 7000h, then loops. It draws nothing. The selftests and the state checks run it where no game may be used. With
/// <c>io</c> the program also keeps the AI's DMA going (sound from RDRAM 6000h) and reads controller 1 through the SI and the
/// PIF over and over (the command block at RDRAM 5000h, the reply at 5040h), so that the pad and the sound reach the state.
/// </summary>
public static class N64TestCartridge
{
    /// <summary>The cartridge image in big-endian (.z64) byte order.</summary>
    public static byte[] Build(string code = "NT", bool io = false)
    {
        ArgumentNullException.ThrowIfNull(code);
        var rom = new byte[0x200000];
        BinaryPrimitives.WriteUInt32BigEndian(rom, 0x80371240);
        BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(8), 0x80001000); // the entry point
        "N64TEST             "u8.ToArray().CopyTo(rom, 0x20);
        rom[0x3B] = (byte)'N'; rom[0x3C] = (byte)code[0]; rom[0x3D] = (byte)code[1]; rom[0x3E] = (byte)'E';
        for (int i = 0x1000; i < rom.Length; i += 8) BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(i), 0x1000FFFF); // beq zero, zero, -1
        // lui t0, 8000h; lw t1, 7000h(t0); addiu t1, t1, 1; sw t1, 7000h(t0); beq zero, zero, -4; nop
        uint[] prog = io ? IoProgram : [0x3C088000, 0x8D097000, 0x25290001, 0xAD097000, 0x1000FFFC, 0];
        for (int i = 0; i < prog.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(0x1000 + i * 4), prog[i]);
        return rom;
    }

    /// <summary>
    /// The program with I/O. Set-up: t0 = 80000000h, t2 = the AI (A4500000h), t4 = the SI (A4800000h); AI_DRAM_ADDR 6000h,
    /// AI_DACRATE 3F5h, AI_BITRATE 0Fh, AI_CONTROL 1; the PIF command block at 5000h (FF 01 04 01: read controller 1, four reply
    /// bytes FF, FE: end, the last byte 01: run the joybus). Loop: the counter at 7000h + 1; if AI_STATUS is not full, AI_LEN
    /// 800h; if the SI is idle, SI_DRAM_ADDR 5000h, SI_PIF_ADDR_WR64B 1FC007C0h, wait for the SI, SI_DRAM_ADDR 5040h,
    /// SI_PIF_ADDR_RD64B 1FC007C0h. (n64brew "Audio Interface", "Serial Interface", "PIF-NUS".)
    /// </summary>
    static readonly uint[] IoProgram =
    [
        0x3C088000, 0x3C0AA450, 0x3C0CA480, 0x340B6000, 0xAD4B0000, 0x340B03F5, 0xAD4B0010, 0x340B000F,
        0xAD4B0014, 0x340B0001, 0xAD4B0008, 0x3C0BFF01, 0x356B0401, 0xAD0B5000, 0x240BFFFF, 0xAD0B5004,
        0x3C0BFE00, 0xAD0B5008, 0xAD00500C, 0xAD005010, 0xAD005014, 0xAD005018, 0xAD00501C, 0xAD005020,
        0xAD005024, 0xAD005028, 0xAD00502C, 0xAD005030, 0xAD005034, 0xAD005038, 0x340B0001, 0xAD0B503C,
        0x8D097000, 0x25290001, 0xAD097000, 0x8D4B000C, 0x05600003, 0x00000000, 0x340B0800, 0xAD4B0004,
        0x8D8B0018, 0x316B0003, 0x1560FFF5, 0x00000000, 0x340B5000, 0xAD8B0000, 0x3C0B1FC0, 0x356B07C0,
        0xAD8B0010, 0x8D8B0018, 0x316B0003, 0x1560FFFD, 0x00000000, 0x340B5040, 0xAD8B0000, 0x3C0B1FC0,
        0x356B07C0, 0xAD8B0004, 0x1000FFE5, 0x00000000,
    ];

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
