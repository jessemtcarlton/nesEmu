using NesCore;

/// <summary>Game Genie decoder / cheat engine checks. Usage: cheattest</summary>
static class CheatTest
{
    static int _fail;
    static void Check(bool ok, string what)
    {
        if (!ok) { _fail++; Console.WriteLine("FAIL: " + what); }
    }

    /// <summary>Minimal NROM-128 image: PRG filled with a pattern, reset vector $8000, 8 KB CHR RAM-less zero CHR.</summary>
    public static byte[] SyntheticRom()
    {
        var d = new byte[16 + 0x4000 + 0x2000];
        d[0] = (byte)'N'; d[1] = (byte)'E'; d[2] = (byte)'S'; d[3] = 0x1A; d[4] = 1; d[5] = 1;
        for (int i = 0; i < 0x4000; i++) d[16 + i] = (byte)(i * 31 + 7);
        // JMP $8000 loop at $8000
        d[16] = 0x4C; d[17] = 0x00; d[18] = 0x80;
        d[16 + 0x3FFC] = 0x00; d[16 + 0x3FFD] = 0x80;
        return d;
    }

    public static int Run(string[] a)
    {
        // --- published examples (Game Genie technical notes / widely used SMB codes)
        Decode("SXIOPO", 0x91D9, 0xAD, -1);
        Decode("GOSSIP", 0xD1DD, 0x14, -1);
        Decode("sxiopo", 0x91D9, 0xAD, -1); // case-insensitive
        // all-A code decodes to address $8000 value 0
        Decode("AAAAAA", 0x8000, 0x00, -1);
        Decode("AAEAAAAA", 0x8000, 0x00, 0x00);

        // --- encode/decode round trip, exhaustive over addresses, pseudo-random values/compares
        var rng = new Random(1234);
        for (int addr = 0x8000; addr <= 0xFFFF; addr++)
        {
            for (int k = 0; k < 6; k++)
            {
                int v = k == 0 ? addr & 0xFF : rng.Next(256);
                int c = k < 3 ? -1 : (k == 3 ? 0 : rng.Next(256));
                string code = CheatSet.EncodeGameGenie(addr, v, c);
                Check(code.Length == (c >= 0 ? 8 : 6), $"length of {code}");
                if (!CheatSet.TryParse(code, out var ch, out var err)) { Check(false, $"parse {code}: {err}"); continue; }
                if (ch!.Address != addr || ch.Value != v || ch.Compare != c)
                {
                    Check(false, $"roundtrip {addr:X4} {v:X2} {c} -> {code} -> {ch.Address:X4} {ch.Value:X2} {ch.Compare}");
                    goto doneRoundTrip;
                }
            }
        }
        doneRoundTrip:

        // --- raw / RAM forms and invalid codes
        Raw("8123:5A", CheatKind.Rom, 0x8123, 0x5A, -1);
        Raw("c000?12:34", CheatKind.Rom, 0xC000, 0x34, 0x12);
        Raw("0075=09", CheatKind.Ram, 0x0075, 0x09, -1);
        Raw("6010=FF", CheatKind.Ram, 0x6010, 0xFF, -1);
        foreach (var bad in new[] { "", "SXIOP", "SXIOPOX", "SXIOPB", "8123:ZZ", "0123:45", "2002=01", "12345:00", "8000?:01" })
            Check(!CheatSet.TryParse(bad, out _, out var e) && e.Length > 0, $"'{bad}' should be rejected");

        // --- engine: a code changes a read, compare gating, RAM freeze, disable
        var rom = SyntheticRom();
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, rom));
        byte orig = nes.CpuRead(0x8123);
        Check(orig == rom[16 + 0x123], "baseline read");
        Check(!nes.Cheats.AnyActive, "no cheats active by default");

        nes.Cheats.Add(CheatSet.EncodeGameGenie(0x8123, orig ^ 0xFF));
        Check(nes.CpuRead(0x8123) == (byte)(orig ^ 0xFF), "6-letter code overrides read");
        Check(nes.CpuRead(0x8124) == rom[16 + 0x124], "neighbouring address unaffected");
        Check(nes.Peek(0x8123) == orig, "debugger peek bypasses cheats");

        var c8 = nes.Cheats.Add(CheatSet.EncodeGameGenie(0x8200, 0x42, rom[16 + 0x200] ^ 1));
        Check(nes.CpuRead(0x8200) == rom[16 + 0x200], "8-letter code with wrong compare does nothing");
        nes.Cheats.Items.Remove(c8);
        nes.Cheats.Add(CheatSet.EncodeGameGenie(0x8200, 0x42, rom[16 + 0x200]));
        Check(nes.CpuRead(0x8200) == 0x42, "8-letter code with matching compare applies");

        var raw = nes.Cheats.Add("8300?" + rom[16 + 0x300].ToString("X2") + ":99");
        Check(nes.CpuRead(0x8300) == 0x99 && nes.CpuRead(0xC300) == rom[16 + 0x300], "raw compare code applies at one address only");

        raw.Enabled = false; nes.Cheats.Changed();
        Check(nes.CpuRead(0x8300) == rom[16 + 0x300], "disabled code stops applying");

        nes.Cheats.Add("0010=55");
        nes.Ram[0x10] = 0;
        nes.RunFrame();
        Check(nes.Ram[0x10] == 0x55, "RAM freeze code writes every frame");
        nes.Ram[0x10] = 0; nes.RunFrame();
        Check(nes.Ram[0x10] == 0x55, "RAM freeze code re-applies next frame");

        // persistence
        string text = nes.Cheats.ToText();
        var set2 = new CheatSet();
        set2.LoadText("# comment\n" + text + "garbage line\n");
        Check(set2.Items.Count == nes.Cheats.Items.Count, $"text round trip count ({set2.Items.Count} vs {nes.Cheats.Items.Count})");
        for (int i = 0; i < set2.Items.Count && i < nes.Cheats.Items.Count; i++)
            Check(set2.Items[i].Code == nes.Cheats.Items[i].Code && set2.Items[i].Enabled == nes.Cheats.Items[i].Enabled, "text round trip item " + i);
        var sd = new CheatSet(); sd.Add("8000:01", "my description here", false);
        var sd2 = new CheatSet(); sd2.LoadText(sd.ToText());
        Check(sd2.Items.Count == 1 && sd2.Items[0].Description == "my description here" && !sd2.Items[0].Enabled, "description/enabled round trip");

        // multi-code cheats ('+'-joined): all parts apply, one enable flag, text round trip
        var multi = nes.Cheats.Add("0020=11+0021=22+" + CheatSet.EncodeGameGenie(0x8400, 0x77), "multi");
        Check(multi.Parts?.Length == 3, "multi-code cheat has 3 parts");
        nes.RunFrame();
        Check(nes.Ram[0x20] == 0x11 && nes.Ram[0x21] == 0x22 && nes.CpuRead(0x8400) == 0x77, "multi-code parts all apply");
        multi.Enabled = false; nes.Cheats.Changed();
        Check(nes.CpuRead(0x8400) == rom[16 + 0x400], "disabling a multi-code cheat disables every part");
        var ms = new CheatSet(); ms.LoadText(nes.Cheats.ToText());
        Check(ms.Items.Any(c => c.Parts?.Length == 3 && c.Description == "multi" && !c.Enabled), "multi-code text round trip");
        Check(!CheatSet.TryParse("0020=11+ZZZZ", out _, out _), "multi-code with a bad part is rejected");

        ImportTests();

        // state independence: cheats must not alter save-state bytes
        var s1 = nes.SaveState();
        nes.Cheats.Items.Clear(); nes.Cheats.Changed();
        nes.LoadState(s1);
        Check(!nes.Cheats.AnyActive, "loading a state does not touch cheats");

        Console.WriteLine(_fail == 0 ? "cheattest: all checks passed" : $"cheattest: {_fail} FAILURES");
        return _fail == 0 ? 0 : 1;
    }

    static void ImportTests()
    {
        // ---- RetroArch .cht
        string cht = @"cheats = 6

cheat0_desc = ""Infinite Time""
cheat0_code = ""05EE:09+05EF:09+05F0:09""
cheat0_enable = false

cheat1_desc = ""Invincible""
cheat1_code = ""SXIOPO""
cheat1_enable = true

cheat2_desc = ""ROM patch""
cheat2_code = ""C123?05:EA""
cheat2_enable = false

cheat3_desc = ""Broken""
cheat3_code = ""*ZZZZZZ""
cheat3_enable = false

cheat4_address = ""816""
cheat4_big_endian = ""false""
cheat4_cheat_type = ""1""
cheat4_code = """"
cheat4_desc = ""Infinite lives""
cheat4_enable = ""false""
cheat4_handler = ""1""
cheat4_memory_search_size = ""4""
cheat4_repeat_count = ""1""
cheat4_value = ""772""

cheat5_desc = ""Bits""
cheat5_address = ""16""
cheat5_memory_search_size = ""0""
cheat5_value = ""1""
";
        Check(CheatImport.IsRetroArch(cht), "RetroArch format detected");
        var r = CheatImport.Parse(cht);
        Check(r.Cheats.Count == 4 && r.Skipped == 2, $"RetroArch import: {r.Summary} ({string.Join("; ", r.Notes)})");
        if (r.Cheats.Count == 4)
        {
            var t = r.Cheats[0];
            Check(t.Description == "Infinite Time" && t.Parts?.Length == 3 && t.Parts.All(p => p.Kind == CheatKind.Ram) && t.Parts[2].Address == 0x5F0 && !t.Enabled,
                "'+'-joined RAM codes -> one multi-code RAM cheat: " + t.Code);
            Check(r.Cheats[1].Code == "SXIOPO" && r.Cheats[1].Enabled, "Game Genie entry keeps enable flag");
            Check(r.Cheats[2].Kind == CheatKind.Rom && r.Cheats[2].Compare == 5 && r.Cheats[2].Address == 0xC123, "AAAA?CC:VV ROM code");
            var l = r.Cheats[3];
            Check(l.Parts?.Length == 2 && l.Parts[0].Address == 0x330 && l.Parts[0].Value == 0x04 && l.Parts[1].Address == 0x331 && l.Parts[1].Value == 0x03,
                "RetroArch handler-1 16-bit RAM cheat (816 = $0330, 772 = $0304 little endian): " + l.Code);
        }

        // ---- pasted lists (GameHacking.org style)
        string list = @"Infinite lives  SZKZGZVG
Start on world 8 - AAAAAA
0035:09 Max power
00075509
Keep powerups
SXIOPO
SXIOPO
GOSSIP

never mind this text
8123:ZZ
Kisses everyone
";
        var p = CheatImport.ParseList(list);
        Check(p.Cheats.Count == 5, $"list import count: {p.Summary}: " + string.Join(" | ", p.Cheats.Select(c => c.Code + "=" + c.Description)));
        if (p.Cheats.Count == 5)
        {
            Check(p.Cheats[0].Code == "SZKZGZVG" && p.Cheats[0].Description == "Infinite lives", "description before code");
            Check(p.Cheats[1].Code == "AAAAAA" && p.Cheats[1].Description == "Start on world 8", "description with dash separator");
            Check(p.Cheats[2].Kind == CheatKind.Ram && p.Cheats[2].Address == 0x35 && p.Cheats[2].Value == 9 && p.Cheats[2].Description == "Max power", "PAR-style AAAA:VV below $8000 -> RAM, description after");
            Check(p.Cheats[3].Kind == CheatKind.Ram && p.Cheats[3].Address == 0x755 && p.Cheats[3].Value == 9, "PAR 00AAAAVV -> RAM $0755=09");
            Check(p.Cheats[4].Parts?.Length == 3 && p.Cheats[4].Description == "Keep powerups", "description line + following code lines -> one multi-code cheat");
            Check(p.Cheats.All(c => !c.Enabled), "pasted cheats are not enabled");
        }
        Check(p.Skipped == 3, "skipped lines counted (" + p.Skipped + "): " + string.Join("; ", p.Notes));
        Check(CheatImport.TryParseCode("00350009", out var par, out _) && par!.Address == 0x35 && par.Value == 9, "PAR AAAA00VV form (0035 00 09)");
        Check(CheatImport.TryParseCode("sxi-opo", out var dash, out _) && dash!.Code == "SXIOPO", "Game Genie with dash");
        Check(!CheatImport.TryParseCode("2002:01", out _, out _), "PPU register code rejected");
    }

    static void Decode(string code, int addr, int val, int cmp)
    {
        if (!CheatSet.TryParse(code, out var c, out var err)) { Check(false, $"{code}: {err}"); return; }
        Check(c!.Address == addr && c.Value == val && c.Compare == cmp, $"{code} -> {c.Address:X4}:{c.Value:X2}?{c.Compare}, expected {addr:X4}:{val:X2}?{cmp}");
    }

    static void Raw(string code, CheatKind k, int addr, int val, int cmp)
    {
        if (!CheatSet.TryParse(code, out var c, out var err)) { Check(false, $"{code}: {err}"); return; }
        Check(c!.Kind == k && c.Address == addr && c.Value == val && c.Compare == cmp, $"raw {code} decoded wrong");
    }
}
