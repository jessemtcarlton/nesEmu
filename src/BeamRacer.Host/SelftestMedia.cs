namespace NesEmu;

/// <summary>Small generated files the desktop apps' selftests open (written by the tests, never shipped as data).</summary>
public static class SelftestMedia
{
    /// <summary>A small NSFe: 2A03 + VRC6, three labelled tracks ("Low", "Middle", "High"), "Selftest Tune" by NesEmu; the first
    /// track 3 s long, the others of no stated length.</summary>
    public static byte[] Nsfe()
    {
        // init: pulse 1 + VRC6 pulse/saw with a song-dependent pitch; play: no-op
        byte[] init =
        {
            0x0A, 0x0A, 0x0A, 0x69, 0x40, 0x85, 0x00,       // ASL x3; ADC #$40; STA $00
            0xA9, 0xBF, 0x8D, 0x00, 0x40, 0xA5, 0x00, 0x8D, 0x02, 0x40, 0xA9, 0x08, 0x8D, 0x03, 0x40, // pulse 1
            0xA9, 0x2F, 0x8D, 0x00, 0x90, 0xA5, 0x00, 0x8D, 0x01, 0x90, 0xA9, 0x81, 0x8D, 0x02, 0x90, // VRC6 pulse 1
            0xA9, 0x18, 0x8D, 0x00, 0xB0, 0xA9, 0x80, 0x8D, 0x01, 0xB0, 0xA9, 0x82, 0x8D, 0x02, 0xB0, // VRC6 saw
            0x60,
        };
        var data = new byte[0x200];
        init.CopyTo(data, 0);
        data[0x100] = 0x60;
        var ms = new MemoryStream();
        ms.Write("NSFE"u8);
        ms.Write(NesCore.Nsf.NsfFile.Chunk("INFO", new byte[] { 0x00, 0x80, 0x00, 0x80, 0x00, 0x81, 0x00, (byte)NesCore.Nsf.NsfChips.Vrc6, 3, 0 }));
        ms.Write(NesCore.Nsf.NsfFile.Chunk("DATA", data));
        ms.Write(NesCore.Nsf.NsfFile.Chunk("auth", "Selftest Tune\0NesEmu\02026 public domain\0selftest\0"u8));
        ms.Write(NesCore.Nsf.NsfFile.Chunk("tlbl", "Low\0Middle\0High\0"u8));
        ms.Write(NesCore.Nsf.NsfFile.Chunk("time", BitConverter.GetBytes(3000).Concat(BitConverter.GetBytes(-1)).ToArray()));
        ms.Write(NesCore.Nsf.NsfFile.Chunk("NEND", ReadOnlySpan<byte>.Empty));
        return ms.ToArray();
    }
}
