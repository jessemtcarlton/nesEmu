using System.Text.Json;
using NesCore;
using NesCore.Library;
using NesEmu;

/// <summary>
/// Part of "patchtest": remembered ROM + patch combinations (NesCore.Library.PatchedGame + the desktop Settings): settings.json round
/// trip, old settings files (plain-string RecentFiles, no PatchedGames) still load, the patched identity's distinct save name, the
/// library listing (entry next to the base ROM, search, favourites / recent through LibraryState) and a synthetic IPS applied by
/// Cartridge.Load. Synthetic files in a temp folder only.
/// </summary>
static class PatchedGameTest
{
    static int _fail;
    static void Check(bool ok, string what)
    {
        if (!ok) { _fail++; Console.WriteLine("FAIL: " + what); }
    }

    public static int Run()
    {
        _fail = 0;
        string dir = Path.Combine(Path.GetTempPath(), "nespatchedgame_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string? oldTestDir = Settings.TestDir;
        try
        {
            Settings.TestDir = dir;
            Names();
            OldSettingsLoad(dir);
            RoundTrip(dir);
            Library(dir);
            IpsLoad(dir);
        }
        finally
        {
            Settings.TestDir = oldTestDir;
            try { Directory.Delete(dir, true); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "patchtest: patched games ok" : $"patchtest: patched games: {_fail} failures");
        return _fail;
    }

    static void Names()
    {
        string rom = @"C:\Roms\Legend of Zelda, The (U) (PRG1).nes", patch = @"D:\Patches\Zelda Redux 1.3.ips";
        Check(PatchedGame.DefaultName(rom, patch) == "Legend of Zelda, The [Zelda Redux 1.3]", "default name: " + PatchedGame.DefaultName(rom, patch));
        string save = PatchedGame.SaveName(rom, patch);
        Check(save == "Legend of Zelda, The (U) (PRG1) + Zelda Redux 1.3", "save name: " + save);
        Check(save != Path.GetFileNameWithoutExtension(rom), "patched save name differs from the ROM's");
        Check(PatchedGame.SaveName(rom, @"D:\Patches\Other.ips") != save, "two patches of one ROM have different save names");
        Check(save.IndexOfAny(Path.GetInvalidFileNameChars()) < 0, "save name is a valid file name");
        Check(PatchedGame.EncodeRecent(rom, null) == rom, "recent: plain ROM stays a plain path");
        Check(PatchedGame.DecodeRecent(PatchedGame.EncodeRecent(rom, patch)) == (rom, patch), "recent: rom|patch round trip");
        Check(PatchedGame.DecodeRecent(rom) == (rom, null), "recent: plain path decodes without patch");
        Check(PatchedGame.KeyFor(rom, patch) == PatchedGame.KeyFor(rom.ToUpperInvariant().Replace('\\', '/'), patch.ToLowerInvariant()), "key ignores case and slashes");
    }

    static void OldSettingsLoad(string dir)
    {
        // a settings.json written before patched games existed: plain strings in RecentFiles, no PatchedGames
        File.WriteAllText(Path.Combine(dir, "settings.json"), """
            {
              "RecentFiles": [ "C:\\Roms\\a.nes", "C:\\Roms\\b.nes" ],
              "Scale": 4,
              "Library": { "Folder": "C:\\Roms", "Favourites": [ "crc:12345678" ], "Played": { "crc:12345678": 1700000000000 } }
            }
            """);
        var s = Settings.Load();
        Check(s.Scale == 4, "old settings: loaded (scale " + s.Scale + ")");
        Check(s.RecentFiles.Count == 2 && s.RecentFiles[0] == @"C:\Roms\a.nes", "old settings: recent files");
        Check(s.PatchedGames != null && s.PatchedGames.Count == 0, "old settings: no patched games");
        Check(s.Library.State.Favourites.Contains("crc:12345678") && s.Library.State.Played.Count == 1, "old settings: library state");
        // explicit null in the file
        File.WriteAllText(Path.Combine(dir, "settings.json"), """{ "RecentFiles": null, "PatchedGames": null, "Scale": 2 }""");
        s = Settings.Load();
        Check(s.Scale == 2 && s.RecentFiles != null && s.PatchedGames != null, "null lists load as empty");
    }

    static void RoundTrip(string dir)
    {
        string rom = Path.Combine(dir, "Game (U).nes"), patch = Path.Combine(dir, "Hack.ips");
        var s = new Settings();
        s.AddRecent(rom);
        var g = s.RememberPatched(rom, patch, 1_700_000_000_123);
        s.AddRecent(rom, patch);
        g.Favourite = true;
        Check(s.RememberPatched(rom.ToUpperInvariant(), patch, 1_700_000_000_456) == g && s.PatchedGames.Count == 1, "remember twice = one entry");
        Check(s.RecentFiles.Count == 2 && s.RecentFiles[0] == rom + "|" + patch && s.RecentFiles[1] == rom, "recent holds the patched and the plain entry");
        g.Name = "My Hack";
        s.Save();
        var json = File.ReadAllText(Path.Combine(dir, "settings.json"));
        Check(json.Contains("\"PatchedGames\"") && json.Contains("My Hack"), "settings.json has PatchedGames");
        // the recent list stays a list of strings (older versions read it; they just see a missing file)
        using (var doc = JsonDocument.Parse(json))
            Check(doc.RootElement.GetProperty("RecentFiles").EnumerateArray().All(e => e.ValueKind == JsonValueKind.String), "RecentFiles stays a string list");
        var t = Settings.Load();
        var tg = t.FindPatched(rom, patch);
        Check(tg != null && tg.Name == "My Hack" && tg.Favourite && tg.LastPlayed == 1_700_000_000_456 && tg.Rom == rom && tg.Patch == patch, "patched entry round trip");
        Check(t.DisplayName(rom, patch) == "My Hack" && t.DisplayName(rom, null) == "Game (U)", "display names");
        Check(t.PatchesOf(rom).Count == 1 && t.PatchesOf(Path.Combine(dir, "other.nes")).Count == 0, "patches of a ROM");
        t.ForgetPatched(tg!);
        Check(t.PatchedGames.Count == 0 && t.RecentFiles.SequenceEqual(new[] { rom }), "forget removes the entry and its recent item, keeps the plain ROM");
    }

    static void Library(string dir)
    {
        string lib = Path.Combine(dir, "lib");
        Directory.CreateDirectory(lib);
        string rom = Path.Combine(lib, "Legend of Zelda, The (U).nes"), other = Path.Combine(lib, "Metroid (U).nes");
        File.WriteAllBytes(rom, MakeRom(1, 0x11));
        File.WriteAllBytes(other, MakeRom(0, 0x22));
        string patch = Path.Combine(dir, "Zelda Redux.ips"), outside = Path.Combine(dir, "Elsewhere (J).nes");
        File.WriteAllBytes(outside, MakeRom(4, 0x33));
        var idx = RomIndex.Scan(lib);
        Check(idx.Entries.Count == 2, "scan: 2 ROMs");
        var games = new List<PatchedGame>
        {
            new() { Rom = rom, Patch = patch, Name = PatchedGame.DefaultName(rom, patch), LastPlayed = 1_700_000_000_000, Favourite = true },
            new() { Rom = outside, Patch = Path.Combine(dir, "T-Eng.ips"), Name = "Elsewhere (English)" },
        };
        var extra = PatchedGame.Entries(games, idx);
        Check(extra.Count == 2, "two patched entries");
        var z = extra[0];
        var zb = idx.Entries.Single(e => e.FullPath == rom);
        Check(z.IsPatched && z.Base == zb && z.Mapper == 1 && z.Category == zb.Category && z.FullPath == rom, "patched entry copies the base ROM's metadata");
        Check(z.Title == "Legend of Zelda, The [Zelda Redux]" && z.Tags.StartsWith("Patched: Zelda Redux.ips"), "patched title / tags: " + z.Title + " / " + z.Tags);
        Check(z.Key != zb.Key && z.Key == games[0].KeyOf(), "own key");
        Check(extra[1].Base == null && extra[1].Mapper == 4 && extra[1].Region == "J", "ROM outside the library: metadata from the file");
        var state = new LibraryState();
        var all = idx.Query(new LibraryQuery { Category = null }, state, extra);
        Check(all.Count == 4, "query lists index + patched entries: " + all.Count);
        int bi = all.IndexOf(zb), pi = all.IndexOf(z);
        Check(bi >= 0 && pi == bi + 1, $"patched entry sorts right after its base ROM ({bi}, {pi})");
        Check(idx.Query(new LibraryQuery { Category = null, Text = "redux" }, state, extra).SequenceEqual(new[] { z }), "search finds the patch name");
        Check(idx.Query(new LibraryQuery { Category = null, Text = "patched" }, state, extra).Count == 2, "search \"patched\" finds patched entries");
        Check(idx.Query(new LibraryQuery { Category = null, Text = "zelda" }, state, extra).Count == 2, "search finds base and patched");
        var fav = idx.Query(new LibraryQuery { Category = null, FavouritesOnly = true }, state, extra);
        Check(fav.SequenceEqual(new[] { z }), "favourites view has the patched favourite only");
        var recent = idx.Query(new LibraryQuery { Category = null, PlayedOnly = true, Sort = LibrarySort.LastPlayed }, state, extra);
        Check(recent.SequenceEqual(new[] { z }), "recent view: patched entry (played), not its base");
        Check(!state.ToggleFavourite(z) && !games[0].Favourite && state.Favourites.Count == 0, "toggle favourite on a patched entry changes the patched game only");
        Check(idx.Query(new LibraryQuery { Category = null }, state).Count == 2, "query without extras unchanged");
    }

    static void IpsLoad(string dir)
    {
        var rom = MakeRom(0, 0x44);
        string romPath = Path.Combine(dir, "ipsgame.nes"), patchPath = Path.Combine(dir, "fix.ips");
        File.WriteAllBytes(romPath, rom);
        var ips = new List<byte>("PATCH"u8.ToArray()) { 0, 0, 16 + 0x20, 0, 3, 0xA9, 0x42, 0xEA };
        ips.AddRange("EOF"u8.ToArray());
        File.WriteAllBytes(patchPath, ips.ToArray());
        var nes = new Nes();
        var c = Cartridge.Load(nes, File.ReadAllBytes(romPath), romPath, File.ReadAllBytes(patchPath), Path.GetFileName(patchPath));
        Check(c.PatchedWith == "fix.ips" && c.Prg[0x20] == 0xA9 && c.Prg[0x21] == 0x42 && c.Prg[0x22] == 0xEA && c.Prg[0x23] == rom[16 + 0x23], "explicit IPS applied by Cartridge.Load");
        var plain = Cartridge.Load(nes, romPath);
        Check(plain.PatchedWith == null && plain.Prg[0x20] == rom[16 + 0x20], "same ROM without the patch is unpatched (explicit patch is not a sibling)");
        bool threw = false;
        try { Cartridge.Load(nes, rom, romPath, "PATCH\0\0\u0010\0\u0008\u0001"u8.ToArray(), "bad.ips"); } catch (InvalidDataException) { threw = true; }
        Check(threw, "an explicit patch that does not fit throws (the host keeps the running game)");
    }

    /// <summary>16 KB PRG + 8 KB CHR NROM-style iNES image with the given mapper; filled from <paramref name="seed"/>.</summary>
    static byte[] MakeRom(int mapper, int seed)
    {
        var r = new byte[16 + 0x4000 + 0x2000];
        "NES\x1A"u8.CopyTo(r);
        r[4] = 1; r[5] = 1; r[6] = (byte)(mapper << 4); r[7] = (byte)(mapper & 0xF0);
        new Random(seed).NextBytes(r.AsSpan(16));
        r[16 + 0x3FFC] = 0x00; r[16 + 0x3FFD] = 0xC0;
        return r;
    }
}
