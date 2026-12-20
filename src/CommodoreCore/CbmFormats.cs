using System.Buffers.Binary;
using System.Text;

namespace CommodoreCore;

/// <summary>A program file: its load address (the first two bytes of a .prg) and the bytes that follow.</summary>
public sealed record CbmProgram(string Name, ushort LoadAddress, byte[] Data)
{
    /// <summary>The address after the last byte.</summary>
    public int End => LoadAddress + Data.Length;

    /// <summary>Reads a .prg / .p00 file (a .p00's 26-byte "C64File" header is skipped; its name is used).</summary>
    public static CbmProgram FromPrg(string name, ReadOnlySpan<byte> file)
    {
        if (file.Length >= 28 && file[..7].SequenceEqual("C64File"u8))
        {
            name = Petscii.ToText(file.Slice(8, 16));
            file = file[26..];
        }
        if (file.Length < 2) throw new InvalidDataException("A program file needs at least its 2-byte load address");
        int len = Math.Min(file.Length - 2, 0x10000 - BinaryPrimitives.ReadUInt16LittleEndian(file));
        return new(name, BinaryPrimitives.ReadUInt16LittleEndian(file), file.Slice(2, Math.Max(0, len)).ToArray());
    }
}

/// <summary>PETSCII text helpers (the character codes of the Programmer's Reference Guides' appendix).</summary>
public static class Petscii
{
    /// <summary>File-name bytes to text: letters and digits as ASCII, shifted-space padding (A0h) dropped.</summary>
    public static string ToText(ReadOnlySpan<byte> name)
    {
        var sb = new StringBuilder();
        foreach (byte b in name)
        {
            if (b is 0xA0 or 0) break;
            sb.Append(b is >= 0x20 and < 0x7F ? (char)b : b is >= 0xC1 and <= 0xDA ? (char)(b - 0x80) : '?');
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Text to PETSCII for names and typing (upper-case letters, the ASCII punctuation PETSCII shares).</summary>
    public static byte[] FromText(string text)
    {
        var b = new byte[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            char c = char.ToUpperInvariant(text[i]);
            b[i] = c is >= ' ' and <= ']' ? (byte)c : c == '\n' ? (byte)13 : (byte)'?';
        }
        return b;
    }

    /// <summary>A file name matches a pattern with the DOS's wildcards (* ends the comparison, ? matches one character).</summary>
    public static bool Matches(string name, string pattern)
    {
        for (int i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '*') return true;
            if (i >= name.Length) return false;
            if (pattern[i] != '?' && char.ToUpperInvariant(pattern[i]) != char.ToUpperInvariant(name[i])) return false;
        }
        return pattern.Length == name.Length;
    }
}

/// <summary>
/// A .t64 tape archive (the "C64S tape image" format as its documentation describes it): a 64-byte header with the entry
/// counts and the tape name, 32-byte directory entries (type, C64 file type, start and end address, offset of the data in the
/// file, 16-byte name). Many files carry a wrong end address; the data's length is taken from the next entry's offset or the
/// file's end instead.
/// </summary>
public static class T64
{
    public static bool IsT64(ReadOnlySpan<byte> file) => file.Length >= 64 && !TapImage.IsTap(file) && (file[..3].SequenceEqual("C64"u8) || file[..7].SequenceEqual("C64S ta"u8));

    public static List<CbmProgram> Read(ReadOnlySpan<byte> file)
    {
        if (!IsT64(file)) throw new InvalidDataException("Not a .t64 tape archive");
        int max = Math.Max(1, (int)BinaryPrimitives.ReadUInt16LittleEndian(file[0x22..]));
        var entries = new List<(int Offset, ushort Start, string Name)>();
        for (int i = 0; i < max && 0x40 + (i + 1) * 32 <= file.Length; i++)
        {
            var e = file.Slice(0x40 + i * 32, 32);
            if (e[0] == 0) continue; // free slot
            int offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[8..]);
            if (offset <= 0 || offset >= file.Length) continue;
            entries.Add((offset, BinaryPrimitives.ReadUInt16LittleEndian(e[2..]), Petscii.ToText(e.Slice(16, 16))));
        }
        var offsets = entries.Select(e => e.Offset).Order().ToList();
        var list = new List<CbmProgram>();
        foreach (var e in entries)
        {
            int next = offsets.FirstOrDefault(o => o > e.Offset, file.Length);
            int len = Math.Min(next - e.Offset, 0x10000 - e.Start);
            list.Add(new(e.Name, e.Start, file.Slice(e.Offset, len).ToArray()));
        }
        if (list.Count == 0) throw new InvalidDataException("The .t64 archive holds no files");
        return list;
    }
}

/// <summary>
/// A .tap tape image ("C64-TAPE-RAW", documented with the format): a 20-byte header (signature, version, the machine at byte 13
/// in later files, data length) and one byte per pulse: the time between two falling edges of the cassette's read line in units
/// of 8 machine cycles. A zero byte is a pause: in version 0 longer than 255 units, in version 1 followed by its length in
/// cycles (24 bits). <see cref="Pulses"/> holds every pulse in cycles.
/// </summary>
public sealed class TapImage
{
    public readonly int[] Pulses;
    public readonly int Version;

    public static bool IsTap(ReadOnlySpan<byte> file) => file.Length >= 20 && file[..12].SequenceEqual("C64-TAPE-RAW"u8) || file.Length >= 20 && file[..12].SequenceEqual("C16-TAPE-RAW"u8);

    public TapImage(ReadOnlySpan<byte> file)
    {
        if (!IsTap(file)) throw new InvalidDataException("Not a .tap tape image");
        Version = file[12];
        int len = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(file[16..]), (uint)(file.Length - 20));
        var data = file.Slice(20, len);
        var pulses = new List<int>(data.Length);
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] != 0) { pulses.Add(data[i] * 8); continue; }
            if (Version >= 1 && i + 3 < data.Length)
            {
                pulses.Add(Math.Max(8, data[i + 1] | data[i + 2] << 8 | data[i + 3] << 16));
                i += 3;
            }
            else pulses.Add(256 * 8);
        }
        Pulses = pulses.ToArray();
    }
}

/// <summary>
/// The cassette's "standard" encoding as the Commodore KERNAL writes it (documented in the Programmer's Reference Guides and
/// codebase64's tape articles): pulses of three lengths (short, medium, long); a byte is a "new byte" marker (long, medium) then
/// 8 data bits (0 = short + medium, 1 = medium + short) and an odd-parity bit; a block is a leader of short pulses, a countdown
/// (89h..81h, the repeat 09h..01h), the data and an XOR checksum. The header block is 192 bytes: type (1 relocatable program,
/// 3 absolute program, 4 data header, 5 end of tape), start and end address, 16-character name.
/// <para>The built-in firmware's LOAD decodes these pulses here (BeamRacer's KERNAL does not read the tape bit by bit), then
/// moves the tape to the end of the program's blocks so a turbo loader the program starts reads the real pulses on.</para>
/// </summary>
public static class CbmTapeDecoder
{
    /// <summary>A decoded block: its bytes (without countdown and checksum) and the pulse index after it.</summary>
    public readonly record struct Block(byte[] Data, int End, bool Repeat);

    /// <summary>Finds and decodes the next block starting at pulse <paramref name="from"/>; null when none can be decoded before
    /// the tape ends. The thresholds are in TAP units (both machines run near 1 MHz).</summary>
    public static Block? NextBlock(int[] pulses, int from, int maxBytes = 0x10000)
    {
        int i = from;
        while (i < pulses.Length)
        {
            // a leader: at least 32 short pulses
            int run = 0;
            while (i < pulses.Length && Kind(pulses[i]) == 0) { run++; i++; }
            if (run < 32) { i++; continue; }
            var bytes = new List<byte>();
            int p = i;
            while (bytes.Count < maxBytes + 10)
            {
                if (!ReadByte(pulses, ref p, out byte b, out bool end)) break;
                bytes.Add(b);
                if (end) break;
            }
            if (bytes.Count < 10) { i = Math.Max(p, i + 1); continue; }
            bool repeat = bytes[0] == 0x09;
            if (bytes[0] is not (0x89 or 0x09)) { i = Math.Max(p, i + 1); continue; }
            // countdown 9 bytes, data, checksum
            var data = bytes.Skip(9).ToArray();
            if (data.Length < 2) { i = p; continue; }
            byte sum = 0;
            for (int k = 0; k < data.Length - 1; k++) sum ^= data[k];
            if (sum != data[^1]) { i = p; continue; }
            return new Block(data[..^1], p, repeat);
        }
        return null;
    }

    // pulse classes by length in cycles: short ~ 2840/8 = 0x30 units (about 360 cycles), medium ~ 0x42 units, long ~ 0x56 units
    static int Kind(int cycles) => cycles < 432 ? 0 : cycles < 592 ? 1 : cycles < 800 ? 2 : 3;

    static bool ReadByte(int[] pulses, ref int p, out byte value, out bool end)
    {
        value = 0;
        end = false;
        // byte marker: long + medium (long + short ends the block's data)
        while (p + 1 < pulses.Length && Kind(pulses[p]) != 2) { if (Kind(pulses[p]) == 3) return false; p++; }
        if (p + 1 >= pulses.Length) return false;
        int second = Kind(pulses[p + 1]);
        if (second == 0) { end = true; p += 2; return false; }
        if (second != 1) return false;
        p += 2;
        int parity = 1;
        for (int bit = 0; bit < 9; bit++)
        {
            if (p + 1 >= pulses.Length) return false;
            int a = Kind(pulses[p]), b = Kind(pulses[p + 1]);
            p += 2;
            int v;
            if (a == 0 && b == 1) v = 0;
            else if (a == 1 && b == 0) v = 1;
            else return false;
            if (bit < 8) { value |= (byte)(v << bit); parity ^= v; }
        }
        // the block's end: a long + short marker or the next leader; peek it
        if (p + 1 < pulses.Length && Kind(pulses[p]) == 2 && Kind(pulses[p + 1]) == 0) { end = true; p += 2; }
        else if (p < pulses.Length && Kind(pulses[p]) == 0) end = true;
        return true;
    }

    /// <summary>A program from the tape: the next header block with a program type, then its data block (the first copy that
    /// decodes; the repeat is the fallback). Returns the program and the pulse index after its last block (the repeat's end, as
    /// the KERNAL leaves the tape), or null.</summary>
    public static (CbmProgram Program, int End)? LoadProgram(int[] pulses, int from, string pattern)
    {
        int i = from;
        while (true)
        {
            var h = NextBlock(pulses, i, 192);
            if (h == null) return null;
            i = h.Value.End;
            var hd = h.Value.Data;
            if (hd.Length < 21) continue;
            if (hd[0] == 5) return null; // end-of-tape marker
            if (hd[0] is not (1 or 3)) continue;
            string name = Petscii.ToText(hd.AsSpan(5, 16));
            if (pattern.Length > 0 && !Petscii.Matches(name, pattern)) continue;
            ushort start = (ushort)(hd[1] | hd[2] << 8), end = (ushort)(hd[3] | hd[4] << 8);
            int len = end - start;
            if (len <= 0) continue;
            // skip the header's repeat, then the data block and its repeat
            byte[]? data = null;
            int at = i;
            for (int tries = 0; tries < 4; tries++)
            {
                var b = NextBlock(pulses, at, len);
                if (b == null) break;
                at = b.Value.End;
                if (b.Value.Data.Length == 192 && data == null) continue; // the header's repeat
                if (b.Value.Data.Length >= len && data == null) { data = b.Value.Data[..len]; continue; }
                if (data != null) break;
            }
            if (data == null) continue;
            return (new CbmProgram(name, start, data) { }, at);
        }
    }
}

/// <summary>
/// A .crt cartridge file ("C64 CARTRIDGE" or "VIC20 CARTRIDGE", the format's published description): a header with the hardware
/// type and the EXROM / GAME lines (0 = active), then CHIP packets, each a ROM (or RAM / flash) image with its bank number and
/// load address.
/// </summary>
public sealed class CrtFile
{
    public readonly record struct Chip(int Type, int Bank, ushort Address, byte[] Data);

    public readonly int Hardware;
    public readonly bool ExromActive, GameActive;
    public readonly string Name;
    public readonly bool Vic20;
    public readonly List<Chip> Chips = [];

    public static bool IsCrt(ReadOnlySpan<byte> file) => file.Length >= 0x40 && (file[..16].SequenceEqual("C64 CARTRIDGE   "u8) || file[..16].SequenceEqual("VIC20 CARTRIDGE "u8));

    public CrtFile(ReadOnlySpan<byte> file)
    {
        if (!IsCrt(file)) throw new InvalidDataException("Not a .crt cartridge file");
        Vic20 = file[0] == 'V';
        int head = (int)BinaryPrimitives.ReadUInt32BigEndian(file[0x10..]);
        if (head < 0x40 || head > file.Length) head = 0x40;
        Hardware = BinaryPrimitives.ReadUInt16BigEndian(file[0x16..]);
        ExromActive = file[0x18] == 0;
        GameActive = file[0x19] == 0;
        Name = Encoding.ASCII.GetString(file.Slice(0x20, 32)).TrimEnd('\0', ' ');
        int p = head;
        while (p + 16 <= file.Length && file.Slice(p, 4).SequenceEqual("CHIP"u8))
        {
            int len = (int)BinaryPrimitives.ReadUInt32BigEndian(file[(p + 4)..]);
            int type = BinaryPrimitives.ReadUInt16BigEndian(file[(p + 8)..]);
            int bank = BinaryPrimitives.ReadUInt16BigEndian(file[(p + 10)..]);
            ushort addr = BinaryPrimitives.ReadUInt16BigEndian(file[(p + 12)..]);
            int size = BinaryPrimitives.ReadUInt16BigEndian(file[(p + 14)..]);
            if (size == 0) size = 0x10000;
            if (p + 16 + size > file.Length) size = file.Length - p - 16;
            if (size <= 0) break;
            Chips.Add(new Chip(type, bank, addr, file.Slice(p + 16, size).ToArray()));
            if (len < 16) break;
            p += len;
        }
        if (Chips.Count == 0) throw new InvalidDataException("The cartridge file holds no ROM");
    }
}
