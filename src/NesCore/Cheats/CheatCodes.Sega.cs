using NesCore.Systems;

namespace NesCore;

// Mega Drive / Genesis and Sega 8-bit devices.
public static partial class CheatCodes
{
    // ---------------------------------------------------------------- Mega Drive / Genesis, 32X

    /// <summary>The Mega Drive Game Genie's 32 symbols for 0-31 (no I, O, Q or U).</summary>
    const string MdGenieSymbols = "ABCDEFGHJKLMNPRSTVWXYZ0123456789";

    /// <summary>
    /// Mega Drive Game Genie ABCD-EFGH: each symbol is 5 bits, the 40 bits read ijklm nopIJ KLMNO PABCD EFGHd efgha bcQRS TUVWX,
    /// and the code is "replace the word at address ABCDEFGHIJKLMNOPQRSTUVWX by abcdefghijklmnop" (the 68000 reads a big-endian
    /// word). The bit layout comes from community write-ups (secondhand); which letters are address and which data was settled
    /// black-box against the games: docs/cleanroom/CHEATS.md. Action Replay codes (AAAAAA:VVVV) are the raw form.
    /// </summary>
    static bool TryMegaDrive(ConsoleSystem system, string s, out Cheat? cheat, out string error)
    {
        string d = s.Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (d.Length != 8) return Fail(out cheat, out error, "Mega Drive codes are Action Replay AAAAAA:VVVV or Game Genie ABCD-EFGH");
        long v = 0;
        foreach (char ch in d)
        {
            int n = MdGenieSymbols.IndexOf(ch, StringComparison.Ordinal);
            if (n < 0) return Fail(out cheat, out error, $"'{ch}' is not a Game Genie letter (A-Z without I, O, Q, U, and 0-9)");
            v = v << 5 | (uint)n;
        }
        if (!HasRomCodes(system)) return Fail(out cheat, out error, $"Game Genie codes patch the cartridge; the {ConsoleSystems.Name(system)} has none");
        long r = Permute(v, "ijklmnopIJKLMNOPABCDEFGHdefghabcQRSTUVWX", "ABCDEFGHIJKLMNOPQRSTUVWXabcdefghijklmnop");
        int addr = (int)(r >> 16), value = (int)(r & 0xFFFF);
        if (addr >= 0x400000) return Fail(out cheat, out error, $"Game Genie codes patch the cartridge (000000-3FFFFF); this one names {addr:X6}");
        cheat = Rom(d[..4] + "-" + d[4..], addr, value, 2, bigEndian: true);
        error = "";
        return true;
    }

    // ---------------------------------------------------------------- Master System, Game Gear, SG-1000

    /// <summary>
    /// Sega 8-bit: Pro Action Replay 00AA-AADD (8 hex digits; SMS Power "Pro Action Replay": the first two digits have no
    /// effect, AAAA a RAM address written every frame, DD the value) or Game Genie DDA-AAA-RRR (6 or 9 digits; the Game Boy's
    /// format, SMS Power "Game Genie").
    /// </summary>
    static bool TrySms(string s, out Cheat? cheat, out string error)
    {
        string d = s.Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (!AllHex(d)) return Fail(out cheat, out error, "Codes are hex: Action Replay 00AA-AADD or Game Genie DDA-AAA-RRR");
        if (d.Length is 6 or 9) return TryGenieNineDigit(d, 0xC000, "Sega", out cheat, out error);
        if (d.Length != 8) return Fail(out cheat, out error, "Action Replay codes are 8 hex digits (00AA-AADD), Game Genie codes 6 or 9 (DDA-AAA-RRR)");
        int addr = (int)Num(d, 2, 4), value = (int)Num(d, 6, 2);
        if (addr < 0xC000) return Fail(out cheat, out error, $"Action Replay codes write RAM (C000-FFFF); this one names {addr:X4}");
        cheat = Ram(d[..4] + "-" + d[4..], addr, value, 1);
        error = "";
        return true;
    }
}
