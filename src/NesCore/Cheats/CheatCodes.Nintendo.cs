namespace NesCore;

// Game Boy and Super NES devices.
public static partial class CheatCodes
{
    // ---------------------------------------------------------------- Game Boy / Color

    /// <summary>Game Boy: GameShark (8 hex digits) or Game Genie (6 or 9 hex digits, dashes as ABC-DEF-GHI).</summary>
    static bool TryGameBoy(string s, out Cheat? cheat, out string error)
    {
        string d = s.Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (!AllHex(d)) return Fail(out cheat, out error, "Game Boy codes are hex: GameShark 01VVAAAA or Game Genie ABC-DEF-GHI");
        if (d.Length == 8) return TryGameShark(d, out cheat, out error);
        if (d.Length is 6 or 9) return TryGenieNineDigit(d, 0x8000, "Game Boy", out cheat, out error);
        return Fail(out cheat, out error, "GameShark codes are 8 hex digits, Game Genie codes 6 or 9 (ABC-DEF-GHI)");
    }

    /// <summary>
    /// GameShark ABCDEFGH (Pan Docs "Gamegenie/Shark Cheats"; EnHacklopedia "Hacking Gameboy" for the types): AB the type, CD
    /// the value, GHEF the address. Type 01 writes the CPU's address; 8b writes cartridge RAM bank b, 9b the Color's work RAM
    /// bank b (the device switches the bank and writes; BeamRacer writes that bank's memory directly).
    /// </summary>
    static bool TryGameShark(string d, out Cheat? cheat, out string error)
    {
        int type = (int)Num(d, 0, 2), value = (int)Num(d, 2, 2);
        int addr = (int)(Num(d, 6, 2) << 8 | Num(d, 4, 2));
        if (addr < 0xA000 || (addr >= 0xE000 && addr < 0xFF80) || addr == 0xFFFF)
            return Fail(out cheat, out error, $"GameShark codes write RAM (A000-DFFF, FF80-FFFE); this one names {addr:X4}");
        string code = d;
        if (type == 0x01) { cheat = Ram(code, addr, value, 1); error = ""; return true; }
        int bank = type & 0x0F;
        if ((type & 0xF0) == 0x80 && addr is >= 0xA000 and < 0xC000) { cheat = Ram(code, bank * 0x2000 + (addr - 0xA000), value, 1, space: "save"); error = ""; return true; }
        if ((type & 0xF0) == 0x90 && addr is >= 0xD000 and < 0xE000 && bank <= 7)
        {
            cheat = bank <= 1 ? Ram(code, addr, value, 1) : Ram(code, (bank - 2) * 0x1000 + (addr - 0xD000), value, 1, space: "wram-banks");
            error = "";
            return true;
        }
        if ((type & 0xF0) is 0x80 or 0x90) { cheat = Ram(code, addr, value, 1); error = ""; return true; } // a bank code outside the banked area
        return Fail(out cheat, out error, $"GameShark code type {type:X2} is not supported (01, 8b and 9b are)");
    }

    /// <summary>
    /// The Game Genie of the Game Boy and Game Gear, ABC-DEF-GHI (Pan Docs; SMS Power "Game Genie"): AB the new value, FCDE the
    /// address with F inverted (XOR F000h), GI the old value rotated left by two after an XOR with BAh (so: rotate GI right by
    /// two, XOR BAh). H is a check digit the device does not need for patching (SMS Power calls G XOR H the "cloak", always 8);
    /// it is not checked. Six-digit codes have no compare.
    /// </summary>
    static bool TryGenieNineDigit(string d, int romEnd, string system, out Cheat? cheat, out string error)
    {
        int value = (int)Num(d, 0, 2);
        int addr = (int)((Num(d, 5, 1) << 12 ^ 0xF000) | Num(d, 2, 3));
        int compare = -1;
        if (d.Length == 9)
        {
            int gi = (int)(Num(d, 6, 1) << 4 | Num(d, 8, 1));
            compare = ((gi >> 2) | (gi << 6)) & 0xFF ^ 0xBA;
        }
        if (addr >= romEnd) return Fail(out cheat, out error, $"Game Genie codes patch the {system} cartridge's ROM (0000-{romEnd - 1:X4}); this one names {addr:X4}");
        string code = d[..3] + "-" + d[3..6] + (d.Length == 9 ? "-" + d[6..] : "");
        cheat = Rom(code, addr, value, 1, compare);
        error = "";
        return true;
    }

    static long Num(string d, int at, int digits)
    {
        long v = 0;
        for (int i = 0; i < digits; i++) v = v * 16 + HexDigit(d[at + i]);
        return v;
    }

    // ---------------------------------------------------------------- Super NES

    /// <summary>The Super NES Game Genie's digits for 0-F, in order (fullsnes "Code Formats").</summary>
    const string SnesGenieHex = "DF4709156BC8A23E";

    /// <summary>Super NES: Game Genie DDAA-AAAA (written with its dash), else Pro Action Replay AAAAAADD.</summary>
    static bool TrySuperNes(string s, out Cheat? cheat, out string error)
    {
        string d = s.Replace(" ", "", StringComparison.Ordinal);
        if (d.Length == 9 && d[4] == '-') return TrySnesGenie(d[..4] + d[5..], out cheat, out error);
        d = d.Replace("-", "", StringComparison.Ordinal);
        if (d.Length == 8 && AllHex(d)) return TrySnesPar(d, out cheat, out error);
        return Fail(out cheat, out error, "Super NES codes are Pro Action Replay AAAAAADD or Game Genie DDAA-AAAA");
    }

    /// <summary>
    /// Pro Action Replay AAAAAADD (fullsnes "Code Formats"): a work RAM address (7E0000-7FFFFF) is rewritten every frame (the
    /// device does it from the NMI); any other address is patched on the cartridge bus (PAR 2 and 3). 7E000000 is the device's
    /// empty code. A work RAM mirror (0000-1FFF of banks 00-3F and 80-BF) is written as the RAM it shows (unverified what the
    /// devices do with it). The set-up codes (FExxxxxx / FFxxxxxx pre-boot writes, 00600000, DEADC0DE, C0DEnn00) are refused.
    /// </summary>
    static bool TrySnesPar(string d, out Cheat? cheat, out string error)
    {
        int addr = (int)Num(d, 0, 6), value = (int)Num(d, 6, 2);
        if (d == "7E000000") { cheat = Nothing(d); error = ""; return true; }
        if (d is "00600000" or "DEADC0DE" || d.StartsWith("C0DE", StringComparison.Ordinal) || addr >= 0xFE0000)
            return Fail(out cheat, out error, $"{d} is a Pro Action Replay set-up code (not supported)");
        int bank = addr >> 16, off = addr & 0xFFFF;
        if (bank is 0x7E or 0x7F) { cheat = Ram(d, addr, value, 1); error = ""; return true; }
        if ((bank & 0x40) == 0 && off < 0x2000) { cheat = Ram(d, 0x7E0000 | off, value, 1); error = ""; return true; }
        if ((bank & 0x40) == 0 && off < 0x6000) return Fail(out cheat, out error, $"{addr:X6} is a register, not RAM or ROM");
        cheat = Rom(d, addr, value, 1);
        error = "";
        return true;
    }

    /// <summary>
    /// Game Genie DDAA-AAAA (fullsnes "Code Formats"): the digits in the device's order (<see cref="SnesGenieHex"/>), DD the
    /// value, AAAAAA the address with its bits shuffled: the code's bits ijklqrst opabcduv wxefghmn are the address's
    /// abcdefgh ijklmnop qrstuvwx. The device patches ROM and cartridge RAM, never work RAM.
    /// </summary>
    static bool TrySnesGenie(string d, out Cheat? cheat, out string error)
    {
        long v = 0;
        foreach (char ch in d)
        {
            int n = SnesGenieHex.IndexOf(ch, StringComparison.Ordinal);
            if (n < 0) return Fail(out cheat, out error, $"'{ch}' is not a Game Genie digit (0-9, A-F)");
            v = v << 4 | (uint)n;
        }
        int value = (int)(v >> 24);
        int addr = (int)Permute(v & 0xFFFFFF, "ijklqrstopabcduvwxefghmn", "abcdefghijklmnopqrstuvwx");
        if ((addr >> 16) is 0x7E or 0x7F) return Fail(out cheat, out error, "The Game Genie does not patch work RAM (7E0000-7FFFFF)");
        cheat = Rom(d[..4] + "-" + d[4..], addr, value, 1);
        error = "";
        return true;
    }
}
