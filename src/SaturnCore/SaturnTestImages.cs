using System.Buffers.Binary;

namespace SaturnCore;

/// <summary>
/// BeamRacer's own Saturn test images (written here, free to share), for the selftests and the state checks where no Sega code
/// may be used: a 512 KB "BIOS" that is only a program counting in high work RAM at <see cref="CounterAddress"/> (the SH-2's
/// reset vectors at 0 point at it), and a small disc (.iso, 2048-byte sectors) whose first sector starts "SEGA SEGASATURN " so
/// the apps take it for a Saturn disc. The program ignores the disc; neither is a Sega BIOS or a game.
/// </summary>
public static class SaturnTestImages
{
    /// <summary>Where the program counts (a 32-bit big-endian word in high work RAM, 06004000h).</summary>
    public const uint CounterAddress = 0x06004000;

    /// <summary>The test BIOS image (its CRC is none of the known images').</summary>
    public static byte[] Bios()
    {
        var rom = new byte[SaturnBios.Size];
        BinaryPrimitives.WriteUInt32BigEndian(rom, 0x00000100); // the power-on PC
        BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(4), 0x06100000); // the power-on stack: the top of high work RAM
        // 100h: mov.l @(110h),r1; loop: mov.l @r1,r0; add #1,r0; mov.l r0,@r1; bra loop; nop; (the constant at 110h)
        ushort[] code = [0xD103, 0x6012, 0x7001, 0x2102, 0xAFFB, 0x0009, 0x0009, 0x0009];
        for (int i = 0; i < code.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(rom.AsSpan(0x100 + 2 * i), code[i]);
        BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(0x110), CounterAddress);
        "BeamRacer Saturn test BIOS: not a Sega BIOS"u8.CopyTo(rom.AsSpan(0x200));
        return rom;
    }

    /// <summary>The test disc as an .iso image (<paramref name="sectors"/> sectors of 2048 bytes; the first with the Saturn
    /// header's hardware identifier, the title "BEAMRACER TEST" and the area symbols "JTUE").</summary>
    public static byte[] DiscIso(int sectors = 32)
    {
        var iso = new byte[Math.Max(sectors, 17) * 2048];
        "SEGA SEGASATURN "u8.CopyTo(iso);
        "SEGA TP T-000   "u8.CopyTo(iso.AsSpan(0x10));
        "T-000     "u8.CopyTo(iso.AsSpan(0x20));
        "JTUE      "u8.CopyTo(iso.AsSpan(0x40));
        "BEAMRACER TEST"u8.CopyTo(iso.AsSpan(0x60));
        return iso;
    }

    /// <summary>The counter of <see cref="Bios"/>'s program in a running Saturn.</summary>
    public static uint Counter(Saturn saturn)
    {
        ArgumentNullException.ThrowIfNull(saturn);
        return BinaryPrimitives.ReadUInt32BigEndian(saturn.Machine.HighWram.AsSpan((int)(CounterAddress & (SaturnBus.WramSize - 1))));
    }
}
