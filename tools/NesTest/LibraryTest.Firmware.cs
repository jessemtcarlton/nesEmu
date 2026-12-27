using System.IO.Compression;
using System.Security.Cryptography;
using NesCore;
using NesCore.Firmware;
using NesCore.Library;
using NesCore.Systems;

// libtest, part 2: the library's firmware (NesCore.Firmware) with synthetic "firmware" - random bytes whose hashes are registered
// for the test only (no real firmware is needed or written) - and the pieces of Close game and the Systems view that need no
// window: auto state names, rotation, skip rules and atomic writes, the autosave clock, per-system menu scopes, the Systems tiles
// and their icons.
static partial class LibraryTest
{
    static byte[] Random(int size, int seed)
    {
        var b = new byte[size];
        new Random(seed).NextBytes(b);
        return b;
    }

    static FirmwareKnown Known(string platform, string role, string variant, string name, byte[] data, bool wrongSha = false) =>
        new(platform, role, variant, name, data.Length, RomPatcher.Crc32(data), wrongSha ? new string('0', 40) : Convert.ToHexStringLower(SHA1.HashData(data)));

    static void Firmware()
    {
        string dir = Path.Combine(Path.GetTempPath(), "beamracer-fwtest-" + Environment.ProcessId);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(Path.Combine(dir, "Some Set", "BIOS Files"));
        var registered = new List<FirmwareKnown>();
        var keepIndex = FirmwareIndex.Current;
        try
        {
            // two test platforms: a set of three roles (one of them separate) and a per-role platform with region variants
            FirmwareCatalog.Declare(new("test.set", "Test set", [ConsoleSystem.GameAndWatch],
                [new("a", "Part A"), new("b", "Part B"), new("drive", "Drive", Required: false, Separate: true)], FirmwareCoupling.Set));
            FirmwareCatalog.Declare(new("test.region", "Test regions", [ConsoleSystem.Vic20], [new("bios", "Region BIOS")], FirmwareCoupling.PerRole));
            byte[] a = Random(1001, 1), b = Random(1002, 2), drive = Random(1003, 3), u = Random(1004, 4), j = Random(1005, 5), bad = Random(1006, 6);
            void Reg(FirmwareKnown k) { FirmwareCatalog.Register(k); registered.Add(k); }
            Reg(Known("test.set", "a", "", "a.rom", a));
            Reg(Known("test.set", "b", "", "b.rom", b));
            Reg(Known("test.set", "drive", "", "drive.rom", drive));
            Reg(Known("test.region", "bios", "U", "bios_U.bin", u));
            Reg(Known("test.region", "bios", "J", "bios_J.bin", j));
            Reg(Known("test.region", "bios", "E", "bios_E.bin", bad, wrongSha: true)); // the CRC matches, the SHA-1 does not

            File.WriteAllBytes(Path.Combine(dir, "a.rom"), a);
            File.WriteAllBytes(Path.Combine(dir, "Some Set", "BIOS Files", "renamed.bin"), u); // found by hash, whatever its name
            File.WriteAllBytes(Path.Combine(dir, "bad.bin"), bad);
            File.WriteAllBytes(Path.Combine(dir, "Mystery [BIOS].bin"), Random(777, 7)); // named like firmware, unknown
            File.WriteAllBytes(Path.Combine(dir, "game.bin"), Random(1001, 99)); // a firmware size, but not firmware
            using (var z = ZipFile.Open(Path.Combine(dir, "Test BIOS (J).zip"), ZipArchiveMode.Create))
            {
                using (var s = z.CreateEntry("bios_J.bin").Open()) s.Write(j);
                using (var s = z.CreateEntry("drive.rom").Open()) s.Write(drive);
            }
            using (var z = ZipFile.Open(Path.Combine(dir, "Some Game.zip"), ZipArchiveMode.Create))
                using (var s = z.CreateEntry("bios_J.bin").Open()) s.Write(j); // not named like firmware: not looked into

            var idx = FirmwareIndex.Scan([dir]);
            Eq("fw: found", idx.Found.Count, 5);
            Check("fw: loose file by hash", idx.Found.Exists(f => f.Platform == "test.set" && f.Role == "a" && f.Verified));
            Check("fw: renamed file found", idx.Found.Exists(f => f.Variant == "U" && f.Location.EndsWith("renamed.bin", StringComparison.Ordinal)));
            Check("fw: in a zip", idx.Found.Exists(f => f.Variant == "J" && f.Location.EndsWith("|bios_J.bin", StringComparison.Ordinal)));
            Check("fw: other zips not looked into", !idx.Found.Exists(f => f.Location.Contains("Some Game", StringComparison.Ordinal)));
            Check("fw: SHA-1 mismatch is unverified", idx.Found.Exists(f => f.Variant == "E" && !f.Verified));
            Check("fw: unrecognised listed", idx.Unrecognised.Exists(x => x.Location.EndsWith("Mystery [BIOS].bin", StringComparison.Ordinal)));
            Check("fw: a game of firmware size is not firmware", !idx.Found.Exists(f => f.Location.EndsWith("game.bin", StringComparison.Ordinal)));
            Check("fw: firmware files are not games", idx.IsFirmwareFile(Path.Combine(dir, "a.rom")) && idx.IsFirmwareFile(Path.Combine(dir, "Test BIOS (J).zip"))
                && !idx.IsFirmwareFile(Path.Combine(dir, "game.bin")));

            // a set: incomplete (B missing) - its required roles are not used, the separate drive ROM is; mixing follows the coupling
            var set = FirmwareCatalog.Platform("test.set")!;
            Eq("fw: set missing", string.Join(",", idx.Missing(set).Select(r => r.Id)), "b");
            Check("fw: incomplete set not picked", idx.Pick("test.set", "a") == null);
            Check("fw: separate role picked from an incomplete set", idx.Pick("test.set", "drive") != null);
            Check("fw: incomplete set not usable", !FirmwareReport.HasUsable("test.set", idx));
            Check("fw: set roles do not mix", !FirmwareIndex.CanMix("test.set", "a") && FirmwareIndex.CanMix("test.set", "drive") && FirmwareIndex.CanMix("test.region", "bios"));
            var lines = FirmwareReport.Lines(ConsoleSystem.GameAndWatch, idx);
            Check("fw: section says what is missing", lines.Exists(l => l.Heading && l.Text.Contains("missing Part B", StringComparison.Ordinal)), string.Join(" / ", lines.Select(l => l.Text)));
            Eq("fw: tile line incomplete", FirmwareReport.Summary(ConsoleSystem.GameAndWatch, idx), "BIOS: 1 of 2");
            File.WriteAllBytes(Path.Combine(dir, "b.rom"), b);
            idx = FirmwareIndex.Scan([dir]);
            Eq("fw: set complete", idx.Missing(set).Count, 0);
            Check("fw: complete set picked", idx.ReadPick("test.set", "a") is { } ra && ra.AsSpan().SequenceEqual(a) && idx.ReadPick("test.set", "b") != null);
            Eq("fw: tile line complete", FirmwareReport.Summary(ConsoleSystem.GameAndWatch, idx), "BIOS \u2713");

            // region variants: the game's region first, then the order given; a verified copy before an unverified one
            Eq("fw: US game gets U", idx.Pick("test.region", "bios", "U", "E", "J")?.Variant, "U");
            Eq("fw: Japanese game gets J", idx.Pick("test.region", "bios", "J", "U", "E")?.Variant, "J");
            Eq("fw: European game gets E (unverified, the only E)", idx.Pick("test.region", "bios", "E", "U", "J")?.Variant, "E");
            Check("fw: ReadVerified skips the unverified", idx.ReadVerified("test.region", "bios", "E") == null);

            // hidden when nothing is found; the file next to the settings; a changed file is not used
            Eq("fw: section hidden without firmware", FirmwareReport.Lines(ConsoleSystem.VirtualBoy, idx).Count, 0);
            Check("fw: no tile line without firmware", FirmwareReport.Summary(ConsoleSystem.VirtualBoy, idx) == null);
            // the PC Engine CD runs on BeamRacer's System Card only: its section says so with nothing found
            var pceCd = FirmwareReport.Lines(ConsoleSystem.PcEngineCd, idx);
            Check("fw: built-in System Card listed", pceCd.Count == 2 && pceCd[0].Heading && pceCd[0].Ok && pceCd[1].Text.Contains("BeamRacer's own System Card", StringComparison.Ordinal));
            Eq("fw: built-in tile line", FirmwareReport.Summary(ConsoleSystem.PcEngineCd, idx), "BIOS: built-in");
            string saved = Path.Combine(dir, "firmware.json");
            idx.Save(saved);
            var back = FirmwareIndex.Load(saved);
            Check("fw: saved and loaded", back.Found.Count == idx.Found.Count && back.Unrecognised.Count == idx.Unrecognised.Count
                && back.Found.Zip(idx.Found).All(p => p.First == p.Second));
            File.WriteAllBytes(Path.Combine(dir, "a.rom"), Random(1001, 42));
            Check("fw: changed file refused", back.ReadPick("test.set", "a") == null);
            File.WriteAllBytes(Path.Combine(dir, "a.rom"), a);

            CoreLibraryFirmware(dir, registered);
        }
        finally
        {
            foreach (var k in registered) FirmwareCatalog.Unregister(k);
            FirmwareCatalog.Undeclare("test.set");
            FirmwareCatalog.Undeclare("test.region");
            FirmwareIndex.Current = keepIndex;
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    /// <summary>The cores' BIOS settings with the library as a source: synthetic images registered under the real platforms (the
    /// catalog's real entries stay; the test's are removed afterwards).</summary>
    static void CoreLibraryFirmware(string dir, List<FirmwareKnown> registered)
    {
        void Reg(FirmwareKnown k) { FirmwareCatalog.Register(k); registered.Add(k); }
        string lib = Path.Combine(dir, "lib");
        Directory.CreateDirectory(lib);
        byte[] gba = Random(GbaCore.GbaBios.Size, 11);
        byte[] cdU = Random(MdCore.McdBios.Size, 12), cdJ = Random(MdCore.McdBios.Size, 13);
        byte[] g = Random(MdCore.MarsBios.VectorSize, 14), m = Random(MdCore.MarsBios.MasterSize, 15), s = Random(MdCore.MarsBios.SlaveSize, 16);
        Reg(Known("gba", "bios", "", "gba_bios.bin", gba));
        Reg(Known("segacd", "bios", "U", "bios_CD_U.bin", cdU));
        Reg(Known("segacd", "bios", "J", "bios_CD_J.bin", cdJ));
        Reg(Known("32x", "m68k", "", "32X_G_BIOS.BIN", g));
        Reg(Known("32x", "master", "", "32X_M_BIOS.BIN", m));
        Reg(Known("32x", "slave", "", "32X_S_BIOS.BIN", s));
        File.WriteAllBytes(Path.Combine(lib, "x1.bin"), gba);
        File.WriteAllBytes(Path.Combine(lib, "x2.bin"), cdU);
        File.WriteAllBytes(Path.Combine(lib, "x3.bin"), cdJ);
        File.WriteAllBytes(Path.Combine(lib, "x4.bin"), g);
        File.WriteAllBytes(Path.Combine(lib, "x5.bin"), m);
        FirmwareIndex.Current = FirmwareIndex.Scan([lib]);
        var gbaMode = GbaCore.GbaBiosFile.Mode;
        var mcdMode = MdCore.McdBiosFile.Mode;
        var marsMode = MdCore.MarsBiosFile.Mode;
        try
        {
            GbaCore.GbaBiosFile.Mode = GbaCore.GbaBiosMode.Library;
            Check("fw: GBA from library", GbaCore.GbaBiosFile.ForGame(null) is { } gb && gb.AsSpan().SequenceEqual(gba));
            GbaCore.GbaBiosFile.Mode = GbaCore.GbaBiosMode.BuiltIn;
            Check("fw: GBA built-in ignores the library", GbaCore.GbaBiosFile.ForGame(null) == null);

            MdCore.McdBiosFile.Mode = MdCore.McdBiosMode.Library;
            Eq("fw: Sega CD US disc gets U", MdCore.McdBiosFile.ForGame(null, MdCore.MdRegion.Usa).Id, RomPatcher.Crc32(cdU));
            Eq("fw: Sega CD Japanese disc gets J", MdCore.McdBiosFile.ForGame(null, MdCore.MdRegion.Japan).Id, RomPatcher.Crc32(cdJ));
            Eq("fw: Sega CD European disc falls back to U", MdCore.McdBiosFile.ForGame(null, MdCore.MdRegion.Europe).Id, RomPatcher.Crc32(cdU));

            MdCore.MarsBiosFile.Mode = MdCore.MarsBiosMode.Library;
            bool threw = false;
            try { MdCore.MarsBiosFile.ForGame(null); } catch (MdCore.MarsBiosMissingException) { threw = true; }
            Check("fw: 32X incomplete set refused (no mixing with built-in parts)", threw);
            MdCore.MarsBiosFile.Mode = MdCore.MarsBiosMode.Auto;
            Check("fw: 32X Auto with an incomplete set runs the built-in set", MdCore.MarsBiosFile.ForGame(null).Id == 0);
            File.WriteAllBytes(Path.Combine(lib, "x6.bin"), s);
            FirmwareIndex.Current = FirmwareIndex.Scan([lib]);
            MdCore.MarsBiosFile.Mode = MdCore.MarsBiosMode.Library;
            Eq("fw: 32X complete set from library", MdCore.MarsBiosFile.ForGame(null).Id, MdCore.MarsBios.FromFiles(g, m, s).Id);
        }
        finally
        {
            GbaCore.GbaBiosFile.Mode = gbaMode;
            MdCore.McdBiosFile.Mode = mcdMode;
            MdCore.MarsBiosFile.Mode = marsMode;
        }
    }

    static void CloseGameUnits()
    {
        // auto state names: their own suffixes, never a numbered slot's; copied with the game's other files
        Eq("auto: close suffix", AutoStates.Suffix(0), ".ssauto");
        Eq("auto: periodic suffix", AutoStates.Suffix(2), ".ssauto2");
        Check("auto: state suffixes", AutoStates.IsStateSuffix(".ssauto") && AutoStates.IsStateSuffix(".ssauto3") && AutoStates.IsStateSuffix(".ssauto1.mv")
            && AutoStates.IsStateSuffix(".ss7") && !AutoStates.IsStateSuffix(".ssauto4") && !AutoStates.IsStateSuffix(".ssautox") && !AutoStates.IsStateSuffix(".sav"));
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Local);
        Eq("auto: first empty slot", AutoStates.NextPeriodic(i => i == 1 ? t0 : null), 2);
        Eq("auto: oldest when all full", AutoStates.NextPeriodic(i => t0.AddMinutes(i == 2 ? -10 : i)), 2);
        Check("auto: skip rules", AutoStates.SkipReason(true, true, false, false, false, false) == null
            && AutoStates.SkipReason(true, true, true, false, false, false) != null && AutoStates.SkipReason(true, true, false, true, false, false) != null
            && AutoStates.SkipReason(true, true, false, false, true, false) != null && AutoStates.SkipReason(true, true, false, false, false, true) != null
            && AutoStates.SkipReason(false, true, false, false, false, false) != null);
        string dir = Path.Combine(Path.GetTempPath(), "beamracer-autotest-" + Environment.ProcessId);
        try
        {
            string path = AutoStates.PathFor(Path.Combine(dir, "Game"), 0);
            var frame = new uint[256 * 240];
            AutoStates.Write(path, [1, 2, 3], frame, 256, 240);
            File.WriteAllBytes(path + ".mv", [9]);
            AutoStates.Write(path, [4, 5], frame, 256, 240);
            Check("auto: written atomically, replaced", File.ReadAllBytes(path).SequenceEqual(new byte[] { 4, 5 }) && !File.Exists(path + ".tmp"));
            Check("auto: thumbnail written, stale movie marker removed", File.Exists(StateThumbnail.PathFor(path)) && !File.Exists(path + ".mv"));
            Eq("auto: listed", AutoStates.List(Path.Combine(dir, "Game")).Count, 1);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }

        // the clock: running time only, capped per tick, off at 0, forced by DueNow
        var clock = new AutoSaveClock { IntervalMinutes = 1 };
        int due = 0;
        for (int i = 0; i < 60 * 60 * 3 + 30; i++) if (clock.Tick(1 / 60.0, true)) due++; // 3 minutes of frames
        Eq("auto: due once a minute", due, 3);
        clock.Restart();
        Check("auto: paused time not counted", !clock.Tick(1000, false) && clock.RunningSeconds < 1);
        Check("auto: a stall counts one second", !clock.Tick(500, true) && clock.RunningSeconds <= 1.01);
        clock.IntervalMinutes = 0;
        Check("auto: off", !clock.Tick(120, true));
        clock.DueNow();
        Check("auto: forced", clock.Tick(0.016, true));

        // per-system menus: a family's items show for each of its systems, and for none other while a game runs
        Check("scope: no game shows all", SystemScope.Shows(SystemScope.GameBoy, null));
        Check("scope: family", SystemScope.Shows(SystemScope.MegaDrive, ConsoleSystem.SegaCd) && SystemScope.Shows(SystemScope.MegaDrive, ConsoleSystem.Sega32X)
            && SystemScope.Shows(SystemScope.GameBoy, ConsoleSystem.GameBoyColor) && SystemScope.Shows(SystemScope.Commodore, ConsoleSystem.Commodore64));
        Check("scope: other systems hidden", !SystemScope.Shows(SystemScope.GameBoy, ConsoleSystem.Nes) && !SystemScope.Shows(SystemScope.Nes, ConsoleSystem.SuperNes)
            && !SystemScope.Shows(SystemScope.SegaCd, ConsoleSystem.MegaDrive));

        // the Systems view: a tile per system with its count, in the registry's order; opened after Close game with two or more
        var tiles = LibrarySystems.Tiles([ConsoleSystem.GameBoy, ConsoleSystem.Nes, ConsoleSystem.GameBoy, ConsoleSystem.SegaCd]);
        Eq("tiles: systems", string.Join(",", tiles.Select(t => t.System + ":" + t.Games)), "Nes:1,GameBoy:2,SegaCd:1");
        Check("tiles: Systems view after close", LibrarySystems.OpenSystemsAfterClose(tiles) && !LibrarySystems.OpenSystemsAfterClose(tiles.Take(1).ToList()));
        foreach (ConsoleSystem s in Enum.GetValues<ConsoleSystem>())
        {
            var px = SystemIcons.For(s);
            Check("icons: " + s, px.Length == SystemIcons.Size * SystemIcons.Size && px.Any(p => p >> 24 != 0));
        }
    }
}
