using System.Text;

namespace NesCore;

public enum CheatKind { Rom, Ram }

/// <summary>One cheat code (Game Genie, raw ROM patch, or RAM freeze) and its decoded form.</summary>
public sealed class Cheat
{
    public string Code = "";
    public string Description = "";
    public bool Enabled = true;
    /// <summary>Added by a Lua script (emu.addCheat): applied and listed, but never written to the cheat file.</summary>
    public bool Transient;
    public CheatKind Kind;
    public int Address;
    public int Value;
    /// <summary>Compare byte (ROM cheats only); -1 = unconditional.</summary>
    public int Compare = -1;
    /// <summary>Multi-code cheat ("CODE1+CODE2+..."): the decoded parts, applied together. Null for a single code
    /// (then Kind/Address/Value/Compare describe it; for a multi-code cheat they mirror the first part).</summary>
    public Cheat[]? Parts;

    /// <summary>The single codes this cheat applies (itself, or its parts).</summary>
    public IEnumerable<Cheat> Codes => Parts ?? (IEnumerable<Cheat>)new[] { this };

    /// <summary>Human readable decode, e.g. "ROM $91D9 = $AD" or "ROM $91D9: if $A5 then $AD".</summary>
    public string Describe()
        => Parts != null ? string.Join("; ", Parts.Select(p => p.Describe()))
         : Kind == CheatKind.Ram ? $"RAM ${Address:X4} = ${Value:X2} (every frame)"
         : Compare >= 0 ? $"ROM ${Address:X4}: if ${Compare:X2} then ${Value:X2}"
         : $"ROM ${Address:X4} = ${Value:X2}";

    /// <summary>Combines several single codes into one cheat (one code = that code itself).</summary>
    public static Cheat Combine(IReadOnlyList<Cheat> parts)
    {
        if (parts.Count == 0) throw new ArgumentException("no codes", nameof(parts));
        if (parts.Count == 1) return parts[0];
        var flat = parts.SelectMany(p => p.Codes).ToArray();
        var f = flat[0];
        return new Cheat
        {
            Code = string.Join("+", flat.Select(p => p.Code)), Kind = f.Kind, Address = f.Address, Value = f.Value, Compare = f.Compare, Parts = flat,
        };
    }
}

/// <summary>
/// The active cheat list. ROM cheats become a 32 KB lookup table consulted by <see cref="Nes"/> only for reads at $8000+
/// (the table reference is null when no ROM cheat is enabled, so there is no cost otherwise). RAM cheats are re-poked once
/// per frame. Not part of save states. Call <see cref="Changed"/> after editing <see cref="Items"/> or toggling a cheat.
/// </summary>
public sealed class CheatSet
{
    public readonly List<Cheat> Items = new();

    /// <summary>Per-address override entries for $8000-$FFFF (0 = none); null when no ROM cheat is active.</summary>
    int[]? _table;
    Cheat[] _freeze = Array.Empty<Cheat>();

    public bool AnyActive => _table != null || HasFreeze;

    /// <summary>The RAM-search address list whose frozen values are also applied at frame start (set by <see cref="Nes"/>).</summary>
    internal WatchList? Watch;
    /// <summary>When true nothing is applied (netplay: cheats and freezes would desync). ROM cheats are switched off via Enabled instead.</summary>
    public bool Suspended;
    /// <summary>RetroAchievements hardcore mode: no cheat of any kind (ROM codes, RAM freezes, RAM-search freezes) applies.</summary>
    public volatile bool Blocked;

    /// <summary>Rebuilds the lookup table / freeze list from <see cref="Items"/> (call after any edit).</summary>
    public void Changed()
    {
        int[]? table = null;
        var freeze = new List<Cheat>();
        foreach (var c in Items.ToArray())
        {
            if (!c.Enabled) continue;
            foreach (var p in c.Codes)
            {
                if (p.Kind == CheatKind.Ram) { freeze.Add(p); continue; }
                table ??= new int[0x8000];
                // bits 0-7 value, 8-15 compare, bit 16 has-compare, bit 17 present
                table[p.Address - 0x8000] = p.Value | (p.Compare >= 0 ? (p.Compare << 8) | (1 << 16) : 0) | (1 << 17);
            }
        }
        _freeze = freeze.ToArray();
        _table = table;
    }

    internal bool HasRomTable => _table != null && !Blocked;
    internal bool HasFreeze => !Suspended && !Blocked && (_freeze.Length != 0 || (Watch?.HasFrozen ?? false));

    /// <summary>Called by Nes for reads at $8000+ when a table exists. <paramref name="r"/> is the mapper's value (-1 = open bus).</summary>
    internal int ApplyRead(ushort addr, int r)
    {
        var t = _table;
        if (t == null) return r;
        int e = t[addr - 0x8000];
        if (e == 0) return r;
        if ((e & (1 << 16)) != 0 && r != ((e >> 8) & 0xFF)) return r;
        return e & 0xFF;
    }

    internal void ApplyFreeze(Nes nes)
    {
        foreach (var c in _freeze) nes.Poke((ushort)c.Address, (byte)c.Value);
        Watch?.Apply(nes);
    }

    public Cheat Add(string code, string description = "", bool enabled = true)
    {
        if (!TryParse(code, out var c, out var err)) throw new FormatException(err);
        c!.Description = description;
        c.Enabled = enabled;
        Items.Add(c);
        Changed();
        return c;
    }

    /// <summary>Appends cheats whose code is not in the list yet (call <see cref="Changed"/> afterwards). Returns how many were added.</summary>
    public int AddNew(IEnumerable<Cheat> cheats)
    {
        int n = 0;
        foreach (var c in cheats)
        {
            if (Items.Any(x => string.Equals(x.Code, c.Code, StringComparison.OrdinalIgnoreCase))) continue;
            Items.Add(c);
            n++;
        }
        return n;
    }

    // ------------------------------------------------------------------ persistence
    /// <summary>One cheat per line: "+ CODE description" (enabled) or "- CODE description" (disabled). '#' lines are comments.</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        foreach (var c in Items)
            if (!c.Transient) sb.Append(c.Enabled ? "+ " : "- ").Append(c.Code).Append(' ').Append(c.Description.Replace('\r', ' ').Replace('\n', ' ')).Append('\n');
        return sb.ToString();
    }

    /// <summary>Replaces the list from <see cref="ToText"/> output; unparseable lines are skipped.</summary>
    public void LoadText(string text)
    {
        Items.Clear();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            bool enabled = true;
            if (line[0] == '+' || line[0] == '-') { enabled = line[0] == '+'; line = line[1..].TrimStart(); }
            int sp = line.IndexOfAny(new[] { ' ', '\t' });
            string code = sp < 0 ? line : line[..sp];
            string desc = sp < 0 ? "" : line[(sp + 1)..].Trim();
            if (TryParse(code, out var c, out _)) { c!.Description = desc; c.Enabled = enabled; Items.Add(c); }
        }
        Changed();
    }

    // ------------------------------------------------------------------ parsing
    const string GgAlphabet = "APZLGITYEOXUKSVN";

    /// <summary>Parses a Game Genie (6/8 letters), raw "AAAA:VV" / "AAAA?CC:VV" or RAM "AAAA=VV" code, or several of them
    /// joined with '+' (a multi-code cheat, all parts applied together).</summary>
    public static bool TryParse(string input, out Cheat? cheat, out string error)
    {
        cheat = null; error = "";
        string s = (input ?? "").Trim().ToUpperInvariant();
        if (s.Length == 0) { error = "Empty code"; return false; }
        if (s.Contains('+'))
        {
            var parts = new List<Cheat>();
            foreach (var part in s.Split('+'))
            {
                if (!TryParseSingle(part.Trim(), out var pc, out error)) { error = $"'{part.Trim()}': {error}"; return false; }
                parts.Add(pc!);
            }
            cheat = Cheat.Combine(parts);
            return true;
        }
        return TryParseSingle(s, out cheat, out error);
    }

    static bool TryParseSingle(string s, out Cheat? cheat, out string error)
    {
        cheat = null; error = "";
        if (s.Length == 0) { error = "Empty code"; return false; }

        if (s.IndexOfAny(new[] { ':', '=', '?' }) >= 0) return TryParseRaw(s, out cheat, out error);

        if (s.Length != 6 && s.Length != 8) { error = "Game Genie codes are 6 or 8 letters (or use AAAA:VV, AAAA?CC:VV, AAAA=VV)"; return false; }
        var n = new int[s.Length];
        for (int i = 0; i < s.Length; i++)
        {
            n[i] = GgAlphabet.IndexOf(s[i]);
            if (n[i] < 0) { error = $"'{s[i]}' is not a Game Genie letter (valid: {GgAlphabet})"; return false; }
        }
        bool eight = s.Length == 8;
        // (the 3rd letter's bit 3 is the "8-letter" flag on real hardware; like most emulators we go by the length instead)
        int addr = 0x8000 | ((n[3] & 7) << 12) | ((n[5] & 7) << 8) | ((n[4] & 8) << 8) | ((n[2] & 7) << 4) | ((n[1] & 8) << 4) | (n[4] & 7) | (n[3] & 8);
        int value = ((n[1] & 7) << 4) | ((n[0] & 8) << 4) | (n[0] & 7) | (eight ? (n[7] & 8) : (n[5] & 8));
        int cmp = eight ? ((n[7] & 7) << 4) | ((n[6] & 8) << 4) | (n[6] & 7) | (n[5] & 8) : -1;
        cheat = new Cheat { Code = s, Kind = CheatKind.Rom, Address = addr, Value = value, Compare = cmp };
        return true;
    }

    static bool TryParseRaw(string s, out Cheat? cheat, out string error)
    {
        cheat = null; error = "";
        int eq = s.IndexOf('=');
        if (eq >= 0)
        {
            if (!Hex(s[..eq], 4, out int a) || !Hex(s[(eq + 1)..], 2, out int v)) { error = "Expected AAAA=VV (hex)"; return false; }
            if (!(a < 0x2000 || (a >= 0x6000 && a < 0x8000))) { error = "RAM codes must be in $0000-$1FFF or $6000-$7FFF"; return false; }
            cheat = new Cheat { Code = $"{a:X4}={v:X2}", Kind = CheatKind.Ram, Address = a, Value = v };
            return true;
        }
        int colon = s.IndexOf(':');
        if (colon < 0) { error = "Expected AAAA:VV or AAAA?CC:VV"; return false; }
        string left = s[..colon];
        int q = left.IndexOf('?');
        int cmp = -1;
        string addrText = q < 0 ? left : left[..q];
        if (q >= 0 && !Hex(left[(q + 1)..], 2, out cmp)) { error = "Compare must be 1-2 hex digits"; return false; }
        if (!Hex(addrText, 4, out int addr) || !Hex(s[(colon + 1)..], 2, out int val)) { error = "Expected AAAA:VV (hex)"; return false; }
        if (addr < 0x8000) { error = "ROM codes must be in $8000-$FFFF (use AAAA=VV for RAM)"; return false; }
        cheat = new Cheat
        {
            Code = cmp >= 0 ? $"{addr:X4}?{cmp:X2}:{val:X2}" : $"{addr:X4}:{val:X2}",
            Kind = CheatKind.Rom, Address = addr, Value = val, Compare = cmp,
        };
        return true;
    }

    static bool Hex(string t, int maxDigits, out int v)
    {
        v = 0;
        if (t.Length == 0 || t.Length > maxDigits) return false;
        foreach (char ch in t)
        {
            if (!Uri.IsHexDigit(ch)) return false;
            v = v * 16 + Convert.ToInt32(ch.ToString(), 16);
        }
        return true;
    }

    /// <summary>Decodes an 8-hex-digit Pro Action Rocky code (a ROM patch with compare value) to "AAAA?CC:VV" form.</summary>
    public static bool TryDecodeProActionRocky(string code, out string raw)
    {
        raw = "";
        code = (code ?? "").Trim();
        if (code.Length != 8 || !uint.TryParse(code, System.Globalization.NumberStyles.HexNumber, null, out uint par)) return false;
        // bit positions of the decrypted bits: 15 address bits, 8 compare bits, 8 value bits (most significant input bit first)
        ReadOnlySpan<byte> shifts = [3, 13, 14, 1, 6, 9, 5, 0, 12, 7, 2, 8, 10, 11, 4, 19, 21, 23, 22, 20, 17, 16, 18, 29, 31, 24, 26, 25, 30, 27, 28];
        uint key = 0x7E5EE93A, xor = 0x5C184B91, result = 0;
        par >>= 1; // bit 0 is unused
        for (int i = 30; i >= 0; i--)
        {
            if ((((key ^ par) >> 30) & 1) != 0) { result |= 1u << shifts[i]; key ^= xor; }
            par <<= 1; key <<= 1;
        }
        int addr = (int)(result & 0x7FFF) + 0x8000, value = (int)(result >> 24) & 0xFF, cmp = (int)(result >> 16) & 0xFF;
        raw = $"{addr:X4}?{cmp:X2}:{value:X2}";
        return true;
    }

    /// <summary>Encodes address ($8000-$FFFF), value and optional compare (-1 = none) as a 6- or 8-letter Game Genie code.</summary>
    public static string EncodeGameGenie(int addr, int value, int compare = -1)
    {
        bool eight = compare >= 0;
        var n = new int[eight ? 8 : 6];
        n[0] = (value & 7) | ((value >> 4) & 8);
        n[1] = ((value >> 4) & 7) | ((addr >> 4) & 8);
        n[2] = ((addr >> 4) & 7) | (eight ? 8 : 0);
        n[3] = ((addr >> 12) & 7) | (addr & 8);
        n[4] = (addr & 7) | ((addr >> 8) & 8);
        if (eight)
        {
            n[5] = ((addr >> 8) & 7) | (compare & 8);
            n[6] = (compare & 7) | ((compare >> 4) & 8);
            n[7] = ((compare >> 4) & 7) | (value & 8);
        }
        else n[5] = ((addr >> 8) & 7) | (value & 8);
        var sb = new StringBuilder();
        foreach (int x in n) sb.Append(GgAlphabet[x]);
        return sb.ToString();
    }
}
