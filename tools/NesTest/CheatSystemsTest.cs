using GbaCore;
using GbCore;
using MdCore;
using NesCore;
using NesCore.Scripting;
using NesCore.Systems;
using PceCore;
using SmsCore;
using SnesCore;

/// <summary>
/// `cheatsystest`: the cheat codes of every system but the NES (cheattest has the NES's). The decoders against the formats as
/// the public descriptions give them (the SMS Power "Game Genie" page's own C expressions, fullsnes's digit table and bit order,
/// GBATEK's encryption loop run forwards; the cleanroom note docs/cleanroom/CHEATS.md has the sources), the window hints, the
/// cheat files, and the codes applied on each core: synthetic cartridges whose program copies a ROM byte to RAM, so a ROM code
/// shows in RAM, and RAM codes written before each frame; netplay / hardcore suspension, RAM search's export and Lua's addCheat.
/// </summary>
static class CheatSystemsTest
{
    static int _fail, _checks;
    static void Check(bool ok, string what)
    {
        _checks++;
        if (!ok) { _fail++; Console.WriteLine("FAIL: " + what); }
    }

    public static int Run(string[] a)
    {
        GameBoyCodes();
        SuperNesCodes();
        MegaDriveCodes();
        SegaCodes();
        GbaCodes();
        RawCodes();
        N64Codes();
        Hints();
        Files();
        Apply();
        LuaAndRamSearch();
        Console.WriteLine(_fail == 0 ? $"cheatsystest: all {_checks} checks passed" : $"cheatsystest: {_fail} of {_checks} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static Cheat? P(ConsoleSystem sys, string code) => CheatCodes.TryParse(sys, code, out var c, out _) ? c : null;

    static void Expect(ConsoleSystem sys, string code, CheatKind kind, long addr, long value, int size = 1, int compare = -1, string? space = null)
    {
        var c = P(sys, code);
        bool ok = c != null && c.Parts == null && c.Kind == kind && c.Address == (int)addr && c.Value == unchecked((int)value) && c.Size == size
                  && c.Compare == compare && c.Space == space;
        Check(ok, $"{sys} '{code}' -> {kind} {addr:X} = {value:X} (size {size}, compare {compare}, space {space ?? "bus"})"
                  + (c == null ? ": not parsed" : $": got {c.Kind} {c.Address:X} = {c.Value:X} (size {c.Size}, compare {c.Compare}, space {c.Space ?? "bus"})"));
    }

    static void Refused(ConsoleSystem sys, string code)
        => Check(!CheatCodes.TryParse(sys, code, out _, out var err) && err.Length > 0, $"{sys} '{code}' refused with a reason");

    // ---------------------------------------------------------------- Game Boy

    static void GameBoyCodes()
    {
        var gb = ConsoleSystem.GameBoy;
        // GameShark ABCDEFGH: AB type, CD value, GHEF address (Pan Docs)
        Expect(gb, "01FF23C0", CheatKind.Ram, 0xC023, 0xFF);
        Expect(gb, "0163 80FF", CheatKind.Ram, 0xFF80, 0x63);
        Expect(ConsoleSystem.GameBoyColor, "01FF23C0", CheatKind.Ram, 0xC023, 0xFF);
        // 8b: cartridge RAM bank b; 9b: the Color's work RAM bank b (EnHacklopedia "Hacking Gameboy")
        Expect(gb, "810500A1", CheatKind.Ram, 0x2100, 0x05, space: "save");
        Expect(gb, "920710D0", CheatKind.Ram, 0x0010, 0x07, space: "wram-banks");
        Expect(gb, "910710D0", CheatKind.Ram, 0xD010, 0x07);
        Refused(gb, "01FF0080"); // 8000h: video RAM, not a GameShark address
        Refused(gb, "02FF00C0"); // type 02
        Refused(gb, "01FF00E0"); // echo RAM
        // Game Genie: the SMS Power page's C expressions on the 36-bit code (the Game Boy's device uses the same format, Pan Docs)
        var rng = new Random(77);
        int genie = 0, genieOk = 0;
        for (int i = 0; i < 4000; i++)
        {
            long code = (long)rng.Next() << 5 ^ rng.Next() & 0xFFFFFFFFFL;
            long address = ((code >> 16) & 0xfff) | ((code & 0xf000) ^ 0xf000);
            long reference = (((code >> 2) & 0x03) | ((code >> 6) & 0x3c) | ((code << 6) & 0xc0)) ^ 0xba;
            long value = code >> 28;
            string text = code.ToString("X9");
            text = text[..3] + "-" + text[3..6] + "-" + text[6..];
            var c = P(gb, text);
            if (address >= 0x8000) { if (c == null) genieOk++; genie++; continue; }
            genie++;
            if (c != null && c.Kind == CheatKind.Rom && c.Address == address && c.Value == value && c.Compare == reference && c.Code == text) genieOk++;
            else if (genie - genieOk < 4) Console.WriteLine($"  genie {text}: want {address:X4}={value:X2} ref {reference:X2}, got " + (c == null ? "none" : $"{c.Address:X4}={c.Value:X2} ref {c.Compare:X2}"));
        }
        Check(genieOk == genie, $"Game Boy Game Genie: {genieOk} of {genie} codes decode as the SMS Power expressions say (and past 7FFFh are refused)");
        // six digits: no reference; the address the same way
        Expect(gb, "3E5-C0F", CheatKind.Rom, 0x05C0, 0x3E);
        Expect(gb, "3E5C0F", CheatKind.Rom, 0x05C0, 0x3E);
        Expect(gb, "00A-1BF", CheatKind.Rom, 0x0A1B, 0x00);
        Refused(gb, "00A-1B0"); // F000h: past the cartridge's ROM
    }

    // ---------------------------------------------------------------- Super NES

    const string SnesGenieDigits = "DF4709156BC8A23E"; // fullsnes: the device's digits for 0-F

    /// <summary>The Super NES Game Genie code of a patch, as fullsnes words it: the address's bits abcdefgh ijklmnop qrstuvwx go to
    /// the code's ijklqrst opabcduv wxefghmn.</summary>
    static string SnesGenie(int value, int address)
    {
        const string addr = "abcdefghijklmnopqrstuvwx", code = "ijklqrstopabcduvwxefghmn";
        long bits = 0;
        for (int i = 0; i < 24; i++)
            if ((address >> (23 - addr.IndexOf(code[i], StringComparison.Ordinal)) & 1) != 0) bits |= 1L << (23 - i);
        long all = (long)value << 24 | bits;
        var s = new char[8];
        for (int i = 0; i < 8; i++) s[i] = SnesGenieDigits[(int)(all >> (28 - i * 4)) & 15];
        return new string(s, 0, 4) + "-" + new string(s, 4, 4);
    }

    static void SuperNesCodes()
    {
        var s = ConsoleSystem.SuperNes;
        // Pro Action Replay AAAAAADD
        Expect(s, "7E0DBF09", CheatKind.Ram, 0x7E0DBF, 0x09);
        Expect(s, "7FFFFF63", CheatKind.Ram, 0x7FFFFF, 0x63);
        Expect(s, "00100005", CheatKind.Ram, 0x7E1000, 0x05); // the work RAM mirror of the system banks
        Expect(s, "C0FFEE12", CheatKind.Rom, 0xC0FFEE, 0x12);
        Expect(s, "0089AB12", CheatKind.Rom, 0x0089AB, 0x12);
        var empty = P(s, "7E000000");
        Check(empty != null && empty.Size == 0, "PAR 7E000000 is the device's empty code: accepted, nothing to apply");
        Refused(s, "00210005"); // a register
        Refused(s, "FE123456"); // a pre-boot set-up code
        Refused(s, "DEADC0DE");
        // Game Genie: the digit table and the address order from fullsnes, single bits and random codes
        Check(SnesGenie(0, 0) == "DDDD-DDDD", "SNES Game Genie: the zero code is DDDD-DDDD");
        Expect(s, "DDDD-DDDD", CheatKind.Rom, 0, 0);
        Expect(s, "DDDD-4DDD", CheatKind.Rom, 0x800000, 0); // code bit 13 is the address's bit 23 (a)
        Expect(s, "DDDD-DD0D", CheatKind.Rom, 0x000001, 0); // code bit 6 is the address's bit 0 (x)
        Expect(s, "6DDD-DDDD", CheatKind.Rom, 0, 0x80);
        var rng = new Random(5);
        int n = 0, ok = 0;
        for (int i = 0; i < 3000; i++)
        {
            int address = rng.Next(0x1000000), value = rng.Next(256);
            if ((address >> 16) is 0x7E or 0x7F) continue;
            n++;
            var c = P(s, SnesGenie(value, address));
            if (c != null && c.Kind == CheatKind.Rom && c.Address == address && c.Value == value) ok++;
        }
        Check(ok == n, $"SNES Game Genie: {ok} of {n} random patches decode from the code fullsnes's bit order gives");
        Refused(s, SnesGenie(0x12, 0x7E1234)); // the device never patches work RAM
        Refused(s, "DDDG-DDDD"); // G is not one of its digits
    }

    // ---------------------------------------------------------------- Mega Drive

    static void MegaDriveCodes()
    {
        var md = ConsoleSystem.MegaDrive;
        // Action Replay AAAAAA:VVVV: work RAM rewritten each frame, else a cartridge ROM patch (raw codes); 16-bit, big-endian
        Expect(md, "FFFE10:0063", CheatKind.Ram, 0xFFFE10, 0x0063, 2);
        Expect(md, "012345:4E71", CheatKind.Rom, 0x012345, 0x4E71, 2);
        Expect(md, "FF0010:05", CheatKind.Ram, 0xFF0010, 0x05);
        Check(P(md, "FFFE10:0063")!.BigEndian, "Mega Drive codes put the high byte first");
        // Game Genie ABCD-EFGH: 5-bit symbols; the layout of docs/cleanroom/CHEATS.md (one bit at a time)
        Expect(md, "AAAA-AAAA", CheatKind.Rom, 0, 0, 2);
        Expect(md, "AAAC-AAAA", CheatKind.Rom, 0x200000, 0, 2); // code bit 21 is the address's bit 21 (C)
        Expect(md, "AAAA-ABAA", CheatKind.Rom, 0, 0x8000, 2);  // code bit 10 is the data's bit 15 (a)
        Expect(md, "BAAA-AAAA", CheatKind.Rom, 0, 0x0008, 2);  // code bit 35 is the data's bit 3 (m)
        Expect(md, "AAAA-AAAB", CheatKind.Rom, 0x000001, 0, 2); // code bit 0 is the address's bit 0 (X)
        // every code bit on its own lands where the layout of docs/cleanroom/CHEATS.md puts it
        const string layout = "ijklmnopIJKLMNOPABCDEFGHdefghabcQRSTUVWX", word = "ABCDEFGHIJKLMNOPQRSTUVWXabcdefghijklmnop";
        const string symbols = "ABCDEFGHJKLMNPRSTVWXYZ0123456789";
        int sweepOk = 0;
        for (int bit = 0; bit < 40; bit++)
        {
            int sym = bit / 5, val = 1 << (4 - bit % 5);
            var text = new char[8];
            for (int i = 0; i < 8; i++) text[i] = symbols[i == sym ? val : 0];
            int target = word.IndexOf(layout[bit], StringComparison.Ordinal); // 0 = the address's top bit
            long want = 1L << (39 - target);
            long wantAddr = want >> 16, wantData = want & 0xFFFF;
            var c = P(md, new string(text));
            if (wantAddr >= 0x400000 ? c == null : c != null && c.Address == wantAddr && c.Value == wantData) sweepOk++;
            else Console.WriteLine($"  MD bit {bit} ({layout[bit]}): want {wantAddr:X6}:{wantData:X4}, got " + (c == null ? "none" : $"{c.Address:X6}:{c.Value:X4}"));
        }
        Check(sweepOk == 40, $"Mega Drive Game Genie: {sweepOk} of 40 code bits land on the layout's address or data bit");
        Refused(md, "AAAJ-AAAA"); // address 800000h: not the cartridge
        Refused(md, "AAAA-AAAI"); // I is not a symbol
        Refused(ConsoleSystem.SegaCd, "AAAC-AAAA"); // the Sega CD has no cartridge to patch
        Check(P(ConsoleSystem.Sega32X, "AAAC-AAAA") is { Kind: CheatKind.Rom }, "32X: Game Genie codes patch the cartridge");
    }

    // ---------------------------------------------------------------- Master System, Game Gear, SG-1000

    static void SegaCodes()
    {
        foreach (var sys in new[] { ConsoleSystem.MasterSystem, ConsoleSystem.GameGear, ConsoleSystem.Sg1000 })
        {
            // Pro Action Replay 00AA-AADD (SMS Power: the first two digits have no effect)
            Expect(sys, "00C0-1A09", CheatKind.Ram, 0xC01A, 0x09);
            Expect(sys, "FFDF-FE63", CheatKind.Ram, 0xDFFE, 0x63);
            Refused(sys, "0012-3405");
            // Game Genie DDA-AAA-RRR: the SMS Power page's own expressions
            var rng = new Random((int)sys);
            int n = 0, ok = 0;
            for (int i = 0; i < 2000; i++)
            {
                long code = ((long)rng.Next() << 4 ^ rng.Next()) & 0xFFFFFFFFFL;
                long address = ((code >> 16) & 0xfff) | ((code & 0xf000) ^ 0xf000);
                if (address >= 0xC000) continue;
                long reference = (((code >> 2) & 0x03) | ((code >> 6) & 0x3c) | ((code << 6) & 0xc0)) ^ 0xba;
                string t = code.ToString("X9");
                var c = P(sys, t[..3] + "-" + t[3..6] + "-" + t[6..]);
                n++;
                if (c != null && c.Kind == CheatKind.Rom && c.Address == address && c.Value == code >> 28 && c.Compare == reference) ok++;
            }
            Check(n > 1000 && ok == n, $"{sys} Game Genie: {ok} of {n} codes decode as SMS Power's expressions say");
            Refused(sys, "3A6-4A3"); // C64Ah: RAM, not ROM
        }
    }

    // ---------------------------------------------------------------- Game Boy Advance

    static readonly uint[] GsSeeds = [0x09F4FBBD, 0x9681884A, 0x352027E9, 0xF3DEE5A7];
    static readonly uint[] ParSeeds = [0x7AA9648F, 0x7FAE6994, 0xC0EFAAD5, 0x42712C57];

    /// <summary>GBATEK "Gameshark Encryption", as written: raw to encrypted.</summary>
    static (uint, uint) Encrypt(uint a, uint v, uint[] s)
    {
        unchecked
        {
            for (uint i = 1; i <= 32; i++)
            {
                a += ((v * 16) + s[0]) ^ (v + i * 0x9E3779B9) ^ ((v / 32) + s[1]);
                v += ((a * 16) + s[2]) ^ (a + i * 0x9E3779B9) ^ ((a / 32) + s[3]);
            }
        }
        return (a, v);
    }

    static string Words(uint a, uint v) => $"{a:X8} {v:X8}";

    static void GbaCodes()
    {
        var g = ConsoleSystem.GameBoyAdvance;
        // CodeBreaker (GBATEK "Codebreaker Codes")
        Expect(g, "32000010 0063", CheatKind.Ram, 0x02000010, 0x63);
        Expect(g, "83000C10 BEEF", CheatKind.Ram, 0x03000C10, 0xBEEF, 2);
        var enable = P(g, "0000ABCD 0001");
        Check(enable != null && enable.Size == 0, "CodeBreaker 0 (game ID) is accepted with nothing to apply");
        Refused(g, "9ABCDEF0 1234"); // encryption key
        Refused(g, "D0000020 0001"); // a condition
        // GameShark / Action Replay v1-v2, raw (GBATEK "Gameshark RAW Codes")
        Expect(g, "02000010 00000063", CheatKind.Ram, 0x02000010, 0x63);
        Expect(g, "13000C10 0000BEEF", CheatKind.Ram, 0x03000C10, 0xBEEF, 2);
        Expect(g, "23000C10 DEADBEEF", CheatKind.Ram, 0x03000C10, 0xDEADBEEF, 4);
        Expect(g, "60001234 00004E71", CheatKind.Rom, 0x08000000 + 0x1234 * 2, 0x4E71, 2);
        // the same, encrypted with GBATEK's loop: the decoder finds them
        foreach (var (x, y, kind, addr, val, size) in new (uint, uint, CheatKind, long, long, int)[]
        {
            (0x02000010, 0x63, CheatKind.Ram, 0x02000010, 0x63, 1),
            (0x13000C10, 0xBEEF, CheatKind.Ram, 0x03000C10, 0xBEEF, 2),
            (0x23000C10, 0xDEADBEEF, CheatKind.Ram, 0x03000C10, 0xDEADBEEF, 4),
            (0x60001234, 0x4E71, CheatKind.Rom, 0x08002468, 0x4E71, 2),
        })
        {
            var (ea, ev) = Encrypt(x, y, GsSeeds);
            Expect(g, Words(ea, ev), kind, addr, val, size);
            Expect(g, $"{ea:X8}+{ev:X8}", kind, addr, val, size); // RetroArch's spelling
        }
        // Pro Action Replay v3 raw and encrypted (GBATEK: the same loop, other seeds; address a0aaaaa)
        Expect(g, "04200010 DEADBEEF", CheatKind.Ram, 0x02000010, 0xDEADBEEF, 4);
        var (pa, pv) = Encrypt(0x04300C10, 0x12345678, ParSeeds);
        Expect(g, Words(pa, pv), CheatKind.Ram, 0x03000C10, 0x12345678, 4);
        var (fa, fv) = Encrypt(0x00300C10, 0x00000263, ParSeeds); // fill 3 bytes with 63h
        var fill = P(g, Words(fa, fv));
        Check(fill?.Parts is { Length: 3 } p && p.All(c => c.Value == 0x63) && p[2].Address == 0x03000C12, "PAR v3 00 fills xxxxxx + 1 bytes");
        Refused(g, "DEADFACE 00001234"); // seeds from the device's undocumented tables
        var hook = P(g, "C4000110 00000000");
        Check(hook != null && hook.Size == 0, "PAR v3 hook code accepted, nothing to apply");
        // round trip of the inverse over random words
        var rng = new Random(9);
        bool round = true;
        for (int i = 0; i < 500; i++)
        {
            uint x = (uint)rng.Next() ^ (uint)rng.Next() << 16, y = (uint)rng.Next() ^ (uint)rng.Next() << 16;
            var (ex, ey) = Encrypt(x, y, GsSeeds);
            var (dx, dy) = CheatCodes.Decrypt(ex, ey, GsSeeds);
            round &= dx == x && dy == y;
        }
        Check(round, "GBA: the decryption is the inverse of GBATEK's encryption loop");
    }

    // ---------------------------------------------------------------- raw codes

    static void RawCodes()
    {
        Expect(ConsoleSystem.GameBoy, "2000:5A", CheatKind.Rom, 0x2000, 0x5A);
        Expect(ConsoleSystem.GameBoy, "2000?11:5A", CheatKind.Rom, 0x2000, 0x5A, compare: 0x11);
        Expect(ConsoleSystem.GameBoy, "C010:77", CheatKind.Ram, 0xC010, 0x77);
        Expect(ConsoleSystem.GameBoy, "$C010=77", CheatKind.Ram, 0xC010, 0x77);
        Refused(ConsoleSystem.GameBoy, "C010?11:77"); // a compare needs ROM
        Refused(ConsoleSystem.GameBoy, "10000=77");   // past 16 bits
        Expect(ConsoleSystem.GameBoyAdvance, "0A000200:1234", CheatKind.Rom, 0x08000200, 0x1234, 2); // a mirror kept at 08000000h
        Expect(ConsoleSystem.PcEngine, "1F0010:05", CheatKind.Ram, 0x1F0010, 0x05);
        Expect(ConsoleSystem.PcEngine, "000100:05", CheatKind.Rom, 0x000100, 0x05);
        Expect(ConsoleSystem.PcEngine, "000100?AA:05", CheatKind.Rom, 0x000100, 0x05, compare: 0xAA);
        Expect(ConsoleSystem.VirtualBoy, "05009B62:03", CheatKind.Ram, 0x05009B62, 0x03);
        Expect(ConsoleSystem.Msx, "C000=09", CheatKind.Ram, 0xC000, 0x09);
        Expect(ConsoleSystem.Msx, "C000:09", CheatKind.Ram, 0xC000, 0x09); // no ROM codes: ':' is a RAM code there
        Refused(ConsoleSystem.Msx, "4000?11:09");
        Refused(ConsoleSystem.Msx, "SXIOPO"); // no devices
        var multi = P(ConsoleSystem.GameBoy, "01FF23C0+3E5-C0F");
        Check(multi?.Parts is { Length: 2 } && multi.Code == "01FF23C0+3E5-C0F", "Game Boy: '+' joins codes into one cheat");
        Check(P(ConsoleSystem.Nes, "SXIOPO") is { Address: 0x91D9, Value: 0xAD }, "the NES's decoder is the NES's own");
        Check(!CheatCodes.Supported(ConsoleSystem.Music) && CheatCodes.Supported(ConsoleSystem.Msx), "the music player takes no codes");
    }

    // ---------------------------------------------------------------- Nintendo 64 (GameShark)

    static void N64Codes()
    {
        var n = ConsoleSystem.Nintendo64;
        Expect(n, "8033B21E 0008", CheatKind.Ram, 0x33B21E, 0x08);
        Expect(n, "A033B21E 0008", CheatKind.Ram, 0x33B21E, 0x08); // the uncached segment: the same memory
        Expect(n, "8133B21E 1234", CheatKind.Ram, 0x33B21E, 0x1234, 2);
        Expect(n, "A133B21E 1234", CheatKind.Ram, 0x33B21E, 0x1234, 2);
        Check(P(n, "DE000400 0000") is { Size: 0 } && P(n, "EE000000 0000") is { Size: 0 }, "Nintendo 64: the enable codes are accepted and do nothing");
        Refused(n, "8033B21E 0108"); // a byte code with a halfword value
        Refused(n, "8133B21F 1234"); // a halfword at an odd address
        Refused(n, "D033B21E 0001"); // conditional
        Refused(n, "8833B21E 0001"); // button
        Refused(n, "F0000318 0040"); // boot-time
        Refused(n, "1233B21E 0008"); // not a code type
        Refused(n, "8033B21E 08");   // too short
        Check(CheatCodes.LooksLikeCode(n, "8033B21E+0008", false) && !CheatCodes.LooksLikeCode(n, "STRENGTH", true), "Nintendo 64: the list importer's shape check");
        // on the core: a halfword code lands big-endian in RDRAM before the frame, the program's own counter runs on
        var core = new N64Core.Nintendo64 { SampleRate = 48000 };
        core.LoadRom(N64Test.TestRom());
        var set = new CheatSet { System = n };
        set.Add("81001234 ABCD", "a halfword");
        set.Add("80001240 0077", "a byte");
        Frames(core, set, 3);
        var ram = core.Machine.Rdram;
        Check(ram[0x1234] == 0xAB && ram[0x1235] == 0xCD && ram[0x1240] == 0x77, $"Nintendo 64: GameShark codes write RDRAM (1234h: {ram[0x1234]:X2}{ram[0x1235]:X2}, 1240h: {ram[0x1240]:X2})");
        core.Dispose();
    }

    static void Hints()
    {
        foreach (var sys in Enum.GetValues<ConsoleSystem>().Where(CheatCodes.Supported))
        {
            var examples = CheatCodes.Hint(sys).Split(" / ");
            foreach (var ex in examples)
            {
                string code = ex;
                Check(CheatCodes.TryParse(sys, code, out _, out var err), $"{sys}: the hint's example '{code}' is a code ({err})");
            }
            Check(CheatCodes.Tip(sys).Length > 0 && CheatCodes.Formats(sys).Length > 0, $"{sys}: tip and formats");
        }
    }

    static void Files()
    {
        var set = new CheatSet { System = ConsoleSystem.GameBoy };
        set.Add("01FF23C0", "lives");
        set.Add("3E5-C0F-4C1", "jump", enabled: false);
        set.Add("C010=77", "raw");
        set.Add("01FF23C0+3E5-C0F", "both");
        string text = set.ToText();
        var back = new CheatSet { System = ConsoleSystem.GameBoy };
        back.LoadText(text);
        Check(back.Items.Count == 4 && back.ToText() == text && !back.Items[1].Enabled, "Game Boy cheat file round trip:\n" + text + "->\n" + back.ToText());
        var gbaSet = new CheatSet { System = ConsoleSystem.GameBoyAdvance };
        gbaSet.Add("32000010 0063", "cb");
        var gbaBack = new CheatSet { System = ConsoleSystem.GameBoyAdvance };
        gbaBack.LoadText(gbaSet.ToText());
        Check(gbaBack.Items.Count == 1 && gbaBack.Items[0].Address == 0x02000010, "GBA cheat file round trip (codes with a space are stored with '+')");
        // a NES file still reads as before
        var nes = new CheatSet();
        nes.LoadText("+ SXIOPO infinite lives\n- 0075=09 x\n");
        Check(nes.Items.Count == 2 && nes.Items[0].Address == 0x91D9 && nes.ToText() == "+ SXIOPO infinite lives\n- 0075=09 x\n", "an NES cheat file reads as before");
        // RetroArch .cht and pasted lists with the system's codes
        string cht = "cheats = 2\n\ncheat0_desc = \"Lives\"\ncheat0_code = \"01FF23C0\"\ncheat0_enable = false\n\ncheat1_desc = \"Two\"\ncheat1_code = \"01FF23C0+010524C0\"\ncheat1_enable = false\n";
        var r = CheatImport.Parse(cht, ConsoleSystem.GameBoy);
        Check(r.Cheats.Count == 2 && r.Cheats[1].Parts?.Length == 2, $"Game Boy RetroArch .cht import ({r.Cheats.Count} cheats, {r.Skipped} skipped)");
        string gbaCht = "cheats = 1\n\ncheat0_desc = \"CB\"\ncheat0_code = \"32000010+0063\"\ncheat0_enable = false\n";
        var rg = CheatImport.Parse(gbaCht, ConsoleSystem.GameBoyAdvance);
        Check(rg.Cheats.Count == 1 && rg.Cheats[0].Address == 0x02000010 && rg.Cheats[0].Parts == null, "GBA RetroArch .cht: the '+' joins the two halves of one code");
        var paste = CheatImport.Parse("Infinite lives 00C0-1A09\nInvincible\n3A6-4AB-2A2\n", ConsoleSystem.MasterSystem);
        Check(paste.Cheats.Count == 2 && paste.Cheats[0].Description.Contains("lives", StringComparison.Ordinal), $"Master System pasted list ({paste.Cheats.Count})");
        var mdPaste = CheatImport.Parse("RFAA-A6VR Start on level 5\nFFFE10:0063 99 lives\n", ConsoleSystem.MegaDrive);
        Check(mdPaste.Cheats.Count == 2, $"Mega Drive pasted list ({mdPaste.Cheats.Count})");
    }

    // ---------------------------------------------------------------- the codes on the cores

    /// <summary>Runs <paramref name="frames"/> frames with the cheat list applied before each, as the hosts do.</summary>
    static void Frames(IConsoleCore core, CheatSet set, int frames, bool suspended = false)
    {
        var drain = new float[65536];
        for (int i = 0; i < frames; i++)
        {
            set.ApplyTo(core, suspended);
            core.ApplyInput(default);
            core.RunFrame();
            while (core.ReadSamples(drain) > 0) { }
        }
    }

    static byte Bus(IConsoleCore core, long a) => core.FindMemory(MemoryKind.Bus)!.Peek((int)a);

    /// <summary>One core: its program copies the ROM byte at <paramref name="romAddr"/> (holding <paramref name="romValue"/>) to
    /// <paramref name="ramAddr"/>. A ROM code changes what lands in RAM; one with the wrong compare does not; a RAM code writes
    /// <paramref name="ramCodeAddr"/>; netplay suspends them all.</summary>
    static void OnCore(string name, Func<IConsoleCore> make, long romAddr, byte romValue, long ramAddr, long ramCodeAddr, string romCode, string romCmpOk, string romCmpBad, string ramCode)
    {
        IConsoleCore Fresh(params string[] codes)
        {
            var core = make();
            var set = new CheatSet { System = core.System };
            foreach (var c in codes) set.Add(c, "test");
            Frames(core, set, 3);
            return core;
        }
        var plain = Fresh();
        Check(Bus(plain, ramAddr) == romValue, $"{name}: without codes the program copies the ROM byte ({Bus(plain, ramAddr):X2}, want {romValue:X2})");
        var patched = Fresh(romCode);
        Check(Bus(patched, ramAddr) == 0x5A, $"{name}: ROM code {romCode} reaches the CPU ({Bus(patched, ramAddr):X2}, want 5A)");
        var cmpOk = Fresh(romCmpOk);
        Check(Bus(cmpOk, ramAddr) == 0x5A, $"{name}: ROM code with the right compare ({romCmpOk}) applies");
        var cmpBad = Fresh(romCmpBad);
        Check(Bus(cmpBad, ramAddr) == romValue, $"{name}: ROM code with the wrong compare ({romCmpBad}) does not");
        var ram = Fresh(ramCode);
        Check(Bus(ram, ramCodeAddr) == 0x77, $"{name}: RAM code {ramCode} writes RAM before the frame ({Bus(ram, ramCodeAddr):X2})");
        // suspended (netplay, hardcore): nothing applies, and a patch already in the core is removed
        var core = make();
        var set = new CheatSet { System = core.System };
        set.Add(romCode, "t");
        set.Add(ramCode, "t");
        Frames(core, set, 2);
        Frames(core, set, 3, suspended: true);
        Check(Bus(core, ramAddr) == romValue && ((ICheatCore)core).CheatPatches == null, $"{name}: suspended codes are taken out of the core");
        core = make();
        set = new CheatSet { System = core.System, Blocked = true };
        set.Add(ramCode, "t");
        Frames(core, set, 2);
        Check(Bus(core, ramCodeAddr) != 0x77, $"{name}: hardcore's block stops RAM codes");
        // a list for another system does nothing
        core = make();
        set = new CheatSet { System = core.System == ConsoleSystem.Msx ? ConsoleSystem.Atari8Bit : ConsoleSystem.Msx };
        set.Items.Add(P(core.System, ramCode)!);
        set.Changed();
        Frames(core, set, 2);
        Check(Bus(core, ramCodeAddr) != 0x77, $"{name}: a cheat list of another system is not applied");
    }

    static void Apply()
    {
        // Game Boy: JP 0150h; 0150h: LD A,(2000h); LD (C000h),A; JR -8
        OnCore("Game Boy", () =>
        {
            var rom = new byte[0x8000];
            rom[0x100] = 0xC3; rom[0x101] = 0x50; rom[0x102] = 0x01;
            byte[] p = [0xFA, 0x00, 0x20, 0xEA, 0x00, 0xC0, 0x18, 0xF8];
            p.CopyTo(rom, 0x150);
            rom[0x2000] = 0x11;
            var gb = new GameBoy();
            gb.Load(rom, null);
            return gb;
        }, 0x2000, 0x11, 0xC000, 0xC010, "2000:5A", "2000?11:5A", "2000?12:5A", "017710C0");
        // Master System: DI; LD A,(2000h); LD (C000h),A; JR -8
        OnCore("Master System", () =>
        {
            var rom = new byte[0x8000];
            byte[] p = [0xF3, 0x3A, 0x00, 0x20, 0x32, 0x00, 0xC0, 0x18, 0xF8];
            p.CopyTo(rom, 0);
            rom[0x2000] = 0x11;
            var sms = new Sms { DiscardOutput = true };
            sms.Load(rom, SmsModel.MasterSystem, "cheat.sms");
            return sms;
        }, 0x2000, 0x11, 0xC000, 0xC010, "2000:5A", "2000?11:5A", "2000?12:5A", "00C0-1077");
        // Super NES (LoROM, emulation mode): LDA $9000; STA $0010; BRA -8
        OnCore("Super NES", () =>
        {
            var rom = SnesMsuTest.MakeRom([0xAD, 0x00, 0x90, 0x8D, 0x10, 0x00, 0x80, 0xF8]);
            rom[0x1000] = 0x11;
            var snes = new Snes();
            snes.Load(rom);
            return snes;
        }, 0x009000, 0x11, 0x7E0010, 0x7E0020, "009000:5A", "009000?11:5A", "009000?12:5A", "7E002077");
        // Mega Drive: move.w $1000,$FF0000; move.b $1003,$FF0003 (the byte lands in RAM's low byte of the second word)
        Func<Md> md = () =>
        {
            var rom = MdTest.TinyRom();
            rom[4] = 0; rom[5] = 0; rom[6] = 0x02; rom[7] = 0x20;
            byte[] p = [0x46, 0xFC, 0x27, 0x00,
                0x33, 0xF9, 0x00, 0x00, 0x10, 0x00, 0x00, 0xFF, 0x00, 0x00,
                0x13, 0xF9, 0x00, 0x00, 0x10, 0x03, 0x00, 0xFF, 0x00, 0x03,
                0x60, 0xEA];
            p.CopyTo(rom, 0x220);
            rom[0x1000] = 0x11; rom[0x1001] = 0x22; rom[0x1002] = 0x33; rom[0x1003] = 0x44;
            var m = new Md { DiscardOutput = true };
            m.Load(rom, "cheat.md");
            return m;
        };
        OnCore("Mega Drive (byte)", md, 0x1003, 0x44, 0xFF0003, 0xFF0011, "1003:5A", "1003?44:5A", "1003?45:5A", "FF0011=77");
        OnCore("Mega Drive (word)", md, 0x1000, 0x11, 0xFF0000, 0xFF0011, "1000:5A22", "1000?1122:5A22", "1000?1123:5A22", "FF0010:0077");
        {
            var m = md();
            var set = new CheatSet { System = ((IConsoleCore)m).System };
            set.Add("1000:5AA5", "w");
            Frames(m, set, 3);
            Check(Bus(m, 0xFF0000) == 0x5A && Bus(m, 0xFF0001) == 0xA5, "Mega Drive: a 16-bit code patches both bytes, high byte first");
        }
        // Game Boy Advance (ARM): ldr r0,=08000200h; ldrh r1,[r0]; ldr r2,=03000000h; strh r1,[r2]; b loop
        OnCore("Game Boy Advance", () =>
        {
            var rom = GbaTest.SyntheticRom();
            void W(int at, uint v) => BitConverter.GetBytes(v).CopyTo(rom, at);
            W(0xC0, 0xE59F0018); W(0xC4, 0xE1D010B0); W(0xC8, 0xE59F2014); W(0xCC, 0xE1C210B0); W(0xD0, 0xEAFFFFFA);
            W(0xE0, 0x08000200); W(0xE4, 0x03000000);
            rom[0x200] = 0x11; rom[0x201] = 0x22;
            var g = new Gba();
            g.Load(rom, null);
            return g;
        }, 0x08000200, 0x11, 0x03000000, 0x03000010, "08000200:5A", "08000200?11:5A", "08000200?12:5A", "33000010 0077");
        // PC Engine: loop: LDA $E100; STA $2010 (RAM page F8h); JMP loop (TinyCard's program starts at E00Dh)
        OnCore("PC Engine", () =>
        {
            var card = PceTest.TinyCard(0xAD, 0x00, 0xE1, 0x8D, 0x10, 0x20, 0x4C, 0x0D, 0xE0);
            card[0x100] = 0x11;
            var pce = new Pce { DiscardOutput = true };
            pce.Load(card, false, "cheat.pce");
            return pce;
        }, 0x000100, 0x11, 0x1F0010, 0x1F0020, "000100:5A", "000100?11:5A", "000100?12:5A", "1F0020:77");
    }

    // ---------------------------------------------------------------- Lua and RAM search

    static void LuaAndRamSearch()
    {
        var rom = new byte[0x8000];
        rom[0x100] = 0xC3; rom[0x101] = 0x50; rom[0x102] = 0x01;
        rom[0x150] = 0x18; rom[0x151] = 0xFE;
        var gb = new GameBoy();
        gb.Load(rom, null);
        var nes = new Nes();
        nes.Cheats.System = ((IConsoleCore)gb).System;
        var lua = new LuaHost(nes, new LuaTest.Env { CoreValue = gb });
        lua.Start(@"
            emu.addCheat(emu.cheatType.gbGameShark, '017710C0')
            emu.addCheat('3E5-C0F-4C1')
            emu.addCheat(emu.cheatType.custom, 'C020=05')
            local ok, err = pcall(emu.addCheat, emu.cheatType.snesGameGenie, 'DDDD-DDDD'); assert(not ok and tostring(err):find('not for'), tostring(err))
            local ok2 = pcall(emu.addCheat, emu.cheatType.gbGameShark, 'ZZZZ'); assert(not ok2, 'bad code refused')
            print('lua cheats')", "cheats.lua");
        Check(lua.LastError == null && nes.Cheats.Items.Count == 3 && nes.Cheats.Items.All(c => c.Transient), "Lua emu.addCheat on the Game Boy: " + (lua.LastError ?? string.Join(", ", nes.Cheats.Items.Select(c => c.Code))));
        Frames(gb, nes.Cheats, 2);
        Check(Bus(gb, 0xC010) == 0x77 && Bus(gb, 0xC020) == 0x05, "Lua's Game Boy codes apply");
        lua.Stop();
        Check(nes.Cheats.Items.Count == 0, "Lua's codes go when the script stops");

        // RAM search's Add to cheat list on the Game Boy: one RAM code per byte
        var watch = new WatchList();
        var e = watch.Add(0xC030, new RamFormat(2), "score");
        gb.FindMemory(MemoryKind.Bus)!.Poke(0xC030, 0x34);
        gb.FindMemory(MemoryKind.Bus)!.Poke(0xC031, 0x12);
        var set = new CheatSet { System = ((IConsoleCore)gb).System };
        int n = watch.ExportCheats(gb, set, e);
        Check(n == 2 && set.Items.Count == 2 && set.Items.All(c => c.Kind == CheatKind.Ram) && set.Items[0].Code == "C030=34", "RAM search exports a Game Boy word as two RAM codes: " + string.Join(", ", set.Items.Select(c => c.Code)));
        Check(watch.ExportCheats(gb, set, e) == 2 && set.Items.Count == 2, "exporting again replaces the same addresses");
        Frames(gb, set, 1);
        gb.FindMemory(MemoryKind.Bus)!.Poke(0xC030, 0);
        Frames(gb, set, 1);
        Check(Bus(gb, 0xC030) == 0x34, "the exported codes hold the value");

        // and on the Super NES, whose RAM search rows have 24-bit addresses
        var snes = new Snes();
        snes.Load(SnesMsuTest.MakeRom());
        var sw = new WatchList();
        var se = sw.Add(0x7E0040, RamFormat.U8, "lives");
        snes.FindMemory(MemoryKind.Bus)!.Poke(0x7E0040, 0x09);
        var sset = new CheatSet { System = ((IConsoleCore)snes).System };
        Check(sw.ExportCheats(snes, sset, se) == 1 && sset.Items[0].Code == "7E0040=09", "RAM search exports a Super NES row as 7E0040=09: " + string.Join(", ", sset.Items.Select(c => c.Code)));
        snes.FindMemory(MemoryKind.Bus)!.Poke(0x7E0040, 0);
        Frames(snes, sset, 1);
        Check(Bus(snes, 0x7E0040) == 0x09, "the Super NES code holds the value");
    }
}
