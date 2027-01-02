using System.Buffers.Binary;

namespace N64Core;

/// <summary>
/// The file system of an empty Controller Pak, as a new pak comes formatted (n64brew "Controller Pak/Filesystem"): page 0
/// holds the ID block four times (at 20h, 60h, 80h and C0h: a serial number, the device id with bit 0 set, one 32 KB bank
/// and the two checksums), pages 1 and 2 the page table and its copy (pages 0-4 reserved, 5-127 free, the 8-bit sum of
/// the entries in byte 1), pages 3 and 4 the note table (16 empty entries, zero) and the rest free pages.
/// <para>A pak left all zero is not formatted: games show "corrupt Controller Pak" or their repair screen at boot (Army Men:
/// Sarge's Heroes stops there). The serial is a fixed pattern, so every run is the same; the page only asks that it be
/// unique among the paks a console sees. docs/cleanroom/N64.md.</para>
/// </summary>
public static class ControllerPakFormat
{
    /// <summary>The ID block's offsets in page 0.</summary>
    static readonly int[] IdBlocks = [0x20, 0x60, 0x80, 0xC0];

    /// <summary>An empty, formatted 32 KB pak.</summary>
    public static byte[] Empty { get; } = Build();

    static byte[] Build()
    {
        var pak = new byte[Pif.PakSize];
        Span<byte> id = stackalloc byte[32];
        for (int i = 0; i < 24; i++) id[i] = (byte)(0x42 + i * 7); // the serial: BeamRacer's own fixed pattern
        id[0x19] = 0x01; // device id: a Controller Pak
        id[0x1A] = 0x01; // one 32 KB bank
        int sum = 0;
        for (int i = 0; i < 0x1C; i += 2) sum += BinaryPrimitives.ReadUInt16BigEndian(id[i..]);
        ushort c1 = (ushort)sum;
        BinaryPrimitives.WriteUInt16BigEndian(id[0x1C..], c1);
        BinaryPrimitives.WriteUInt16BigEndian(id[0x1E..], (ushort)(0xFFF2 - c1));
        foreach (int at in IdBlocks) id.CopyTo(pak.AsSpan(at));
        for (int table = 1; table <= 2; table++)
        {
            var page = pak.AsSpan(table * 0x100, 0x100);
            for (int p = 5; p < 128; p++) BinaryPrimitives.WriteUInt16BigEndian(page[(p * 2)..], 3); // free
            int s = 0;
            for (int i = 2; i < 0x100; i++) s += page[i];
            page[1] = (byte)s;
        }
        return pak;
    }

    /// <summary>Formats each of the four paks in <paramref name="paks"/> (32 KB each).</summary>
    public static void FormatAll(Span<byte> paks)
    {
        for (int p = 0; p + Pif.PakSize <= paks.Length; p += Pif.PakSize) Empty.CopyTo(paks[p..]);
    }

    /// <summary>True when the pak holds nothing a game wrote: all zero (builds before the format) or the empty format.</summary>
    public static bool IsBlank(ReadOnlySpan<byte> pak) => pak.IndexOfAnyExcept((byte)0) < 0 || pak.SequenceEqual(Empty);
}
