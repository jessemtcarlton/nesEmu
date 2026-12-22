namespace AtariCore;

/// <summary>
/// Picks a 2600 cartridge's bank-switching scheme from its size and from the hotspot accesses its code makes (an absolute
/// LDA / STA / BIT / NOP of a scheme's switch address, Tigervision's STA $3F, Activision's code in D000h-DFFFh). A Superchip is
/// recognised by its RAM area: the first 256 bytes of every 4 KB bank filled with one value.
/// </summary>
public static class Detect2600
{
    public static (Scheme2600 Scheme, bool SuperChip) Detect(ReadOnlySpan<byte> rom)
    {
        int n = rom.Length;
        if (Cart2600.IsArImage(n)) return (Scheme2600.AR, false);
        if (n <= 2048) return (IsCommavid(rom) ? Scheme2600.CV : Scheme2600.K2, false);
        // a 4 KB Commavid image carries the RAM's 2 KB (blank) in front of the ROM
        if (n == 4096) return (IsCommavid(rom) && Constant(rom[..2048]) ? Scheme2600.CV : Scheme2600.K4, false);
        if (n is >= 10240 and <= 10496) return (Scheme2600.Dpc, false);
        if (n == 12288) return (Scheme2600.FA, false);
        if (n == 8192)
        {
            int f8 = HotspotRefs(rom, 0xFF8, 0xFF9);
            if (IsE0(rom)) return (Scheme2600.E0, false);
            // M-Network's 8 KB games: E7 with the ROM banks numbered 4-6
            if (f8 == 0 && HotspotRefs(rom, 0xFE4, 0xFE7) > 1 && HotspotRefs(rom, 0xFEC, 0xFF7) == 0) return (Scheme2600.E7, false);
            if (Count(rom, 0x85, 0x3E) > 0 && Count(rom, 0x85, 0x3F) > 0 && f8 == 0) return (Scheme2600.F3E, false);
            if (Count(rom, 0x85, 0x3F) > 1 && f8 == 0) return (Scheme2600.F3F, false);
            if (RefsTo(rom, 0x0220) + RefsTo(rom, 0x0240) > 0) return (Scheme2600.UA, false);
            if (RefsTo(rom, 0x0800) + RefsTo(rom, 0x0840) > 0 && HotspotRefs(rom, 0xFF8, 0xFF9) == 0) return (Scheme2600.E0840, false);
            // Activision's FE games never touch the F8 hotspots; their vectors point into D000h-DFFFh or F000h-FFFFh
            if (f8 == 0 && ((rom[0x1FFD] & 0xE0) == 0xC0 || IsActivision(rom))) return (Scheme2600.FE, false);
            return (Scheme2600.F8, SuperChip(rom));
        }
        if (n == 16384)
        {
            if (Count(rom, 0x85, 0x3E) > 0 && Count(rom, 0x85, 0x3F) > 0) return (Scheme2600.F3E, false);
            if (Count(rom, 0x85, 0x3F) > 1 && HotspotRefs(rom, 0xFF6, 0xFF9) == 0) return (Scheme2600.F3F, false);
            if (HotspotRefs(rom, 0xFE0, 0xFE7) > 1 && HotspotRefs(rom, 0xFF6, 0xFF9) == 0) return (Scheme2600.E7, false);
            return (Scheme2600.F6, SuperChip(rom));
        }
        if (n == 32768)
        {
            if (Count(rom, 0x85, 0x3E) > 0 && Count(rom, 0x85, 0x3F) > 0) return (Scheme2600.F3E, false);
            if (Count(rom, 0x85, 0x3F) > 1 && HotspotRefs(rom, 0xFF4, 0xFFB) == 0) return (Scheme2600.F3F, false);
            if (SbRefs(rom) > 2 && HotspotRefs(rom, 0xFF4, 0xFFB) == 0) return (Scheme2600.SB, false);
            return (Scheme2600.F4, SuperChip(rom));
        }
        if (n == 65536)
        {
            if (Count(rom, 0x85, 0x3E) > 0 && Count(rom, 0x85, 0x3F) > 0) return (Scheme2600.F3E, false);
            if (Count(rom, 0x85, 0x3F) > 1 && HotspotRefs(rom, 0xFE0, 0xFEF) == 0) return (Scheme2600.F3F, false);
            if (X07Refs(rom) > 0) return (Scheme2600.X07, false);
            if (SbRefs(rom) > 2 && HotspotRefs(rom, 0xFE0, 0xFEF) == 0) return (Scheme2600.SB, false);
            return (Scheme2600.EF, SuperChip(rom));
        }
        if (Count(rom, 0x85, 0x3E) > 0) return (Scheme2600.F3E, false);
        if (Count(rom, 0x85, 0x3F) > 1) return (Scheme2600.F3F, false);
        return (Scheme2600.SB, false);
    }

    /// <summary>Sizes the 2600 accepts (bigger ones are 3E / 3F / SB images up to 512 KB).</summary>
    public static bool PlausibleSize(long n) => n is > 0 and <= 512 * 1024 && (n <= 4096 || n % 1024 == 0 || n is >= 10240 and <= 10496
        || Cart2600.IsArImage(n));

    static int Count(ReadOnlySpan<byte> rom, byte a, byte b)
    {
        int c = 0;
        for (int i = 0; i + 1 < rom.Length; i++) if (rom[i] == a && rom[i + 1] == b) c++;
        return c;
    }

    /// <summary>An instruction with an absolute (or absolute indexed) operand, JMP excepted.</summary>
    static bool IsAbsOp(byte op) => (op & 0x1F) is 0x0C or 0x0D or 0x0E or 0x1C or 0x1D or 0x1E or 0x19 && op is not (0x4C or 0x6C);

    /// <summary>Parker Brothers' E0: the switching code sits in the slice that never moves (the last 1 KB), so the hotspot
    /// accesses are there.</summary>
    static bool IsE0(ReadOnlySpan<byte> rom)
    {
        Span<int> groups = stackalloc int[3];
        for (int i = rom.Length - 0x400; i + 2 < rom.Length; i++)
        {
            if (!IsAbsOp(rom[i])) continue;
            int addr = rom[i + 1] | rom[i + 2] << 8;
            if ((addr & 0x1000) != 0 && (addr & 0xFFF) is >= 0xFE0 and <= 0xFF7) groups[((addr & 0xFFF) - 0xFE0) >> 3]++;
        }
        int used = (groups[0] > 0 ? 1 : 0) + (groups[1] > 0 ? 1 : 0) + (groups[2] > 0 ? 1 : 0);
        return groups[0] + groups[1] + groups[2] >= 3 && used >= 2;
    }

    /// <summary>Absolute-addressing instructions on a cartridge address whose low 12 bits are in [lo, hi].</summary>
    static int HotspotRefs(ReadOnlySpan<byte> rom, int lo, int hi)
    {
        int c = 0;
        for (int i = 0; i + 2 < rom.Length; i++)
        {
            if (!IsAbsOp(rom[i])) continue;
            int addr = rom[i + 1] | rom[i + 2] << 8;
            if ((addr & 0x1000) == 0) continue;
            int a = addr & 0xFFF;
            if (a >= lo && a <= hi) c++;
        }
        return c;
    }

    /// <summary>Loads, stores and BITs of exactly <paramref name="target"/> (the UA and 0840 switch addresses).</summary>
    static int RefsTo(ReadOnlySpan<byte> rom, int target)
    {
        int c = 0;
        for (int i = 0; i + 2 < rom.Length; i++)
            if (rom[i] is 0xAD or 0x8D or 0x2C or 0x0C or 0xAE or 0xAC or 0x8E or 0x8C && (rom[i + 1] | rom[i + 2] << 8) == target) c++;
        return c;
    }

    static int SbRefs(ReadOnlySpan<byte> rom)
    {
        int c = 0;
        for (int i = 0; i + 2 < rom.Length; i++)
            if (rom[i] is 0xAD or 0x2C or 0x0C && ((rom[i + 1] | rom[i + 2] << 8) & 0x1800) == 0x0800) c++;
        return c;
    }

    static int X07Refs(ReadOnlySpan<byte> rom)
    {
        int c = 0;
        for (int i = 0; i + 2 < rom.Length; i++)
            if (rom[i] is 0xAD or 0x2C or 0x0C && ((rom[i + 1] | rom[i + 2] << 8) & 0x180F) == 0x080D) c++;
        return c;
    }

    /// <summary>Activision's 8 KB games call between the banks through the stack: JSR from the F000h bank (the first 4 KB) to
    /// D000h-DFFFh.</summary>
    static bool IsActivision(ReadOnlySpan<byte> rom)
    {
        int c = 0;
        for (int i = 0; i + 2 < 4096; i++)
            if (rom[i] == 0x20 && (rom[i + 2] & 0xF0) == 0xD0) c++;
        return c > 2;
    }

    /// <summary>Commavid: code that stores into the RAM's write window (1400h-17FFh) of a 2 or 4 KB image.</summary>
    static bool IsCommavid(ReadOnlySpan<byte> rom) => StoresToRam(rom);

    static bool StoresToRam(ReadOnlySpan<byte> rom)
    {
        int c = 0;
        for (int i = 0; i + 2 < rom.Length; i++)
            if (rom[i] is 0x8D or 0x9D or 0x99 && ((rom[i + 1] | rom[i + 2] << 8) & 0x1C00) == 0x1400 && (rom[i + 2] & 0x10) != 0) c++;
        return c > 5;
    }

    static bool Constant(ReadOnlySpan<byte> d)
    {
        foreach (var b in d) if (b != d[0]) return false;
        return true;
    }

    /// <summary>A Superchip: its RAM's write port (x000h-x07Fh) stored to often, or its area blank in every bank.</summary>
    static bool SuperChip(ReadOnlySpan<byte> rom)
    {
        int writes = 0;
        for (int i = 0; i + 2 < rom.Length; i++)
            if (rom[i] is 0x8D or 0x9D or 0x99 && (rom[i + 2] & 0x10) != 0 && (rom[i + 2] & 0x0F) == 0 && rom[i + 1] < 0x80) writes++;
        if (writes >= 16) return true;
        for (int b = 0; b + 4096 <= rom.Length; b += 4096)
        {
            byte v = rom[b];
            for (int i = 1; i < 256; i++) if (rom[b + i] != v) return false;
        }
        return true;
    }
}
