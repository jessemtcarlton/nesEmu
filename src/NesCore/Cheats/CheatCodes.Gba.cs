namespace NesCore;

// Game Boy Advance devices (GBATEK "GBA Cheat Codes").
public static partial class CheatCodes
{
    /// <summary>GameShark / Action Replay v1-v2 seeds at power on (GBATEK "Gameshark Encryption").</summary>
    static readonly uint[] GsSeeds = [0x09F4FBBD, 0x9681884A, 0x352027E9, 0xF3DEE5A7];
    /// <summary>Pro Action Replay v3 seeds (GBATEK "Pro Action Replay V3 Encryption").</summary>
    static readonly uint[] ParV3Seeds = [0x7AA9648F, 0x7FAE6994, 0xC0EFAAD5, 0x42712C57];

    /// <summary>RetroArch's files split a code in two at its space ("8200A554+009F"): an 8-digit half and the 4 or 8 digits that
    /// follow it are one code again.</summary>
    static string[] GbaJoinHalves(string[] tokens)
    {
        var r = new List<string>();
        for (int i = 0; i < tokens.Length; i++)
        {
            string t = tokens[i].Replace(" ", "", StringComparison.Ordinal);
            if (t.Length == 8 && AllHex(t) && i + 1 < tokens.Length && tokens[i + 1].Length is 4 or 8 && AllHex(tokens[i + 1])) { r.Add(t + tokens[i + 1]); i++; }
            else r.Add(t);
        }
        return [.. r];
    }

    /// <summary>A Game Boy Advance code: 12 hex digits CodeBreaker, 16 GameShark / Action Replay (raw or encrypted).</summary>
    static bool TryGba(string s, out Cheat? cheat, out string error)
    {
        string d = s.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        if (!AllHex(d) || d.Length is not (12 or 16))
            return Fail(out cheat, out error, "GBA codes are CodeBreaker XXXXXXXX YYYY or GameShark / Action Replay XXXXXXXX YYYYYYYY (or ADDR=VV)");
        uint x = (uint)Num(d, 0, 8);
        string code = d[..8] + "+" + d[8..];
        if (d.Length == 12) return TryCodeBreaker(code, x, (uint)Num(d, 8, 4), out cheat, out error);
        uint y = (uint)Num(d, 8, 8);
        // Raw and encrypted codes look alike. The raw forms whose unused bits must be zero are tried first (a random encrypted
        // pair rarely fits them), then the two decryptions, then the raw forms that take any value (a 32-bit write, a v3 I/O
        // word) - so an encrypted code that happens to start like one of those is still read as the device reads it.
        error = "";
        if (GsRaw(code, x, y, true, out cheat) || ParV3Raw(code, x, y, true, out cheat)) return true;
        if (x == 0xDEADFACE) return Fail(out cheat, out error, "DEADFACE changes the device's encryption seeds (not supported)");
        var (gx, gy) = Decrypt(x, y, GsSeeds);
        if (GsRaw(code, gx, gy, false, out cheat)) return true;
        var (px, py) = Decrypt(x, y, ParV3Seeds);
        if (ParV3Raw(code, px, py, false, out cheat)) return true;
        if (GsRaw(code, x, y, false, out cheat) || ParV3Raw(code, x, y, false, out cheat)) return true;
        return Fail(out cheat, out error, "Not a GameShark or Action Replay RAM write, ROM patch or enable code (an unsupported type, or other seeds)");
    }

    /// <summary>
    /// CodeBreaker / Xploder (GBATEK "Codebreaker Codes"): 3aaaaaaa 00yy writes a byte, 8aaaaaaa yyyy a halfword; the enable
    /// codes (0: game ID, 1: hook) are accepted and need nothing. Encrypted codes (after a 9 code), conditions, slides, OR / AND
    /// / add codes are refused.
    /// </summary>
    static bool TryCodeBreaker(string code, uint x, uint y, out Cheat? cheat, out string error)
    {
        uint type = x >> 28, addr = x & 0x0FFFFFFF;
        error = "";
        switch (type)
        {
            case 0 or 1: cheat = Nothing(code); return true;
            case 3: cheat = Ram(code, addr, y & 0xFF, 1); return true;
            case 8: cheat = Ram(code, addr & ~1u, y, 2); return true;
            case 9: return Fail(out cheat, out error, "Encrypted CodeBreaker codes (after a 9 code) are not supported");
            default: return Fail(out cheat, out error, $"CodeBreaker code type {type:X} is not supported (3 and 8 are)");
        }
    }

    /// <summary>A plausible work RAM, I/O or video address for a code that writes memory.</summary>
    static bool GbaWritable(uint a) => (a >> 24) is 2 or 3 or 4 or 5 or 6 or 7 or 0x0E;

    /// <summary>
    /// GameShark / Action Replay v1-v2 decrypted codes (GBATEK "Gameshark RAW Codes"): 0aaaaaaa 000000xx, 1aaaaaaa 0000xxxx,
    /// 2aaaaaaa xxxxxxxx write 8, 16 and 32 bits; 6 0aaaaaa y000xxxx patches the ROM halfword at 8000000h + aaaaaa * 2; the hook
    /// (Faaaaaaa 00000x0y) and game ID (xxxxxxxx 001DC0DE) codes need nothing. False when the words are not one of these;
    /// with <paramref name="strictOnly"/> also for the 32-bit write, whose value can be anything.
    /// </summary>
    static bool GsRaw(string code, uint x, uint y, bool strictOnly, out Cheat? cheat)
    {
        cheat = null;
        uint type = x >> 28, addr = x & 0x0FFFFFFF;
        if (y == 0x001DC0DE) { cheat = Nothing(code); return true; }
        if (strictOnly && type == 2) return false;
        switch (type)
        {
            case 0 when y >> 8 == 0 && GbaWritable(addr): cheat = Ram(code, addr, y, 1); return true;
            case 1 when y >> 16 == 0 && GbaWritable(addr) && (addr & 1) == 0: cheat = Ram(code, addr, y, 2); return true;
            case 2 when GbaWritable(addr) && (addr & 3) == 0: cheat = Ram(code, addr, y, 4); return true;
            case 6 when (x >> 24) == 0x60 && (y & 0x0FFF0000) == 0 && (y >> 28) <= 2:
                cheat = Rom(code, 0x08000000 + (long)(x & 0xFFFFFF) * 2, y & 0xFFFF, 2);
                return true;
            case 0xF when (y & 0xFFFFF0F0) == 0 && (addr >> 24) is 8 or 9: cheat = Nothing(code); return true;
            default: return false;
        }
    }

    /// <summary>
    /// Pro Action Replay v3 decrypted codes (GBATEK "Pro Action Replay V3 - RAW Codes"): 00aaaaaa xxxxxxyy fills xxxxxx + 1 bytes,
    /// 02aaaaaa xxxxyyyy fills xxxx + 1 halfwords, 04aaaaaa yyyyyyyy writes a word (address a0aaaaa: the first digit is the
    /// region); C6 / C7 write the I/O area; the hook (C4) and ID codes need nothing. Two-line codes (ROM patches, button codes)
    /// and conditions are refused. False when the words are not one of these; with <paramref name="strictOnly"/> also for the
    /// word writes (04, C7), whose value can be anything.
    /// </summary>
    static bool ParV3Raw(string code, uint x, uint y, bool strictOnly, out Cheat? cheat)
    {
        cheat = null;
        uint tt = x >> 24;
        uint addr = ((x >> 20) & 0xF) << 24 | (x & 0xFFFFF);
        if (y == 0x001DC0DE || (tt == 0xC4 && y >> 16 == 0)) { cheat = Nothing(code); return true; }
        if (x == 0) return false; // two-line codes and the end of the list
        if (strictOnly && tt is 0x04 or 0xC7) return false;
        switch (tt)
        {
            case 0x00 when GbaWritable(addr) && (y >> 8) < 0x400:
                cheat = Fill(code, addr, y & 0xFF, 1, (int)(y >> 8) + 1);
                return true;
            case 0x02 when GbaWritable(addr) && (addr & 1) == 0 && (y >> 16) < 0x200:
                cheat = Fill(code, addr, y & 0xFFFF, 2, (int)(y >> 16) + 1);
                return true;
            case 0x04 when GbaWritable(addr) && (addr & 3) == 0: cheat = Ram(code, addr, y, 4); return true;
            case 0xC6 when (y >> 16) == 0: cheat = Ram(code, 0x04000000 | (x & 0xFFFFFF), y, 2); return true;
            case 0xC7: cheat = Ram(code, 0x04000000 | (x & 0xFFFFFF), y, 4); return true;
            default: return false;
        }
    }

    static Cheat Fill(string code, uint addr, uint value, int size, int count)
    {
        if (count == 1) return Ram(code, addr, value, size);
        var parts = new List<Cheat>(count);
        for (int i = 0; i < count; i++) parts.Add(Ram(code, addr + (uint)(i * size), value, size));
        var c = Cheat.Combine(parts);
        c.Code = code;
        return c;
    }

    /// <summary>The inverse of the devices' encryption (GBATEK "Gameshark Encryption": 32 rounds of A += (V*16+S0) XOR
    /// (V+I*9E3779B9h) XOR (V/32+S1), then V the same way with A, S2, S3; run backwards).</summary>
    public static (uint A, uint V) Decrypt(uint a, uint v, uint[] s)
    {
        const uint delta = 0x9E3779B9;
        for (uint i = 32; i >= 1; i--)
        {
            uint sum = unchecked(i * delta);
            v = unchecked(v - (((a << 4) + s[2]) ^ (a + sum) ^ ((a >> 5) + s[3])));
            a = unchecked(a - (((v << 4) + s[0]) ^ (v + sum) ^ ((v >> 5) + s[1])));
        }
        return (a, v);
    }
}
