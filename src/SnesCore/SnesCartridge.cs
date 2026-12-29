using System.Text;

namespace SnesCore;

/// <summary>How the cartridge's ROM is wired into the 24-bit address space.</summary>
public enum SnesMapping : byte { LoRom, HiRom, ExHiRom }

/// <summary>Enhancement chips found in cartridges. <see cref="None"/>, <see cref="Dsp"/> (the DSP-1, by BeamRacer's own
/// high-level replacement of its firmware, <see cref="SnesDsp1"/>), <see cref="Cx4"/> (<see cref="SnesCx4"/>) and
/// <see cref="SuperFx"/> (<see cref="SnesSuperFx"/>) and <see cref="Sa1"/> (<see cref="SnesSa1"/>) run; the rest are reported.</summary>
public enum SnesChip : byte
{
    None, Dsp, SuperFx, Obc1, Sa1, Sdd1, Srtc, Spc7110, St010, St018, Cx4, SuperGameBoy, Satellaview, SufamiTurbo, Other,
    /// <summary>The DSP-2 (Dungeon Master; the header says <see cref="Dsp"/>, the title tells).</summary>
    Dsp2,
}

/// <summary>Thrown by <see cref="SnesCartridge.Parse"/> for a game that needs an enhancement chip this core does not emulate.</summary>
public sealed class SnesUnsupportedChipException(SnesChip chip, string message) : NotSupportedException(message)
{
    public SnesChip Chip { get; private set; } = chip;
}

/// <summary>
/// A Super NES cartridge: the ROM (copier header removed), the internal header found by scoring the LoROM, HiROM and ExHiROM
/// header locations, the battery RAM, and the memory map built from them (fullsnes "Cartridge ROM Header", "LoROM / HiROM
/// Mapping"). The map is a table of 4 KiB pages over the whole 24-bit space.
/// </summary>
public sealed partial class SnesCartridge
{
    /// <summary>Page kinds of the cartridge map (<see cref="PageChip"/>: the enhancement chip's registers).</summary>
    public const byte PageNone = 0, PageRom = 1, PageSram = 2, PageChip = 3;

    public byte[] Rom { get; }
    /// <summary>Cartridge RAM (battery backed when <see cref="HasBattery"/>); empty when the board has none.</summary>
    public byte[] Sram { get; }
    public SnesMapping Mapping { get; }
    public string Title { get; }
    /// <summary>The header's speed bit: the game may switch the WS2 area to 3.58 MHz access with MEMSEL.</summary>
    public bool FastRom { get; }
    public bool HasBattery { get; }
    /// <summary>The header's country code says a 50 Hz console.</summary>
    public bool Pal { get; }
    public byte Country { get; }
    public SnesChip Chip { get; private set; }
    /// <summary>Offset of the internal header in the ROM (0x7FC0, 0xFFC0 or 0x40FFC0).</summary>
    public int HeaderOffset { get; }

    /// <summary>The 3 MiB "SpecialLoROM" board with a Data Pack slot (fullsnes "SNES Cart Data Pack Slots"): a LoROM header
    /// whose game code starts with "Z" (FFB2h) in an extended header (FFDAh = 33h).</summary>
    public bool SpecialLoRom => Mapping == SnesMapping.LoRom && HeaderOffset == 0x7FC0 && Rom.Length == 0x300000
        && Rom[HeaderOffset - 0x0E] == (byte)'Z' && Rom[HeaderOffset + 0x1A] == 0x33;

    /// <summary>Per 4 KiB page of the 24-bit space: kind and the byte offset of the page's start in ROM or SRAM.</summary>
    readonly byte[] _pageKind = new byte[4096];
    readonly int[] _pageBase = new int[4096];
    readonly int _romMask, _sramMask;

    SnesCartridge(byte[] rom, SnesMapping mapping, int headerOffset, int sramSize, bool battery)
    {
        Rom = rom; Mapping = mapping; HeaderOffset = headerOffset;
        Sram = new byte[sramSize];
        HasBattery = battery && sramSize > 0;
        Title = TitleAt(rom, headerOffset);
        byte mode = rom[headerOffset + 0x15];
        FastRom = (mode & 0x10) != 0;
        Country = rom[headerOffset + 0x19];
        Pal = Country is >= 0x02 and <= 0x0C or 0x11;
        Chip = SnesChip.None;
        _romMask = (int)(NextPow2((uint)rom.Length) - 1);
        _sramMask = sramSize == 0 ? 0 : (int)(NextPow2((uint)sramSize) - 1);
        BuildMap();
    }

    /// <summary>The cartridge of a game behind an add-on board (<see cref="SnesBoard"/>): the board maps everything, so the page
    /// table stays empty; this carries the title and the battery RAM.</summary>
    internal SnesCartridge(byte[] rom, string title, byte[] sram, bool battery)
    {
        Rom = rom; Title = title; Sram = sram; HasBattery = battery && sram.Length > 0;
        Mapping = SnesMapping.LoRom; HeaderOffset = -1; Country = 0;
    }

    static uint NextPow2(uint v)
    {
        uint p = 1;
        while (p < v) p <<= 1;
        return p;
    }

    static string TitleAt(byte[] rom, int h)
    {
        var sb = new StringBuilder(21);
        for (int i = 0; i < 21; i++)
        {
            byte c = rom[h + i];
            sb.Append(c is >= 0x20 and < 0x7F ? (char)c : ' ');
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Loads a ROM image (.sfc/.smc, with or without a 512-byte copier header). Throws <see cref="InvalidDataException"/>
    /// for something that is not a Super NES ROM and <see cref="SnesUnsupportedChipException"/> (a NotSupportedException) for a game that needs an
    /// enhancement chip.</summary>
    public static SnesCartridge Parse(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        byte[] rom = file;
        if ((file.Length & 0x3FF) == 0x200) rom = file.AsSpan(0x200).ToArray(); // SWC/UFO/etc. copier header
        if (rom.Length < 0x8000) throw new InvalidDataException("Too small for a Super NES ROM");
        if (rom.Length > 0x1000000) throw new InvalidDataException("Too large for a Super NES ROM");

        int best = -1, bestScore = int.MinValue;
        SnesMapping bestMap = SnesMapping.LoRom;
        foreach (var (off, map) in new[] { (0x7FC0, SnesMapping.LoRom), (0xFFC0, SnesMapping.HiRom), (0x40FFC0, SnesMapping.ExHiRom) })
        {
            if (off + 0x40 > rom.Length) continue;
            int s = Score(rom, off, map);
            if (s > bestScore) { bestScore = s; best = off; bestMap = map; }
        }
        if (best < 0) throw new InvalidDataException("No Super NES header found");

        byte chipset = rom[best + 0x16];
        int ramKb = rom[best + 0x18] is var r && r is > 0 and <= 8 ? 1 << r : 0;
        bool hasCoprocessor = (chipset & 0x0F) >= 3;
        bool battery = (chipset & 0x0F) is 0x02 or 0x05 or 0x06 or 0x09 or 0x0A;
        int sram = (chipset & 0x0F) is 0x01 or 0x02 || hasCoprocessor ? ramKb * 1024 : 0;
        bool st010 = (chipset & 0xF0) == 0xF0 && rom[best - 1] == 0x01 && !TitleAt(rom, best).Contains("MORITA", StringComparison.Ordinal);
        if (st010) { sram = 0x1000; battery = true; } // the ST010's own 4 KiB battery-backed RAM
        if (DetectChip(rom, best) == SnesChip.SuperFx) sram = SuperFxRamSize(rom, best); // SnesCartridge.SuperFx.cs
        var cart = new SnesCartridge(rom, bestMap, best, sram, battery);
        var chip = cart.Title.StartsWith("ADD-ON BASE CASSETE", StringComparison.Ordinal) ? SnesChip.SufamiTurbo : DetectChip(rom, best);
        if (chip == SnesChip.Dsp && OtherDsp(cart.Title) == "DSP-2")
        {
            cart.MapDsp2();
            return cart;
        }
        if (chip == SnesChip.Dsp && OtherDsp(cart.Title) is { } other)
            throw new SnesUnsupportedChipException(chip, $"\"{cart.Title}\" needs the {other} math coprocessor, which this Super NES core does not emulate yet");
        if (chip == SnesChip.St010 && !st010)
            throw new SnesUnsupportedChipException(chip, $"\"{cart.Title}\" needs the ST011 coprocessor, which this Super NES core does not emulate");
        if (chip is not (SnesChip.None or SnesChip.Dsp or SnesChip.Cx4 or SnesChip.St010 or SnesChip.SuperFx or SnesChip.Sa1))
            throw new SnesUnsupportedChipException(chip, $"\"{cart.Title}\" needs the {ChipName(chip)}, which this Super NES core does not emulate yet");
        if (chip == SnesChip.Dsp) cart.MapDsp();
        else if (chip == SnesChip.Cx4) cart.MapCx4();
        else if (chip == SnesChip.St010) cart.MapSt010();
        else if (chip == SnesChip.SuperFx) cart.MapSuperFx();
        else if (chip == SnesChip.Sa1) cart.MapSa1();
        return cart;
    }

    /// <summary>The DSP-n games that use a DSP-2, DSP-3 or DSP-4 (one game each, fullsnes "List of Games using that chips"; the
    /// header does not tell them from DSP-1 games): the chip's name, or null for a DSP-1 game.</summary>
    static string? OtherDsp(string title)
    {
        string t = title.ToUpperInvariant();
        if (t.Contains("DUNGEON MASTER", StringComparison.Ordinal)) return "DSP-2";
        if (t.StartsWith("SD", StringComparison.Ordinal) && t.TrimEnd().EndsWith("GX", StringComparison.Ordinal)) return "DSP-3"; // "SD" katakana "GX"
        if (t.Contains("TOP GEAR 3000", StringComparison.Ordinal) || t.Contains("TG3000", StringComparison.Ordinal)) return "DSP-4";
        return null;
    }

    /// <summary>The DSP-n's data (DR) and status (SR) registers (fullsnes "DSP Mapping", SNES Development Manual book II
    /// 3-1-4/5): LoROM up to 1 MiB: banks 30-3F, DR at 8000-BFFF, SR at C000-FFFF; larger LoROM: banks 60-6F, DR 0000-3FFF, SR
    /// 4000-7FFF; HiROM: banks 00-1F (00-0F and 20-2F on boards with RAM), DR 6000-6FFF, SR 7000-7FFF; all mirrored at banks 80
    /// and up. DR is register 0 (and the rest of its pages), SR <see cref="SnesDsp1.StatusRegister"/>.</summary>
    void MapDsp()
    {
        Chip = SnesChip.Dsp;
        void Map(int bankFrom, int bankTo, int drFrom, int drTo, int srFrom, int srTo)
        {
            foreach (int hi in new[] { 0x00, 0x80 })
            {
                SetPages(hi + bankFrom, hi + bankTo, drFrom, drTo, PageChip, (_, _) => 0);
                SetPages(hi + bankFrom, hi + bankTo, srFrom, srTo, PageChip, (_, _) => SnesDsp1.StatusRegister);
            }
        }
        if (Mapping != SnesMapping.LoRom && Sram.Length > 0)
        {
            Map(0x00, 0x0F, 0x6000, 0x7000, 0x7000, 0x8000); // boards with RAM: 00-0F and 20-2F, the RAM in 30-3F
            Map(0x20, 0x2F, 0x6000, 0x7000, 0x7000, 0x8000);
        }
        else if (Mapping != SnesMapping.LoRom) Map(0x00, 0x1F, 0x6000, 0x7000, 0x7000, 0x8000);
        else if (Rom.Length > 0x100000) Map(0x60, 0x6F, 0x0000, 0x4000, 0x4000, 0x8000);
        else Map(0x30, 0x3F, 0x8000, 0xC000, 0xC000, 0x10000);
    }

    /// <summary>The DSP-2's board (SHVC-1B5B, fullsnes "DSP Mapping"): banks 20-3F and A0-BF, DR at 8000-BFFF, SR at
    /// C000-FFFF.</summary>
    void MapDsp2()
    {
        Chip = SnesChip.Dsp2;
        foreach (int hi in new[] { 0x00, 0x80 })
        {
            SetPages(hi + 0x20, hi + 0x3F, 0x8000, 0xC000, PageChip, (_, _) => 0);
            SetPages(hi + 0x20, hi + 0x3F, 0xC000, 0x10000, PageChip, (_, _) => SnesDsp1.StatusRegister);
        }
    }

    /// <summary>The ST010 (fullsnes "DSP Mapping", ST010 board SHVC-1DS0B): data / status ports at 60-67:0000/0001, the chip's
    /// RAM at 68-6F:0000-0FFF (mirrored to 7FFF), and the same at E0-EF.</summary>
    void MapSt010()
    {
        Chip = SnesChip.St010;
        foreach (int hi in new[] { 0x00, 0x80 })
        {
            SetPages(hi + 0x60, hi + 0x67, 0x0000, 0x1000, PageChip, (_, _) => SnesSt010.PortBase);
            SetPages(hi + 0x68, hi + 0x6F, 0x0000, 0x8000, PageChip, (_, _) => 0);
        }
    }

    /// <summary>The Cx4's data RAM and I/O ports at 6000-7FFF in banks 00-3F and 80-BF (fullsnes "CX4 Memory Map"); register =
    /// address - 6000h.</summary>
    void MapCx4()
    {
        Chip = SnesChip.Cx4;
        SetPages(0x00, 0x3F, 0x6000, 0x8000, PageChip, (_, a) => a - 0x6000);
        SetPages(0x80, 0xBF, 0x6000, 0x8000, PageChip, (_, a) => a - 0x6000);
    }

    /// <summary>The SA-1 (<see cref="SnesSa1"/>) answers all cartridge space itself, because its Super MMC banks and BW-RAM window
    /// move at run time (fullsnes "SA-1 Memory Control"): 6000-FFFF of banks 00-3F / 80-BF, banks 40-4F (BW-RAM) and C0-FF
    /// (ROM) are its pages, with the register number = the 24-bit address. The rest of the cartridge space is open bus.</summary>
    void MapSa1()
    {
        Chip = SnesChip.Sa1;
        SetPages(0x00, 0xFF, 0x0000, 0x10000, PageNone, (_, _) => 0);
        SetPages(0x00, 0x3F, 0x6000, 0x10000, PageChip, (b, a) => b << 16 | a);
        SetPages(0x80, 0xBF, 0x6000, 0x10000, PageChip, (b, a) => b << 16 | a);
        SetPages(0x40, 0x4F, 0x0000, 0x10000, PageChip, (b, a) => b << 16 | a);
        SetPages(0xC0, 0xFF, 0x0000, 0x10000, PageChip, (b, a) => b << 16 | a);
    }

    /// <summary>For a <see cref="PageChip"/> address: the chip's register number (the page's base, as the chip's mapping sets it,
    /// plus the offset in the 4 KiB page).</summary>
    public int ChipRegisterAt(uint address) => _pageBase[address >> 12] + (int)(address & 0xFFF);

    /// <summary>Diagnostics: the score of each header location of a ROM image (copier header removed first).</summary>
    public static string DescribeHeaders(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        byte[] rom = (file.Length & 0x3FF) == 0x200 ? file.AsSpan(0x200).ToArray() : file;
        var sb = new StringBuilder();
        foreach (var (off, map) in new[] { (0x7FC0, SnesMapping.LoRom), (0xFFC0, SnesMapping.HiRom), (0x40FFC0, SnesMapping.ExHiRom) })
        {
            if (off + 0x40 > rom.Length) continue;
            sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"{map} {Score(rom, off, map)} \"{TitleAt(rom, off)}\" mode {rom[off + 0x15]:X2} chip {rom[off + 0x16]:X2}; ");
        }
        return sb.ToString();
    }

    /// <summary>The chip the header asks for (chipset byte at FFD6, sub-type at FFBF, map mode at FFD5).</summary>
    public static SnesChip DetectChip(byte[] rom, int h)
    {
        byte mode = rom[h + 0x15], chipset = rom[h + 0x16];
        // map mode x3 with an SA-1 chipset (34h-36h): Contra III's header says mode 53h with no chip and is a plain LoROM game
        if ((mode & 0x0F) == 0x03 && (chipset & 0xF0) == 0x30) return SnesChip.Sa1;
        if ((mode & 0x0F) == 0x02 && (chipset & 0xF0) == 0x40) return SnesChip.Sdd1;
        if ((mode & 0x0F) == 0x0A) return SnesChip.Spc7110;
        if ((chipset & 0x0F) < 3) return SnesChip.None;
        return (chipset >> 4) switch
        {
            0x0 => SnesChip.Dsp,
            0x1 => SnesChip.SuperFx,
            0x2 => SnesChip.Obc1,
            0x3 => SnesChip.Sa1,
            0x4 => SnesChip.Sdd1,
            0x5 => SnesChip.Srtc,
            0xE => chipset == 0xE3 ? SnesChip.SuperGameBoy : SnesChip.Satellaview,
            0xF => rom[h - 1] switch // FFBF: custom chip sub-type
            {
                0x00 => SnesChip.Spc7110,
                0x01 => SnesChip.St010,
                0x02 => SnesChip.St018,
                0x10 => SnesChip.Cx4,
                _ => SnesChip.Other,
            },
            _ => SnesChip.Other,
        };
    }

    /// <summary>The name shown in the unsupported-chip message.</summary>
    public static string ChipName(SnesChip c) => c switch
    {
        SnesChip.Dsp => "DSP-1/2/3/4 math coprocessor",
        SnesChip.SuperFx => "Super FX (GSU) coprocessor",
        SnesChip.Obc1 => "OBC1 sprite controller",
        SnesChip.Sa1 => "SA-1 coprocessor",
        SnesChip.Sdd1 => "S-DD1 decompression chip",
        SnesChip.Srtc => "S-RTC clock chip",
        SnesChip.Spc7110 => "SPC7110 decompression chip",
        SnesChip.St010 => "ST010/ST011 coprocessor",
        SnesChip.St018 => "ST018 coprocessor",
        SnesChip.Cx4 => "Cx4 coprocessor",
        SnesChip.Dsp2 => "DSP-2 coprocessor",
        SnesChip.SuperGameBoy => "Super Game Boy hardware",
        SnesChip.Satellaview => "Satellaview hardware",
        SnesChip.SufamiTurbo => "Sufami Turbo adapter",
        _ => "an unknown enhancement chip",
    };

    /// <summary>How likely the 64 bytes at <paramref name="h"/> are the internal header for <paramref name="map"/>: the
    /// checksum and its complement, the map-mode byte, a plausible reset vector and first instruction, a printable title.</summary>
    static int Score(byte[] rom, int h, SnesMapping map)
    {
        int s = 0;
        int sum = rom[h + 0x1E] | rom[h + 0x1F] << 8, comp = rom[h + 0x1C] | rom[h + 0x1D] << 8;
        if ((sum ^ comp) == 0xFFFF) s += 4;
        byte mode = rom[h + 0x15];
        int m = mode & 0x2F; // speed bit off
        if (map == SnesMapping.LoRom && m is 0x20 or 0x22 or 0x23) s += 3;
        if (map == SnesMapping.HiRom && m is 0x21 or 0x2A) s += 3;
        if (map == SnesMapping.ExHiRom && m is 0x25 or 0x2A) s += 4;
        if (rom[h + 0x17] is >= 0x07 and <= 0x0D) s += 1;
        if (rom[h + 0x18] <= 0x08) s += 1;
        if (rom[h + 0x19] <= 0x14) s += 1;
        int reset = rom[h + 0x3C] | rom[h + 0x3D] << 8;
        if (reset < 0x8000) s -= 4;
        else
        {
            // the reset vector's first instruction, as it sits in this mapping
            int bankBase = h & ~0xFFFF;
            int at = map == SnesMapping.LoRom ? (h & ~0x7FFF) + (reset - 0x8000) : bankBase + reset;
            if (at >= 0 && at < rom.Length)
            {
                byte op = rom[at];
                if (op is 0x78 or 0x18 or 0x38 or 0x9C or 0x4C or 0x5C or 0xC2 or 0xE2 or 0xA9 or 0xA2 or 0xA0 or 0x20 or 0x22) s += 3;
                if (op is 0x00 or 0xFF or 0xDB or 0x02 or 0x42) s -= 4;
            }
        }
        int printable = 0;
        for (int i = 0; i < 21; i++) if (rom[h + i] is >= 0x20 and < 0x7F) printable++;
        s += printable >= 18 ? 2 : printable < 8 ? -2 : 0;
        return s;
    }

    // ---------------------------------------------------------------- the map

    void SetPages(int bankFrom, int bankTo, int addrFrom, int addrTo, byte kind, Func<int, int, int> offset)
    {
        for (int bank = bankFrom; bank <= bankTo; bank++)
            for (int a = addrFrom; a < addrTo; a += 0x1000)
            {
                int page = bank << 4 | a >> 12;
                _pageKind[page] = kind;
                _pageBase[page] = offset(bank, a);
            }
    }

    void BuildMap()
    {
        switch (Mapping)
        {
            case SnesMapping.LoRom when SpecialLoRom:
                // fullsnes "LoROM/SpecialLoROM Mapping Notes" (Derby Stallion 96, Sound Novel Tsukuru): the 1st MiB in banks 00-1F,
                // the 2nd in 20-3F and A0-BF, the 3rd in 80-9F, the RAM in 70-71 (lower halves); C0-DF hold the Data Pack slot's
                // FLASH, left empty (no pack inserted). Mapped as a plain 3 MiB LoROM, bank 80 held the 2nd MiB's start and
                // both games ran into zeros at their first long jump.
                SetPages(0x00, 0x1F, 0x8000, 0x10000, PageRom, (b, a) => b * 0x8000 + (a - 0x8000));
                SetPages(0x20, 0x3F, 0x8000, 0x10000, PageRom, (b, a) => b * 0x8000 + (a - 0x8000));
                SetPages(0xA0, 0xBF, 0x8000, 0x10000, PageRom, (b, a) => (b - 0x80) * 0x8000 + (a - 0x8000));
                SetPages(0x80, 0x9F, 0x8000, 0x10000, PageRom, (b, a) => 0x200000 + (b - 0x80) * 0x8000 + (a - 0x8000));
                if (Sram.Length > 0)
                {
                    SetPages(0x70, 0x71, 0x0000, 0x8000, PageSram, (b, a) => ((b & 1) * 0x8000) + a);
                    SetPages(0xF0, 0xF1, 0x0000, 0x8000, PageSram, (b, a) => ((b & 1) * 0x8000) + a);
                }
                break;
            case SnesMapping.LoRom:
                SetPages(0x00, 0x7D, 0x8000, 0x10000, PageRom, (b, a) => (b & 0x7F) * 0x8000 + (a - 0x8000));
                SetPages(0x80, 0xFF, 0x8000, 0x10000, PageRom, (b, a) => (b & 0x7F) * 0x8000 + (a - 0x8000));
                SetPages(0x40, 0x7D, 0x0000, 0x8000, PageRom, (b, a) => (b & 0x7F) * 0x8000 + a);
                SetPages(0xC0, 0xFF, 0x0000, 0x8000, PageRom, (b, a) => (b & 0x7F) * 0x8000 + a);
                if (Sram.Length > 0)
                {
                    // banks 70-7D / F0-FF, lower 32 KiB (a ROM over 2 MiB keeps the upper halves)
                    SetPages(0x70, 0x7D, 0x0000, 0x8000, PageSram, (b, a) => ((b & 0x0F) * 0x8000) + a);
                    SetPages(0xF0, 0xFF, 0x0000, 0x8000, PageSram, (b, a) => ((b & 0x0F) * 0x8000) + a);
                    if (Rom.Length <= 0x200000)
                    {
                        SetPages(0x70, 0x7D, 0x8000, 0x10000, PageSram, (b, a) => ((b & 0x0F) * 0x8000) + (a - 0x8000));
                        SetPages(0xF0, 0xFF, 0x8000, 0x10000, PageSram, (b, a) => ((b & 0x0F) * 0x8000) + (a - 0x8000));
                    }
                }
                break;
            case SnesMapping.HiRom:
                SetPages(0x40, 0x7D, 0x0000, 0x10000, PageRom, (b, a) => (b & 0x3F) * 0x10000 + a);
                SetPages(0xC0, 0xFF, 0x0000, 0x10000, PageRom, (b, a) => (b & 0x3F) * 0x10000 + a);
                SetPages(0x00, 0x3F, 0x8000, 0x10000, PageRom, (b, a) => (b & 0x3F) * 0x10000 + a);
                SetPages(0x80, 0xBF, 0x8000, 0x10000, PageRom, (b, a) => (b & 0x3F) * 0x10000 + a);
                if (Sram.Length > 0)
                {
                    SetPages(0x20, 0x3F, 0x6000, 0x8000, PageSram, (b, a) => ((b & 0x1F) * 0x2000) + (a - 0x6000));
                    SetPages(0xA0, 0xBF, 0x6000, 0x8000, PageSram, (b, a) => ((b & 0x1F) * 0x2000) + (a - 0x6000));
                }
                break;
            default: // ExHiROM: banks C0-FF hold the first 4 MiB, 40-7D the rest
                SetPages(0xC0, 0xFF, 0x0000, 0x10000, PageRom, (b, a) => (b & 0x3F) * 0x10000 + a);
                SetPages(0x80, 0xBF, 0x8000, 0x10000, PageRom, (b, a) => (b & 0x3F) * 0x10000 + a);
                SetPages(0x40, 0x7D, 0x0000, 0x10000, PageRom, (b, a) => 0x400000 + (b & 0x3F) * 0x10000 + a);
                SetPages(0x00, 0x3F, 0x8000, 0x10000, PageRom, (b, a) => 0x400000 + (b & 0x3F) * 0x10000 + a);
                if (Sram.Length > 0)
                {
                    SetPages(0x20, 0x3F, 0x6000, 0x8000, PageSram, (b, a) => ((b & 0x1F) * 0x2000) + (a - 0x6000));
                    SetPages(0x80, 0xBF, 0x6000, 0x8000, PageSram, (b, a) => ((b & 0x1F) * 0x2000) + (a - 0x6000));
                }
                break;
        }
    }

    /// <summary>A ROM offset folded into the image: sizes that are not a power of two mirror their last part (a 10 Mbit
    /// image is 8 Mbit + 2 Mbit, the 2 Mbit repeated; fullsnes "ROM Size / Checksum Notes").</summary>
    internal int RomOffset(int off)
    {
        off &= _romMask;
        if (off < Rom.Length) return off;
        int b = 0, size = Rom.Length, span = _romMask + 1;
        while (true)
        {
            int p = span >> 1;
            if (off < p) return b + off;
            off -= p; b += p; size -= p; span = p;
            while (span >> 1 >= size) span >>= 1;
            off &= span - 1;
            if (off < size) return b + off;
        }
    }

    /// <summary>The ROM offset a 24-bit address reads, or -1 where the page is not ROM (the code/data logger).</summary>
    public long RomOffsetAt(uint address)
    {
        int page = (int)(address >> 12 & 0xFFF);
        return _pageKind[page] == PageRom ? RomOffset(_pageBase[page] + (int)(address & 0xFFF)) : -1;
    }

    /// <summary>The page kind at a 24-bit address (for the bus's speed and open-bus decisions).</summary>
    public byte KindAt(uint address) => _pageKind[address >> 12];

    /// <summary>Reads cartridge space; <paramref name="openBus"/> is returned where nothing answers.</summary>
    public byte Read(uint address, byte openBus)
    {
        int page = (int)(address >> 12);
        switch (_pageKind[page])
        {
            case PageRom: return Rom[RomOffset(_pageBase[page] + (int)(address & 0xFFF))];
            case PageSram: return Sram[(_pageBase[page] + (int)(address & 0xFFF)) & _sramMask];
            default: return openBus;
        }
    }

    public void Write(uint address, byte value)
    {
        int page = (int)(address >> 12);
        if (_pageKind[page] == PageSram) Sram[(_pageBase[page] + (int)(address & 0xFFF)) & _sramMask] = value;
    }
}
