using System.Globalization;
using NesCore.Systems;

namespace NesCore;

/// <summary>The cheat devices whose codes a system's decoder reads (and the raw forms every system has).</summary>
public enum CheatFamily
{
    /// <summary>The NES: Game Genie, Pro Action Replay RAM writes, raw codes (<see cref="CheatSet.TryParse"/>).</summary>
    Nes,
    /// <summary>Game Boy and Color: Game Genie (ABC-DEF-GHI) and GameShark (01VVAAAA).</summary>
    GameBoy,
    /// <summary>Super NES: Pro Action Replay (AAAAAADD) and Game Genie (DDAA-AAAA).</summary>
    SuperNes,
    /// <summary>Game Boy Advance: CodeBreaker (XXXXXXXX YYYY), GameShark / Action Replay v1-v2 and Pro Action Replay v3.</summary>
    GameBoyAdvance,
    /// <summary>Mega Drive / Genesis and 32X (and the Sega CD's RAM): Game Genie (ABCD-EFGH) and Action Replay (AAAAAA:VVVV).</summary>
    MegaDrive,
    /// <summary>Master System, Game Gear, SG-1000: Pro Action Replay (00AA-AADD) and Game Genie (DDA-AAA-RRR).</summary>
    Sms,
    /// <summary>Every other system: raw address and value codes only.</summary>
    Raw,
    /// <summary>Nintendo 64: GameShark / Action Replay (XXXXXXXX YYYY; RDRAM writes).</summary>
    Nintendo64,
}

/// <summary>
/// Cheat code decoders of every system, from the public descriptions of the devices' formats (Pan Docs "Gamegenie/Shark Cheats",
/// nocash fullsnes "SNES Cart Cheat Devices", GBATEK "GBA Cheat Codes", SMS Power "Game Genie" and "Pro Action Replay",
/// EnHacklopedia "Hacking Gameboy"; the sources and how each layout was checked are in docs/cleanroom/CHEATS.md). Each code
/// becomes a <see cref="Cheat"/>: a RAM code (a value written before every frame, as the devices do from the video interrupt)
/// or a ROM code (a value the CPU reads in place of the cartridge's, with an optional compare byte, as the devices do on the
/// cartridge bus). Every system also takes raw codes: <c>ADDR=VV</c> (RAM), <c>ADDR:VV</c> (ROM where the address is the
/// cartridge's, else RAM), <c>ADDR?CC:VV</c> (ROM with compare); 1-8 hex digits of address, 2, 4 or 8 of value (8-, 16- or
/// 32-bit). The NES keeps its own decoder (<see cref="CheatSet.TryParse"/>, <see cref="CheatImport.TryParseCode(string, out Cheat?, out string)"/>).
/// </summary>
public static partial class CheatCodes
{
    /// <summary>The cheat devices a system's decoder reads.</summary>
    public static CheatFamily FamilyOf(ConsoleSystem system) => system switch
    {
        ConsoleSystem.Nes => CheatFamily.Nes,
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor => CheatFamily.GameBoy,
        ConsoleSystem.SuperNes => CheatFamily.SuperNes,
        ConsoleSystem.GameBoyAdvance => CheatFamily.GameBoyAdvance,
        ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X or ConsoleSystem.SegaCd => CheatFamily.MegaDrive,
        ConsoleSystem.MasterSystem or ConsoleSystem.GameGear or ConsoleSystem.Sg1000 => CheatFamily.Sms,
        ConsoleSystem.Nintendo64 => CheatFamily.Nintendo64,
        _ => CheatFamily.Raw,
    };

    /// <summary>The system takes cheat codes (every console and computer; not the music player or the test cores).</summary>
    public static bool Supported(ConsoleSystem system) => system is not (ConsoleSystem.Music or ConsoleSystem.Test);

    /// <summary>ROM codes work on the system (its core replaces cartridge reads; <see cref="ICheatCore"/>).</summary>
    public static bool HasRomCodes(ConsoleSystem system) => system is ConsoleSystem.Nes or ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor
        or ConsoleSystem.SuperNes or ConsoleSystem.GameBoyAdvance or ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X
        or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear or ConsoleSystem.Sg1000 or ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx;

    /// <summary>The address is the cartridge's (ROM, or cartridge RAM the devices patch the same way) on the system, so a raw
    /// <c>ADDR:VV</c> code there is a ROM code. False on systems without ROM codes.</summary>
    public static bool IsRomAddress(ConsoleSystem system, long address) => system switch
    {
        ConsoleSystem.Nes => address is >= 0x8000 and <= 0xFFFF,
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor => address is >= 0 and < 0x8000,
        // everything but work RAM (7E-7F and its mirror at 0000-1FFF of the system banks) and the registers
        ConsoleSystem.SuperNes => address is >= 0 and <= 0xFFFFFF && !SnesRamOrIo((int)address),
        ConsoleSystem.GameBoyAdvance => address is >= 0x08000000 and < 0x0E000000,
        ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X => address is >= 0 and < 0x400000,
        ConsoleSystem.MasterSystem or ConsoleSystem.GameGear or ConsoleSystem.Sg1000 => address is >= 0 and < 0xC000,
        // HuCard pages 00h-7Fh of the physical address space
        ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx => address is >= 0 and < 0x100000,
        _ => false,
    };

    static bool SnesRamOrIo(int a)
    {
        int bank = a >> 16, off = a & 0xFFFF;
        if (bank is 0x7E or 0x7F) return true;
        return (bank & 0x40) == 0 && off < 0x6000;
    }

    /// <summary>The largest address a code may name on the system (its CPU's address space as the core's bus space has it).</summary>
    static long MaxAddress(ConsoleSystem system) => system switch
    {
        ConsoleSystem.SuperNes or ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X or ConsoleSystem.SegaCd => 0xFFFFFF,
        ConsoleSystem.GameBoyAdvance => 0x0FFFFFFF,
        ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd => 0x1FFFFF,
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear or ConsoleSystem.Sg1000 => 0xFFFF,
        ConsoleSystem.Nintendo64 => 0x1FFFFFFF, // the bus space: physical addresses (RDRAM at 0)
        _ => 0xFFFFFFFF,
    };

    /// <summary>Multi-byte values put the most significant byte first (the 68000 systems, the Nintendo 64's VR4300).</summary>
    static bool BigEndianSystem(ConsoleSystem system) => FamilyOf(system) is CheatFamily.MegaDrive or CheatFamily.Nintendo64;

    /// <summary>
    /// Parses one code of <paramref name="system"/> in any spelling its decoder accepts (case, '$', spaces and the devices'
    /// dashes are ignored), or several joined with '+' (a multi-code cheat). On the Game Boy Advance a '+' also joins the two
    /// halves of one code, as RetroArch's cheat files write them ("8200A554+009F").
    /// </summary>
    public static bool TryParse(ConsoleSystem system, string input, out Cheat? cheat, out string error)
    {
        cheat = null; error = "";
        if (FamilyOf(system) == CheatFamily.Nes) return CheatImport.TryParseCode(input ?? "", out cheat, out error);
        string s = (input ?? "").Trim().Trim(',', ';', '(', ')', '[', ']').ToUpperInvariant().Replace("$", "", StringComparison.Ordinal);
        if (s.Length == 0) { error = "empty code"; return false; }
        var tokens = s.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (FamilyOf(system) is CheatFamily.GameBoyAdvance or CheatFamily.Nintendo64) tokens = GbaJoinHalves(tokens);
        if (tokens.Length == 0) { error = "empty code"; return false; }
        var parts = new List<Cheat>();
        var codes = new List<string>();
        foreach (var t in tokens)
        {
            if (!TryParseSingle(system, t, out var p, out error)) { if (tokens.Length > 1) error = $"'{t}': {error}"; return false; }
            codes.Add(p!.Code);
            parts.AddRange(p.Codes);
        }
        cheat = Cheat.Combine(parts);
        cheat.Code = string.Join("+", codes);
        return true;
    }

    static bool TryParseSingle(ConsoleSystem system, string s, out Cheat? cheat, out string error)
    {
        cheat = null; error = "";
        if (s.IndexOfAny([':', '=', '?']) >= 0) return TryParseRaw(system, s, out cheat, out error);
        return FamilyOf(system) switch
        {
            CheatFamily.GameBoy => TryGameBoy(s, out cheat, out error),
            CheatFamily.SuperNes => TrySuperNes(s, out cheat, out error),
            CheatFamily.GameBoyAdvance => TryGba(s, out cheat, out error),
            CheatFamily.MegaDrive => TryMegaDrive(system, s, out cheat, out error),
            CheatFamily.Sms => TrySms(s, out cheat, out error),
            CheatFamily.Nintendo64 => TryN64(s, out cheat, out error),
            _ => Fail(out cheat, out error, "Expected ADDR=VV (RAM) or ADDR:VV (hex)"),
        };
    }

    static bool Fail(out Cheat? cheat, out string error, string why) { cheat = null; error = why; return false; }

    // ---------------------------------------------------------------- raw codes (every system)

    /// <summary>Raw codes: <c>ADDR=VV</c>, <c>ADDR:VV</c>, <c>ADDR?CC:VV</c>; the value's digits give its size.</summary>
    static bool TryParseRaw(ConsoleSystem system, string s, out Cheat? cheat, out string error)
    {
        cheat = null; error = "";
        s = s.Replace(" ", "", StringComparison.Ordinal);
        int eq = s.IndexOf('='), colon = s.IndexOf(':'), q = s.IndexOf('?');
        int sep = eq >= 0 ? eq : colon;
        if (sep <= 0 || (eq >= 0 && (colon >= 0 || q >= 0)) || (q >= 0 && q > sep)) return Fail(out cheat, out error, "Expected ADDR=VV, ADDR:VV or ADDR?CC:VV (hex)");
        string addrText = q >= 0 ? s[..q] : s[..sep];
        string valText = s[(sep + 1)..];
        if (!Hex(addrText, 8, out long addr)) return Fail(out cheat, out error, "The address must be 1-8 hex digits");
        if (!Hex(valText, 8, out long value) || valText.Length is not (1 or 2 or 4 or 8)) return Fail(out cheat, out error, "The value must be 2, 4 or 8 hex digits");
        int size = valText.Length <= 2 ? 1 : valText.Length / 2;
        if (addr > MaxAddress(system)) return Fail(out cheat, out error, $"The address is past the end of the {ConsoleSystems.Name(system)}'s address space");
        long compare = -1;
        if (q >= 0 && (!Hex(s[(q + 1)..sep], size * 2, out compare))) return Fail(out cheat, out error, "The compare value must be hex digits, as many as the value's");
        bool rom = eq < 0 && IsRomAddress(system, addr);
        // the GBA's game pak shows at 08000000h, 0A000000h and 0C000000h: its codes are kept at the first
        if (rom && system == ConsoleSystem.GameBoyAdvance) addr = 0x08000000 | (addr & 0x1FFFFFF);
        if (q >= 0 && !rom)
            return Fail(out cheat, out error, HasRomCodes(system) ? "A compare value needs a ROM address" : $"ROM codes are not available on the {ConsoleSystems.Name(system)}; use ADDR=VV for RAM");
        string vf = "X" + (size * 2).ToString(CultureInfo.InvariantCulture);
        string code = q >= 0 ? $"{addr:X}?{compare.ToString(vf, CultureInfo.InvariantCulture)}:{value.ToString(vf, CultureInfo.InvariantCulture)}"
            : $"{addr:X}{(eq >= 0 ? '=' : ':')}{value.ToString(vf, CultureInfo.InvariantCulture)}";
        cheat = new Cheat
        {
            Code = code, Kind = rom ? CheatKind.Rom : CheatKind.Ram, Address = (int)addr, Value = unchecked((int)value),
            Compare = (int)compare, Size = size, BigEndian = BigEndianSystem(system),
        };
        return true;
    }

    /// <summary>A RAM write of <paramref name="size"/> bytes.</summary>
    static Cheat Ram(string code, long address, long value, int size, bool bigEndian = false, string? space = null)
        => new() { Code = code, Kind = CheatKind.Ram, Address = (int)address, Value = unchecked((int)value), Size = size, BigEndian = bigEndian, Space = space };

    /// <summary>A ROM read patch of <paramref name="size"/> bytes.</summary>
    static Cheat Rom(string code, long address, long value, int size, int compare = -1, bool bigEndian = false)
        => new() { Code = code, Kind = CheatKind.Rom, Address = (int)address, Value = unchecked((int)value), Size = size, Compare = compare, BigEndian = bigEndian };

    /// <summary>A device code that only sets the device up (an enable or hook code): accepted, nothing to apply.</summary>
    static Cheat Nothing(string code) => new() { Code = code, Kind = CheatKind.Ram, Size = 0 };

    internal static bool Hex(string t, int maxDigits, out long v)
    {
        v = 0;
        if (t.Length == 0 || t.Length > maxDigits) return false;
        foreach (char ch in t)
        {
            int d = HexDigit(ch);
            if (d < 0) return false;
            v = v * 16 + d;
        }
        return true;
    }

    static int HexDigit(char ch) => ch is >= '0' and <= '9' ? ch - '0' : ch is >= 'A' and <= 'F' ? ch - 'A' + 10 : ch is >= 'a' and <= 'f' ? ch - 'a' + 10 : -1;

    static bool AllHex(string s) => s.Length > 0 && s.All(c => HexDigit(c) >= 0);

    /// <summary>Spreads <paramref name="value"/>'s bits (<paramref name="from"/>: a letter per bit, most significant first) to the
    /// order of <paramref name="to"/>: the bit permutations the Game Genie formats are documented in.</summary>
    static long Permute(long value, string from, string to)
    {
        long r = 0;
        for (int i = 0; i < from.Length; i++)
        {
            if (((value >> (from.Length - 1 - i)) & 1) == 0) continue;
            int j = to.IndexOf(from[i], StringComparison.Ordinal);
            r |= 1L << (to.Length - 1 - j);
        }
        return r;
    }

    // ---------------------------------------------------------------- texts for the cheat windows

    /// <summary>The code box's hint (example codes).</summary>
    public static string Hint(ConsoleSystem system) => system == ConsoleSystem.SegaCd ? "FFFE10:0063 / FF0010=05" : FamilyOf(system) switch
    {
        CheatFamily.Nes => "SXIOPO / 8123:AD / 0075=09",
        CheatFamily.GameBoy => "01FF23C0 / 3E5-C0F-4C1 / C0A0=05",
        CheatFamily.SuperNes => "7E0DBF09 / DD32-6DAD / 7E0019=05",
        CheatFamily.GameBoyAdvance => "32000010 0063 / 03000C10=FF",
        CheatFamily.MegaDrive => "FFFE10:0063 / RFAA-A6VR",
        CheatFamily.Sms => "00C0-1A09 / 3A6-4AB-2A2 / C010=05",
        CheatFamily.Nintendo64 => "8033B21E 0008 / 33B21E=08",
        _ => HasRomCodes(system) ? "1F0010=05 / 000100:05" : "0010=05",
    };

    /// <summary>The code box's tooltip: the formats the system takes.</summary>
    public static string Tip(ConsoleSystem system) => FamilyOf(system) switch
    {
        CheatFamily.Nes => "Game Genie (6 or 8 letters); ROM AAAA:VV or AAAA?CC:VV at $8000-$FFFF; RAM AAAA=VV at $0000-$1FFF or $6000-$7FFF.",
        CheatFamily.GameBoy => "GameShark 01VVAAAA (RAM) or Game Genie ABC-DEF-GHI (ROM); raw ADDR=VV (RAM) or ADDR:VV.",
        CheatFamily.SuperNes => "Pro Action Replay AAAAAADD or Game Genie DDAA-AAAA; raw ADDR=VV (RAM) or ADDR:VV.",
        CheatFamily.GameBoyAdvance => "CodeBreaker XXXXXXXX YYYY, GameShark or Action Replay XXXXXXXX YYYYYYYY; raw ADDR=VV.",
        CheatFamily.MegaDrive when system == ConsoleSystem.SegaCd => "Action Replay AAAAAA:VVVV (RAM, E00000-FFFFFF) or raw ADDR=VV; no ROM codes (no cartridge).",
        CheatFamily.MegaDrive => "Action Replay AAAAAA:VVVV or Game Genie ABCD-EFGH; raw ADDR=VV (RAM) or ADDR:VV.",
        CheatFamily.Sms => "Action Replay 00AA-AADD (RAM) or Game Genie DDA-AAA-RRR (ROM); raw ADDR=VV or ADDR:VV.",
        CheatFamily.Nintendo64 => "GameShark XXXXXXXX YYYY (types 80, 81, A0, A1: RDRAM writes); raw ADDR=VV with a physical address.",
        _ => HasRomCodes(system) ? "Raw codes: ADDR=VV (RAM), ADDR:VV (ROM where the address is the cartridge's), ADDR?CC:VV."
            : "Raw RAM codes: ADDR=VV (hex; 2, 4 or 8 digits of value), written before every frame.",
    };

    /// <summary>One line naming the formats (Android's caption, the paste box).</summary>
    public static string Formats(ConsoleSystem system) => FamilyOf(system) switch
    {
        CheatFamily.Nes => "Game Genie (6/8 letters), AAAA:VV, AAAA?CC:VV (ROM), AAAA=VV (RAM freeze)",
        CheatFamily.GameBoy => "GameShark 01VVAAAA, Game Genie ABC-DEF(-GHI), ADDR=VV (RAM), ADDR:VV",
        CheatFamily.SuperNes => "Pro Action Replay AAAAAADD, Game Genie DDAA-AAAA, ADDR=VV (RAM), ADDR:VV",
        CheatFamily.GameBoyAdvance => "CodeBreaker, GameShark / Action Replay v1-v3, ADDR=VV (RAM)",
        CheatFamily.MegaDrive when system == ConsoleSystem.SegaCd => "Action Replay AAAAAA:VVVV, ADDR=VV (RAM)",
        CheatFamily.MegaDrive => "Action Replay AAAAAA:VVVV, Game Genie ABCD-EFGH, ADDR=VV (RAM)",
        CheatFamily.Sms => "Action Replay 00AA-AADD, Game Genie DDA-AAA(-RRR), ADDR=VV (RAM), ADDR:VV",
        CheatFamily.Nintendo64 => "GameShark XXXXXXXX YYYY (80, 81, A0, A1), ADDR=VV (RAM)",
        _ => HasRomCodes(system) ? "ADDR=VV (RAM), ADDR:VV, ADDR?CC:VV (ROM)" : "ADDR=VV (RAM)",
    };
}
