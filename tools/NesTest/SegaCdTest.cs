using System.Diagnostics;
using MdCore;
using NesCore.Media;
using NesCore.Systems;

// segacdtest [--shots dir] [--keep dir] [--verbose]
//   The Sega CD: builds a test disc (a cue sheet with a mode 1 data track and an audio track, BeamRacer's own 68000 programs)
//   and boots it on the built-in BIOS. The sub CPU's program reads sectors through the BIOS (CDCREAD / CDCTRN to program RAM,
//   a DMA to Word RAM), draws with the graphics ASIC, plays the PCM chip, writes and verifies a backup RAM file and starts the
//   CD-DA track; the main CPU's program hands Word RAM over and back, shows the ASIC's picture and checksums it. Then: CD-DA and
//   PCM are heard, save states round-trip, two runs are identical, a disc swap goes through the tray, the timing per frame.
// segacdtest --make <dir>
//   Only writes the test disc (BRTEST.cue / BRTEST.bin and BRTEST.iso) to <dir>.
static class SegaCdTest
{
    const int DataSectors = SegaCdTestDisc.DataSectors, AudioPregap = SegaCdTestDisc.AudioPregap;
    const uint Results = SegaCdTestDisc.Results;

    public static int Run(string[] a)
    {
        string? shots = null, keep = null, make = null;
        bool verbose = false;
        for (int i = 1; i < a.Length; i++)
            switch (a[i])
            {
                case "--shots": shots = a[++i]; break;
                case "--keep": keep = a[++i]; break;
                case "--make": make = a[++i]; break;
                case "--verbose": verbose = true; break;
            }
        if (make != null)
        {
            Directory.CreateDirectory(make);
            SegaCdTestDisc.WriteDisc(make);
            Console.WriteLine($"segacdtest: wrote {Path.Combine(make, "BRTEST.cue")}");
            return 0;
        }
        string dir = keep ?? Path.Combine(Path.GetTempPath(), "brsegacd-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        int failed = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        }
        var sw = Stopwatch.StartNew();
        try
        {
            SegaCdTestDisc.WriteDisc(dir);
            string cue = Path.Combine(dir, "BRTEST.cue");
            using var disc = CdImage.Open(cue);
            Check(disc.Tracks.Count == 2 && disc.Tracks[1].Pregap == AudioPregap && disc.Tracks[1].Start == DataSectors + AudioPregap,
                $"the test disc's table of contents ({disc.Tracks.Count} tracks, track 2 at {disc.Tracks[1].Start})");
            Check(MegaCd.IsSegaCdDisc(disc), "the disc is a Sega CD disc");
            Check(RomFiles.DetectCd(disc) == ConsoleSystem.SegaCd, "content detection says Sega CD");

            var md = new Md { DiscardOutput = true, SampleRate = 48000, McdBiosOverride = McdBios.BuiltIn };
            // a two-disc set (the cue sheet, then the .iso of its data track) with disc 1 in the drive
            var iso = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
            md.LoadDiscs([disc, iso], [("Disc 1", "BRTEST.cue"), ("Disc 2", "BRTEST.iso")], 0, cue);
            Check(md.Media is { } bay && bay.Set.Count == 2 && bay.Mounted(0) == 0, "the media bay holds both discs, disc 1 inserted");
            Check(((IConsoleCore)md).System == ConsoleSystem.SegaCd, "the core reports the Sega CD");
            Check(md.Cart?.Title == "BEAMRACER SEGA CD TEST", $"the title from the disc header ({md.Cart?.Title})");
            int frames = 0;
            var run = Stopwatch.StartNew();
            while (frames < 900 && md.Mcd!.Read16(0xFF8020) != 0x600D)
            {
                md.RunFrame();
                if (++frames == 40 && shots != null)
                {
                    // the built-in BIOS's boot screen while the drive reads the table of contents
                    Directory.CreateDirectory(shots);
                    string boot = Path.GetFullPath(Path.Combine(shots, "segacd-boot.png"));
                    CompatTest.Png.Save(md.FrameBuffer, boot, md.FrameWidth, md.FrameHeight);
                    Console.WriteLine($"  boot screen: {boot}");
                }
            }
            double bootMs = run.Elapsed.TotalMilliseconds / Math.Max(1, frames);
            var cd = md.Mcd!;
            Check(cd.Read16(0xFF8020) == 0x600D, $"the sub CPU's test program finished (step {cd.Read16(0xFF8020):X4} after {frames} frames)");
            uint R(uint o) => (uint)(cd.ProgramRam[Results + o] << 24 | cd.ProgramRam[Results + o + 1] << 16 | cd.ProgramRam[Results + o + 2] << 8 | cd.ProgramRam[Results + o + 3]);
            var user = SegaCdTestDisc.UserData();
            uint Sum(int from, int n) { uint s = 0; for (int i = 0; i < n; i++) s += user[from + i]; return s; }
            Check(R(0) == Sum(16 * 2048, 4096), $"CDCREAD / CDCTRN of sectors 16-17 to program RAM (sum {R(0):X8}, expected {Sum(16 * 2048, 4096):X8})");
            Check(R(4) == 0x00021601, $"the first sector's header is 00:02:16 mode 1 ({R(4):X8})");
            Check(R(8) == Sum(18 * 2048, 2048), $"the decoder's DMA of sector 18 to Word RAM (sum {R(8):X8}, expected {Sum(18 * 2048, 2048):X8})");
            uint gfx = SegaCdTestDisc.ExpectedStampSum();
            Check(R(12) == gfx, $"the graphics ASIC's picture (sum {R(12):X8}, expected {gfx:X8})");
            int pcmAddr = cd.ProgramRam[Results + 16] << 8 | cd.ProgramRam[Results + 17];
            Check(pcmAddr != 0, $"the PCM channel's address moved ({pcmAddr:X4})");
            Check(R(20) == 1, $"backup RAM: BRMWRITE then BRMVERIFY ({R(20):X})");
            Check(cd.BackupFiles().Contains("BEAMTEST___"), $"backup RAM holds the file ({string.Join(",", cd.BackupFiles())})");
            Check(R(24) == 1, "MSCPLAY of track 2 was called");

            // sound: CD-DA (track 2's 441 Hz tone) and the PCM's square wave, after the drive has sought to the track
            md.DiscardOutput = false;
            md.ClearAudio();
            var buf = new float[48000];
            double energy = 0;
            int got = 0;
            for (int f = 0; f < 120; f++)
            {
                md.RunFrame();
                int n = md.ReadSamples(buf);
                if (f >= 60) { for (int i = 0; i < n; i++) energy += buf[i] * buf[i]; got += n; }
            }
            double rms = Math.Sqrt(energy / Math.Max(1, got));
            Check(cd.DriveState == CddState.Playing && disc.TrackAt(cd.DriveLba)?.Number == 2,
                $"the drive plays track 2 (state {cd.DriveState}, LBA {cd.DriveLba})");
            Check(rms > 0.02, $"CD-DA and PCM are heard (RMS {rms:F3})");
            uint mainSum = (uint)(md.Read16(0xA12010) << 16 | md.Read16(0xA12012));
            Check(mainSum == gfx, $"the main CPU read the same picture after Word RAM came back ({mainSum:X8})");
            md.DiscardOutput = true;

            if (shots != null)
            {
                Directory.CreateDirectory(shots);
                string png = Path.GetFullPath(Path.Combine(shots, "segacd-test.png"));
                CompatTest.Png.Save(md.FrameBuffer, png, md.FrameWidth, md.FrameHeight);
                Console.WriteLine($"  picture: {png}");
            }

            // states: raw size, a round trip, determinism, and the file format's refusals
            using var raw = new MemoryStream();
            md.SaveStateRaw(raw);
            var state = md.SaveState();
            Console.WriteLine($"  state: {raw.Length / 1024} KB raw, {state.Length / 1024} KB compressed");
            for (int f = 0; f < 30; f++) md.RunFrame();
            uint h1 = md.StateHash();
            md.LoadState(state);
            for (int f = 0; f < 30; f++) md.RunFrame();
            Check(md.StateHash() == h1, "a state round trip runs the same frames");
            md.LoadStateRaw(raw.ToArray());
            for (int f = 0; f < 30; f++) md.RunFrame();
            Check(md.StateHash() == h1, "a raw state (rewind, run-ahead) round trip runs the same frames");
            var bad = (byte[])state.Clone();
            bad[8] ^= 1;
            bool refused = false;
            try { md.LoadState(bad); } catch (InvalidDataException) { refused = true; }
            Check(refused, "a state of another disc is refused");

            var md2 = new Md { DiscardOutput = true, SampleRate = 48000, McdBiosOverride = McdBios.BuiltIn };
            using (var disc2 = CdImage.Open(cue))
            {
                md2.LoadDisc(disc2, cue);
                var md3 = new Md { DiscardOutput = true, SampleRate = 48000, McdBiosOverride = McdBios.BuiltIn };
                using var disc3 = CdImage.Open(cue);
                md3.LoadDisc(disc3, cue);
                for (int f = 0; f < 400; f++) { md2.RunFrame(); md3.RunFrame(); }
                Check(md2.StateHash() == md3.StateHash(), "two runs from power on are identical");
            }

            // speed on the running test disc (sub CPU, CD-DA, PCM)
            md.DiscardOutput = false;
            var t = Stopwatch.StartNew();
            for (int f = 0; f < 300; f++) { md.RunFrame(); md.ReadSamples(buf); }
            double ms = t.Elapsed.TotalMilliseconds / 300;
            Console.WriteLine($"  speed: {ms:F2} ms/frame running (boot {bootMs:F2} ms/frame)");

            // the battery: the backup RAM file survives a save and a load into a new console
            var save = md.GetBatteryRam();
            Check(save != null && save.Length == 0x2000, $"the save is the 8 KB backup RAM ({save?.Length})");

            // a disc swap goes through the tray and reads the new table of contents
            var swap = new InputFrame();
            new MediaCommand(MediaAction.Insert, MegaCd.DriveSlot, 1).WriteTo(ref swap);
            md.ApplyInput(swap);
            Check(cd.DriveState == CddState.TrayOpen, $"swapping the disc opens the tray ({cd.DriveState})");
            for (int f = 0; f < 200; f++) md.RunFrame();
            Check(cd.DriveState is CddState.Stopped or CddState.Paused && ReferenceEquals(cd.Disc, iso), $"the new disc is read ({cd.DriveState})");
            var swapped = md.SaveState();
            md.ApplyInput(new InputFrame()); // no command
            var back = new InputFrame();
            new MediaCommand(MediaAction.Insert, MegaCd.DriveSlot, 0).WriteTo(ref back);
            md.ApplyInput(back);
            md.LoadState(swapped);
            Check(ReferenceEquals(cd.Disc, iso) && md.Media!.Mounted(0) == 1, "a state brings back the disc that was in the drive");

            // netplay: the host announces the disc's identity, a joiner finds its own copy of the disc by it (never the .iso,
            // whose identity differs: no audio track); RetroAchievements hashes the first 512 bytes of the first data sector
            var id = disc.Identity();
            var hostGame = NesCore.NetplayContent.NetplayHostGame.Create(ConsoleSystem.SegaCd, ((IConsoleCore)md).ContentCrc, id, id, cue);
            NesCore.NetplayContent.NetplayCandidate Cand(string path) => new()
            {
                Name = Path.GetFileName(path), Key = path, Open = () => File.OpenRead(path), OpenDisc = () => CdImage.Open(path),
            };
            var match = NesCore.NetplayContent.NetplayGameMatcher.Find(hostGame.Offer, [Cand(Path.Combine(dir, "BRTEST.iso")), Cand(cue)]);
            Check(!hostGame.Offer.RomOffered && match?.Candidate.Key == cue, $"netplay: the joiner's disc is found by its identity ({match?.Candidate.Key})");
            string ra = NesCore.Achievements.AchievementSession.GameHash(id, ConsoleSystem.SegaCd);
            string want = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(SegaCdTestDisc.UserData().AsSpan(0, 512)));
            Check(ra == want, $"RetroAchievements hash: MD5 of the boot sector's first 512 bytes ({ra})");

            // the same disc as a CHD (written as chdman's createcd lays it out): the same identity, so netplay pairs a CHD with a
            // cue sheet, the same RetroAchievements hash, and the test program runs from it
            var (chdFrames, chdLines) = ChdWriter.FromDisc(disc);
            string chdPath = Path.Combine(dir, "BRTEST.chd");
            File.WriteAllBytes(chdPath, ChdWriter.Write(chdFrames, chdLines, _ => ChdWriter.Store.Auto));
            using (var chdDisc = CdImage.Open(chdPath))
            {
                Check(chdDisc.Id == disc.Id && chdDisc.Identity().AsSpan().SequenceEqual(id), $"CHD: the same identity as the cue sheet ({chdDisc.Id:X8})");
                Check(NesCore.Achievements.AchievementSession.GameHash(chdDisc.Identity(), ConsoleSystem.SegaCd) == ra, "CHD: the same RetroAchievements hash");
                Check(RomFiles.Detect(chdPath) == ConsoleSystem.SegaCd, "CHD: detected as a Sega CD disc");
            }
            var chdMatch = NesCore.NetplayContent.NetplayGameMatcher.Find(hostGame.Offer, [Cand(Path.Combine(dir, "BRTEST.iso")), Cand(chdPath)]);
            Check(chdMatch?.Candidate.Key == chdPath, $"netplay: a joiner holding the CHD matches the host's cue sheet ({chdMatch?.Candidate.Key})");
            var chdMd = new Md { DiscardOutput = true, SampleRate = 48000, McdBiosOverride = McdBios.BuiltIn };
            chdMd.LoadDisc(CdImage.Open(chdPath), chdPath);
            int chdFramesRun = 0;
            while (chdFramesRun < 900 && chdMd.Mcd!.Read16(0xFF8020) != 0x600D) { chdMd.RunFrame(); chdFramesRun++; }
            Check(chdMd.Mcd!.Read16(0xFF8020) == 0x600D && chdMd.ContentCrc == ((IConsoleCore)md).ContentCrc,
                $"CHD: the test program runs from the CHD (step {chdMd.Mcd!.Read16(0xFF8020):X4} after {chdFramesRun} frames)");
            chdMd.CloseDiscs();

            failed += IsoBoot(dir, verbose);
            failed += Units(verbose);
            failed += OriginalBiosBackupRam(dir, verbose);
            failed += CheckedBiosNames(dir, verbose);
            failed += SaveLayouts(dir, verbose);
            failed += SegaCdHostTest.Run(dir, verbose);
            failed += BootRoutines(dir, verbose);
        }
        finally
        {
            if (keep == null) try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        Console.WriteLine($"segacdtest: {failed} failed, {sw.Elapsed.TotalSeconds:F0} s");
        return failed == 0 ? 0 : 1;
    }


    /// <summary>A file named as a region's original by another tool (us_scd1_9210.bin) beside the disc is used only when its bytes are a
    /// known Sega CD BIOS. A 128 KB file of zeros under that name is not found, so it cannot stand in for a verified original (its CRC
    /// would go into save states and netplay as the BIOS id).</summary>
    static int CheckedBiosNames(string dir, bool verbose)
    {
        int failed = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        }
        string folder = Path.Combine(dir, "checked-bios");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        string disc = Path.Combine(folder, "BRTEST.iso");
        // no other copy may stand in for the test's files: the host's folders and any override are set aside
        var savedOverride = McdBiosFile.Override;
        var savedDirs = McdBiosFile.SearchDirs.ToArray();
        McdBiosFile.Override = null;
        McdBiosFile.SearchDirs.Clear();
        NesCore.Firmware.FirmwareKnown? known = null;
        try
        {
            var zeros = new byte[McdBios.Size];
            uint zerosCrc = NesCore.RomPatcher.Crc32(zeros);
            foreach (var name in McdBios.CheckedNames) File.WriteAllBytes(Path.Combine(folder, name), zeros);
            Check(McdBiosFile.FindFile(disc, MdRegion.Usa) == null && McdBiosFile.FindFile(disc, MdRegion.Europe) == null && McdBiosFile.FindFile(disc, MdRegion.Japan) == null,
                "a 128 KB file of zeros named as a region's BIOS beside the disc is not found");
            Check(McdBiosFile.Find(disc, MdRegion.Usa)?.Id != zerosCrc, "the built-in or library BIOS is used instead of that file");

            // a file of the same size that the catalog knows (registered here as a synthetic image, removed in finally) is found under the name
            var good = new byte[McdBios.Size];
            for (int i = 0; i < good.Length; i++) good[i] = (byte)(i * 7 + 3);
            uint goodCrc = NesCore.RomPatcher.Crc32(good);
            known = new NesCore.Firmware.FirmwareKnown("segacd", "bios", "U", "us_scd1_9210.bin", McdBios.Size, goodCrc, "5eed0000000000000000000000000000000000a1");
            NesCore.Firmware.FirmwareCatalog.Register(known);
            File.WriteAllBytes(Path.Combine(folder, "us_scd1_9210.bin"), good);
            Check(McdBiosFile.FindFile(disc, MdRegion.Usa)?.Id == goodCrc, "a file of a catalogued Sega CD BIOS under a checked name beside the disc is found");
        }
        finally
        {
            if (known != null) NesCore.Firmware.FirmwareCatalog.Unregister(known);
            McdBiosFile.Override = savedOverride;
            McdBiosFile.SearchDirs.Clear();
            McdBiosFile.SearchDirs.AddRange(savedDirs);
        }
        return failed;
    }

    /// <summary>With a boot ROM other than the built-in one, a blank backup RAM shows Sega's empty layout to the sub CPU's first
    /// read (what Sega's BIOS writes when it formats); RAM holding anything is left alone. The ROM here is a synthetic stand-in
    /// (a loop), not Sega's.</summary>
    static int OriginalBiosBackupRam(string dir, bool verbose)
    {
        int failed = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        }
        var rom = new byte[McdBios.Size];
        rom[0] = 0x00; rom[1] = 0xFF; rom[2] = 0xFF; rom[3] = 0x00; // SP
        rom[7] = 0x08;                                             // PC 8: bra *
        rom[8] = 0x60; rom[9] = 0xFE;
        var bios = McdBios.FromFile(rom);
        foreach (bool blank in new[] { true, false })
        {
            using var disc = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
            var md = new Md { DiscardOutput = true, McdBiosOverride = bios };
            md.LoadDisc(disc, "BRTEST.iso");
            var cd = md.Mcd!;
            if (!blank) cd.BackupRam[5] = 0x42;
            md.RunFrame();
            var tail = new byte[16];
            for (int i = 0; i < 16; i++) tail[i] = cd.Read8((uint)(0xFE3FE1 + i * 2));
            string s = System.Text.Encoding.ASCII.GetString(tail);
            if (blank)
                Check(s == "RAM_CARTRIDGE___" && cd.BackupRam[0x1FE0] == (byte)'S' && cd.BackupRam[0x1FD1] == 0x7D && cd.BackupRam[0] == 0,
                    $"an original BIOS finds a blank backup RAM in Sega's empty layout ({s.Replace('\0', '.')})");
            else
                Check(tail.All(b => b == 0) && cd.BackupRam[5] == 0x42, "backup RAM holding data is left as it is");
            md.CloseDiscs();
        }
        // Sega's layout with a save in it: the empty tail and a data byte (LoadDisc has written BeamRacer's signature, so the RAM
        // is cleared first). The built-in BIOS's power-on leaves it byte for byte, and so do the test program's BRMWRITE and
        // BRMVERIFY, which find no file in it.
        {
            using var disc = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
            var md = new Md { DiscardOutput = true, McdBiosOverride = McdBios.BuiltIn };
            md.LoadDisc(disc, "BRTEST.iso");
            var cd = md.Mcd!;
            Array.Clear(cd.BackupRam);
            SegaTail.CopyTo(cd.BackupRam.AsSpan(0x1FC0));
            cd.BackupRam[5] = 0x42;
            var before = cd.BackupRam.ToArray();
            md.PowerOn();
            md.RunFrame();
            Check(cd.BackupRam.AsSpan().SequenceEqual(before), "the built-in BIOS leaves a backup RAM in Sega's layout as it is (power-on)");
            md.CloseDiscs();
        }
        {
            using var disc = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
            var md = new Md { DiscardOutput = true, McdBiosOverride = McdBios.BuiltIn };
            md.LoadDisc(disc, "BRTEST.iso");
            var cd = md.Mcd!;
            Array.Clear(cd.BackupRam);
            SegaTail.CopyTo(cd.BackupRam.AsSpan(0x1FC0));
            cd.BackupRam[5] = 0x42;
            var before = cd.BackupRam.ToArray();
            for (int f = 0; f < 900 && md.Mcd!.Read16(0xFF8020) != 0x600D; f++) md.RunFrame();
            Check(cd.Read16(0xFF8020) == 0x600D && cd.BackupRam.AsSpan().SequenceEqual(before),
                "the test program's BRMWRITE and BRMVERIFY leave a backup RAM in Sega's layout byte for byte as it is");
            md.CloseDiscs();
        }
        // a RAM with no file in it goes to the BIOS that comes next: BeamRacer's layout under built-in BIOS, Sega's empty layout
        // under an original one (both directions); a RAM with a file in it is left for the BIOS that wrote it
        {
            using var disc = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
            var md = new Md { DiscardOutput = true, McdBiosOverride = McdBios.BuiltIn };
            md.LoadDisc(disc, "BRTEST.iso");
            var cd = md.Mcd!;
            Array.Clear(cd.BackupRam);
            SegaTail.CopyTo(cd.BackupRam.AsSpan(0x1FC0));
            md.PowerOn();
            Check(System.Text.Encoding.ASCII.GetString(cd.BackupRam, 0x1FC0, 16) == "BEAMRACER-BRAM01" && cd.BackupRam.AsSpan(0, 0x1FC0).IndexOfAnyExcept((byte)0) < 0,
                "an empty RAM in Sega's layout is formatted for the built-in BIOS at power-on");
            md.CloseDiscs();
        }
        {
            // an empty BeamRacer-layout RAM under an original BIOS: given Sega's empty layout at the first read
            using var disc = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
            var md = new Md { DiscardOutput = true, McdBiosOverride = bios };
            md.LoadDisc(disc, "BRTEST.iso");
            var cd = md.Mcd!;
            Array.Clear(cd.BackupRam);
            System.Text.Encoding.ASCII.GetBytes("BEAMRACER-BRAM01").CopyTo(cd.BackupRam, 0x1FC0);
            _ = cd.Read8(0xFE0001);
            Check(cd.BackupRam.AsSpan(0, 0x1FC0).IndexOfAnyExcept((byte)0) < 0 && cd.BackupRam.AsSpan(0x1FC0).SequenceEqual(SegaTail),
                "an empty BeamRacer-layout RAM is given Sega's empty layout under an original BIOS");
            md.CloseDiscs();
            // a BeamRacer-layout RAM with a file in it (a directory entry in use) is left as it is under an original BIOS
            using var disc2 = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
            var md2 = new Md { DiscardOutput = true, McdBiosOverride = bios };
            md2.LoadDisc(disc2, "BRTEST.iso");
            var cd2 = md2.Mcd!;
            Array.Clear(cd2.BackupRam);
            System.Text.Encoding.ASCII.GetBytes("BEAMRACER-BRAM01").CopyTo(cd2.BackupRam, 0x1FC0);
            cd2.BackupRam[120 * 64] = (byte)'A';
            var kept = cd2.BackupRam.ToArray();
            _ = cd2.Read8(0xFE0001);
            Check(cd2.BackupRam.AsSpan().SequenceEqual(kept), "a BeamRacer-layout RAM holding a file is left as it is under an original BIOS");
            md2.CloseDiscs();
        }
        // BRMFORMAT (function 6) under the built-in BIOS: a RAM in Sega's layout with a save is refused (carry set, nothing
        // written), so a game's own format cannot erase what an original BIOS saved; a blank RAM and Sega's empty layout still
        // format. BRMVERIFY (function 8) in that RAM finds no file: d0 0, carry set.
        {
            using var disc = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
            var md = new Md { DiscardOutput = true, McdBiosOverride = McdBios.BuiltIn };
            md.LoadDisc(disc, "BRTEST.iso");
            var cd = md.Mcd!;
            Array.Clear(cd.BackupRam);
            SegaTail.CopyTo(cd.BackupRam.AsSpan(0x1FC0));
            cd.BackupRam[5] = 0x42;
            var before = cd.BackupRam.ToArray();
            var (returned, carry, _) = CallBuram(md, 6);
            Check(returned && carry && cd.BackupRam.AsSpan().SequenceEqual(before),
                "BRMFORMAT under the built-in BIOS refuses a Sega-layout RAM holding a save: carry set, RAM byte for byte unchanged");
            var (verifyReturned, verifyCarry, verifyD0) = CallBuram(md, 8);
            Check(verifyReturned && verifyCarry && (verifyD0 & 0xFFFF) == 0 && cd.BackupRam.AsSpan().SequenceEqual(before),
                $"BRMVERIFY in that RAM finds no file: d0 0, carry set ({verifyD0:X8})");
            md.CloseDiscs();
        }
        {
            using var disc = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
            var md = new Md { DiscardOutput = true, McdBiosOverride = McdBios.BuiltIn };
            md.LoadDisc(disc, "BRTEST.iso");
            var cd = md.Mcd!;
            Array.Clear(cd.BackupRam);
            var (returned, carry, _) = CallBuram(md, 6);
            Check(returned && !carry && System.Text.Encoding.ASCII.GetString(cd.BackupRam, 0x1FC0, 16) == "BEAMRACER-BRAM01",
                "BRMFORMAT formats a blank backup RAM under the built-in BIOS");
            md.CloseDiscs();
        }
        {
            using var disc = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
            var md = new Md { DiscardOutput = true, McdBiosOverride = McdBios.BuiltIn };
            md.LoadDisc(disc, "BRTEST.iso");
            var cd = md.Mcd!;
            Array.Clear(cd.BackupRam);
            SegaTail.CopyTo(cd.BackupRam.AsSpan(0x1FC0));
            var (returned, carry, _) = CallBuram(md, 6);
            Check(returned && !carry && System.Text.Encoding.ASCII.GetString(cd.BackupRam, 0x1FC0, 16) == "BEAMRACER-BRAM01"
                && cd.BackupRam.AsSpan(0, 0x1FC0).IndexOfAnyExcept((byte)0) < 0,
                "BRMFORMAT formats Sega's empty layout under the built-in BIOS (nothing else in the RAM)");
            md.CloseDiscs();
        }
        return failed;
    }

    /// <summary>The layouts a Sega CD save can be in (<see cref="MegaCd.LayoutOf"/>), and the host's rule for keeping a save when a write
    /// changes its layout (<see cref="NesCore.Sync.SaveLayoutGuard"/>): a copy as that layout's .bak (one per layout), none for a new
    /// file or a write in the same layout.</summary>
    static int SaveLayouts(string dir, bool verbose)
    {
        int failed = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        }
        byte[] Beam(byte mark)
        {
            var b = new byte[0x2000];
            "BEAMRACER-BRAM01"u8.CopyTo(b.AsSpan(0x1FC0));
            b[5] = mark;
            return b;
        }
        byte[] Sega(byte mark)
        {
            var b = new byte[0x2000];
            SegaTail.CopyTo(b.AsSpan(0x1FC0));
            b[5] = mark;
            return b;
        }
        Check(MegaCd.LayoutOf(new byte[0x2000]) == MegaCd.BramLayout.Blank, "a zero RAM is blank");
        Check(MegaCd.LayoutOf(Beam(1)) == MegaCd.BramLayout.BeamRacer, "BeamRacer's signature in block 127 is BeamRacer's layout");
        Check(MegaCd.LayoutOf(Sega(1)) == MegaCd.BramLayout.Sega, "Sega's empty tail is Sega's layout, with or without a save");
        Check(MegaCd.LayoutOf(new byte[0x1000]) == MegaCd.BramLayout.Other && MegaCd.LayoutOf([1]) == MegaCd.BramLayout.Other,
            "a short file is neither layout");
        var odd = new byte[0x2000];
        odd[7] = 1;
        Check(MegaCd.LayoutOf(odd) == MegaCd.BramLayout.Other, "data with no layout's signature is another layout");

        // one backup per layout: a save in layout B that replaces A keeps A's copy as <save>.<A>.bak; the change back to A
        // keeps B's copy as <save>.<B>.bak and leaves A's copy alone (A -> B -> A must not replace the only copy of A)
        string path = Path.Combine(dir, "layouts.sav"), beamBak = path + ".beamracer.bak", segaBak = path + ".sega.bak";
        foreach (var f in new[] { path, beamBak, segaBak }) File.Delete(f);
        var guard = MegaCd.NewLayoutGuard();
        int L(byte[] b) => (int)MegaCd.LayoutOf(b);
        // a file that is missing fails its check (it does not end the run)
        static bool Same(string p, byte[] want) => File.Exists(p) && File.ReadAllBytes(p).AsSpan().SequenceEqual(want);
        Check(guard.BackupPath(path, L(Beam(1))) == beamBak && guard.BackupPath(path, L(Sega(1))) == segaBak,
            "a layout's backup is named for the layout: <save>.beamracer.bak, <save>.sega.bak");
        guard.Write(path, Beam(1), L(Beam(1)));
        Check(!File.Exists(beamBak) && !File.Exists(segaBak), "a new save keeps no copy");
        guard.Write(path, Beam(2), L(Beam(2)));
        Check(!File.Exists(beamBak) && !File.Exists(segaBak) && Same(path, Beam(2)), "a write in the same layout keeps no copy");
        guard.Write(path, Sega(3), L(Sega(3)));
        Check(Same(beamBak, Beam(2)) && !File.Exists(segaBak) && Same(path, Sega(3)),
            "a write in another layout keeps the file it replaces as that layout's .bak");
        guard.Write(path, Beam(5), L(Beam(5)));
        Check(Same(segaBak, Sega(3)) && Same(path, Beam(5)), "a change back keeps the file of the layout it leaves as that layout's .bak");
        Check(Same(beamBak, Beam(2)), "A -> B -> A: the first copy of layout A is still there after the change back (the only copy of it)");
        guard.Write(path, Sega(6), L(Sega(6)));
        Check(Same(beamBak, Beam(5)) && Same(segaBak, Sega(3)),
            "B -> A -> B: layout B's copy is replaced by the newer B file; layout A's copy is untouched by the other layout");
        guard.Write(path, Sega(7), L(Sega(7)));
        Check(Same(segaBak, Sega(3)), "a write in the same layout keeps the copies of the other layouts");
        guard.Write(path, Beam(8), L(Beam(8)));
        Check(Same(segaBak, Sega(7)) && Same(beamBak, Beam(5)),
            "the copy is of the layout the file on disk has (read at the write), the other layout's copy is kept");
        foreach (var f in new[] { path, beamBak, segaBak }) File.Delete(f);
        return failed;
    }

    /// <summary>Calls a _BURAM function as a game does: the sub CPU's entry at 5F16h with d0 = the function, run until the RTS
    /// returns to a parking loop in program RAM. Returns whether it returned, the carry and d0.</summary>
    static (bool returned, bool carry, uint d0) CallBuram(Md md, uint fn)
    {
        var cd = md.Mcd!;
        // the sub CPU runs nothing until its program has booted: let the test program finish first (it leaves the RAM as it is)
        for (int f = 0; f < 900 && cd.Read16(0xFF8020) != 0x600D; f++) md.RunFrame();
        const uint park = 0x7FE00, stack = 0x7FF00;
        cd.ProgramRam[park] = 0x60; cd.ProgramRam[park + 1] = 0xFE;                             // bra *
        cd.ProgramRam[stack] = 0x00; cd.ProgramRam[stack + 1] = 0x07;                           // the return address,
        cd.ProgramRam[stack + 2] = 0xFE; cd.ProgramRam[stack + 3] = 0x00;                       // a long word: 7FE00h
        var cpu = cd.Sub;
        cpu.D[0] = fn; cpu.A[0] = 0; cpu.A[1] = 0; cpu.A[7] = stack;
        cpu.SetSR(0x2700); cpu.PC = 0x5F16; cpu.Refill(); cpu.Stopped = false;
        for (int f = 0; f < 5 && cpu.PC != park; f++) md.RunFrame();
        return (cpu.PC == park, (cpu.SR & 1) != 0, cpu.D[0]);
    }

    /// <summary>Sega's empty layout (the last 64 bytes of the internal RAM as Sega's BIOS formats it; the same bytes as
    /// MegaCd's SegaBramEmpty, written out here).</summary>
    static readonly byte[] SegaTail =
    [
        0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x00, 0x00, 0x00, 0x00, 0x40,
        0x00, 0x7D, 0x00, 0x7D, 0x00, 0x7D, 0x00, 0x7D, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        .. "SEGA_CD_ROM"u8.ToArray(), 0x00, 0x01, 0x00, 0x00, 0x00,
        .. "RAM_CARTRIDGE___"u8.ToArray(),
    ];
    /// <summary>What the built-in BIOS does after a boot, each check removable on its own: the Z80 runs and grants its bus when
    /// a game asks (Lunar: Eternal Blue, MegaCd.Hle.cs StartZ80); in 1M mode a RET shows DMNA 1 at once and DMNA 0 once the sub
    /// CPU has run on (Time Gal, MegaCd.cs WriteMemoryMode / SwapClocks); the boot ROM's routines at 340h, 35Ch and 368h, called
    /// as a game's IP calls them, leave the RAM and the registers docs/cleanroom/SEGACD.md (Boot ROM routines) describes.</summary>
    static int BootRoutines(string dir, bool verbose)
    {
        int failed = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        }
        using var disc = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
        var md = new Md { DiscardOutput = true, McdBiosOverride = McdBios.BuiltIn };
        md.LoadDisc(disc, "BRTEST.iso");
        var cd = md.Mcd!;
        for (int f = 0; f < 900 && cd.Read16(0xFF8020) != 0x600D; f++) md.RunFrame();
        Check(cd.Read16(0xFF8020) == 0x600D, "the test program finished before the BIOS checks");

        // the Z80: running after the boot, its bus granted when the 68000 requests it (A11100h bit 8 reads 0)
        md.Write16(0xA11100, 0x0100);
        Check((md.Read16(0xA11100) & 0x0100) == 0, "the built-in BIOS starts the Z80: its bus is granted when a game requests it");
        md.Write16(0xA11100, 0);

        // 1M mode: the sub CPU's RET (FF8003h, 1M and RET) shows DMNA 1 at once and 0 once the sub CPU has run on
        cd.Write16(0xFF8002, 0x0005);
        Check((md.Read16(0xA12002) & 2) != 0, "1M mode: DMNA reads 1 right after the sub CPU writes RET");
        md.RunFrame();
        Check((md.Read16(0xA12002) & 2) == 0, "1M mode: DMNA reads 0 a little later, after the swap");

        // the boot ROM's routines, called as a game's IP calls them (a return to a parking loop at FFFC00h, SR 2700h)
        const uint park = 0xFFFC00, stack = 0xFFFB00;
        md.Write16(park, 0x60FE); // bra *
        md.Write16(stack, 0x00FF); md.Write16(stack + 2, 0xFC00); // the return address
        uint Call(uint addr, uint d0, uint d1, uint a1, int frames = 5)
        {
            var cpu = md.Cpu;
            cpu.D[0] = d0; cpu.D[1] = d1; cpu.A[1] = a1; cpu.A[7] = stack;
            cpu.SetSR(0x2700); cpu.PC = addr; cpu.Refill();
            for (int f = 0; f < frames && cpu.PC != park; f++) md.RunFrame();
            return cpu.PC == park ? 1u : 0u;
        }
        uint Long(uint a) => (uint)(md.Read16(a) << 16 | md.Read16(a + 2));
        for (uint a = 0xFFFDDE; a <= 0xFFFDF0; a += 2) md.Write16(a, 0xAAAA);
        md.Write16(0xFFFD08, 0x0000); md.Write16(0xFFFD0A, 0x0000);
        // 340h: nine words from FFFDDEh are cleared (A6 ends after them)
        uint returned = Call(0x340, 0x1234, 0x5678, 0);
        bool cleared = true;
        for (uint a = 0xFFFDDE; a <= 0xFFFDEE; a += 2) cleared &= md.Read16(a) == 0;
        Check(returned == 1 && cleared && md.Read16(0xFFFDF0) == 0xAAAA, "boot ROM 340h clears FFFDDE-FFFDEF (nine words, FFFDF0 kept)");
        Check((md.Cpu.A[6] & 0xFFFFFF) == 0xFFFDF0, $"boot ROM 340h leaves A6 at FFFDF0h ({md.Cpu.A[6]:X8})");
        // 35Ch: D0 to FFFDE4h and D1 to FFFDE6h (words)
        returned = Call(0x35C, 0x1234, 0x5678, 0);
        Check(returned == 1 && md.Read16(0xFFFDE4) == 0x1234 && md.Read16(0xFFFDE6) == 0x5678,
            $"boot ROM 35Ch stores D0 at FFFDE4h and D1 at FFFDE6h ({md.Read16(0xFFFDE4):X4} {md.Read16(0xFFFDE6):X4})");
        // 368h: A1 (a long) to FFFD08h, the V interrupt's vector
        returned = Call(0x368, 0, 0, 0x00ABCDEF);
        Check(returned == 1 && Long(0xFFFD08) == 0x00ABCDEF, $"boot ROM 368h stores A1 at FFFD08h ({Long(0xFFFD08):X8})");
        // an entry not known returns at once (its line-A opcode is answered and the RTS follows)
        returned = Call(0x344, 0, 0, 0, 1);
        Check(returned == 1, "an unknown boot ROM entry (344h) returns at once");
        md.CloseDiscs();
        return failed;
    }

    /// <summary>The .iso of the same data track boots the same way.</summary>
    static int IsoBoot(string dir, bool verbose)
    {
        using var disc = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
        var md = new Md { DiscardOutput = true, McdBiosOverride = McdBios.BuiltIn };
        md.LoadDisc(disc, "BRTEST.iso");
        for (int f = 0; f < 900 && md.Mcd!.Read16(0xFF8020) != 0x600D; f++) md.RunFrame();
        // the iso has no audio track: the program still ends
        bool ok = md.Mcd!.Read16(0xFF8020) == 0x600D;
        if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} the .iso boots and runs the test");
        return ok ? 0 : 1;
    }

    /// <summary>Register-level checks: Word RAM modes and the cell image, the font generator, the timer interrupt, the CDD
    /// command nibbles' checksum.</summary>
    static int Units(bool verbose)
    {
        int failed = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        }
        var md = new Md { DiscardOutput = true, McdBiosOverride = McdBios.BuiltIn };
        var dir = Path.Combine(Path.GetTempPath(), "brsegacd-u-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            SegaCdTestDisc.WriteDisc(dir);
            using var disc = CdImage.Open(Path.Combine(dir, "BRTEST.iso"));
            md.LoadDisc(disc, "BRTEST.iso");
            var cd = md.Mcd!;
            // 1M mode: the sub CPU writes its bank's dot image; the main CPU sees the other bank, then the swap shows it
            cd.Write8(0xFF8003, 0x04);   // 1M, RET 0: bank 0 main, bank 1 sub
            cd.Write8(0x080000, 0x05); cd.Write8(0x080001, 0x0A);
            Check(cd.Read16(0x0C0000) >> 8 == 0x5A, $"1M dot image packs two pixels a byte ({cd.Read16(0x0C0000):X4})");
            md.Write16(0x200000, 0x1234);
            Check(cd.Read16(0x0C0000) >> 8 == 0x5A, "the main CPU's bank is the other one");
            cd.Write8(0xFF8003, 0x05);   // RET 1: banks swap
            Check(md.Read16(0x200000) >> 8 == 0x5A && cd.Read16(0x0C0000) == 0x1234, "RET swaps the banks");
            // priority mode overwrite: a 0 pixel does not write
            cd.Write8(0xFF8003, 0x15);
            cd.Write8(0x080000, 0x00);
            Check(cd.Read8(0x080000) == 0x01, $"overwrite mode keeps the pixel under a 0 ({cd.Read8(0x080000):X2})");
            // the cell image: bitmap byte (line 9, column byte 5) is at cell (column 1, row 1), byte (1*4 + 1)
            cd.Write8(0xFF8003, 0x04); // RET 0: bank 0 is the main CPU's
            md.Write8(0x200000 + 9 * 256 + 5, 0x77);
            uint cellAddr = 0x220000 + (uint)((1 * 32 + 1) * 32 + 1 * 4 + 1);
            Check(md.Read8(cellAddr) == 0x77, $"the cell image view ({md.Read8(cellAddr):X2})");
            // 1M DMNA: the main CPU's write of 0 asks for a swap (reads 1 until the sub CPU writes RET); a write of 1 asks for
            // nothing (The Terminator and Time Gal under Sega's BIOS; docs/cleanroom/SEGACD.md)
            for (int f = 0; f < 2; f++) md.RunFrame();
            md.Write8(0xA12003, 0x04);
            for (int f = 0; f < 2; f++) md.RunFrame();
            Check((md.Read8(0xA12003) & 2) != 0 && (cd.Read8(0xFF8003) & 2) != 0, "1M: DMNA = 0 written by the main CPU reads 1 until RET");
            cd.Write8(0xFF8003, 0x05);
            md.RunFrame();
            Check((md.Read8(0xA12003) & 2) == 0, "1M: the sub CPU's RET ends the swap (DMNA 0)");
            md.Write8(0xA12003, 0x07);
            md.RunFrame();
            Check((md.Read8(0xA12003) & 2) == 0, "1M: DMNA = 1 written by the main CPU asks for nothing");
            cd.Write8(0xFF8003, 0x04);
            // the font generator
            cd.Write16(0xFF804C, 0x0021);
            cd.Write16(0xFF804E, 0xA000);
            Check(cd.Read16(0xFF8050) == 0x2121, $"font data ({cd.Read16(0xFF8050):X4})");
            // the CDD nibbles: a bad checksum is ignored, a good stop command stops the drive
            for (int f = 0; f < 200; f++) md.RunFrame();
            cd.Write16(0xFF8036, 0x0004); // HOCK
            byte[] cmd = [0x4, 0, 0, 0, 0, 2, 0, 0, 0];
            int sum = 0;
            foreach (byte b in cmd) sum += b;
            for (int i = 0; i < 9; i += 2) cd.Write16((uint)(0xFF8042 + i), (ushort)(cmd[i] << 8 | (i + 1 < 9 ? cmd[i + 1] : ~sum & 0xF)));
            Check(cd.DriveState == CddState.Seeking, $"the CDD seek command (state {cd.DriveState})");
            for (int f = 0; f < 10; f++) md.RunFrame();
            Check(cd.Read16(0xFF8038) >> 8 == 0x4 || cd.Read16(0xFF8038) >> 8 == 0x2, $"the status nibbles report the pause ({cd.Read16(0xFF8038):X4})");

            // what Sega's BIOS showed (docs/cleanroom/SEGACD.md, "The CDD under Sega's BIOS")
            string Status()
            {
                var n = new char[10];
                for (int i = 0; i < 10; i += 2)
                {
                    ushort w = cd.Read16((uint)(0xFF8038 + i));
                    n[i] = "0123456789ABCDEF"[w >> 8 & 15]; n[i + 1] = "0123456789ABCDEF"[w & 15];
                }
                return new string(n);
            }
            void Command(params byte[] nib)
            {
                var c = new byte[9];
                nib.CopyTo(c, 0);
                int s = 0;
                foreach (byte b in c) s += b;
                for (int i = 0; i < 9; i += 2) cd.Write16((uint)(0xFF8042 + i), (ushort)(c[i] << 8 | (i + 1 < 9 ? c[i + 1] : ~s & 0xF)));
            }
            Check((cd.Read16(0xFF8036) & 0x100) != 0, $"D/M reads 1 (ROM data) while the drive pauses ({cd.Read16(0xFF8036):X4})");
            // RES0: writing 0 resets the periphery; RES0 reads 0 for about 100 ms, then 1
            Check((cd.Read16(0xFF8000) & 1) == 1, "RES0 reads 1 when the periphery is running");
            cd.Write16(0xFF8036, 0x0000); // HOCK off: Sega's BIOS turns it on after the reset
            cd.Write8(0xFF8001, 0x00);
            Check((cd.Read16(0xFF8000) & 1) == 0, "RES0 reads 0 right after a periphery reset");
            for (int f = 0; f < 4; f++) md.RunFrame();
            Check((cd.Read16(0xFF8000) & 1) == 0, "RES0 still reads 0 after 4 frames (about 67 ms)");
            for (int f = 0; f < 4; f++) md.RunFrame();
            Check((cd.Read16(0xFF8000) & 1) == 1, "RES0 reads 1 again after 8 frames (about 133 ms)");
            // the reset mechanism controller: stopped, its first status all zero (checksum F), the table of contents kept
            Check(cd.DriveState == CddState.Stopped && Status() == "000000000F", $"after a periphery reset the drive reports stop with zero position ({Status()})");
            Check((cd.Read16(0xFF8036) & 0x100) != 0, "D/M reads 1 (ROM data) while the drive is stopped");
            // once that stop has been reported (HOCK on) the drive reads the table of contents again: status 9, report F
            // (not ready), then 9 with the reports answered (what Sega's BIOS waits for before it reads the disc)
            cd.Write16(0xFF8036, 0x0004);
            for (int f = 0; f < 3; f++) md.RunFrame();
            Check(cd.DriveState == CddState.ReadingToc && Status() == "9F00000007", $"after the reset's stop the drive reads the table of contents ({cd.DriveState}, {Status()})");
            for (int f = 0; f < 20; f++) md.RunFrame();
            Check(cd.DriveState == CddState.TocReady, $"then it waits with the table of contents read ({cd.DriveState})");
            Command(0x2, 0, 0, 0x4);
            for (int f = 0; f < 2; f++) md.RunFrame();
            Check(Status().StartsWith("940101", StringComparison.Ordinal), $"the first / last track report after a reset ({Status()})");
            Command(0x2, 0, 0, 0x5, 0, 1);
            for (int f = 0; f < 2; f++) md.RunFrame();
            Check(Status() == "9500028016", $"track 1's start, 00:02:00 with the data flag in the frames' tens digit ({Status()})");
            Command(0x2, 0, 0, 0x0);
            for (int f = 0; f < 2; f++) md.RunFrame();
            Check(Status() == "9000000006", $"the absolute time stays zero until the head moves ({Status()})");
            // a seek may aim before the track (Sega's BIOS seeks to 00:01:70, 5 frames before LBA 0); seeking reports F
            Command(0x4, 0, 0, 0, 0, 1, 7, 0);
            for (int f = 0; f < 2; f++) md.RunFrame();
            Check(cd.DriveState == CddState.Seeking && Status() == "2F0000000E", $"seeking: status 2, report F ({cd.DriveState}, {Status()})");
            for (int f = 0; f < 150 && cd.DriveState != CddState.Paused; f++) md.RunFrame();
            for (int f = 0; f < 2; f++) md.RunFrame();
            Check(cd.DriveLba == -5 && Status() == "400001704F", $"paused at 00:01:70, track 1's pregap, data ({cd.DriveLba}, {Status()})");
            // the stop command: stop reported once (report F), then the table of contents is read again
            Command(0x1);
            for (int f = 0; f < 3; f++) md.RunFrame();
            Check(cd.DriveState == CddState.ReadingToc, $"after a stop the table of contents is read again ({cd.DriveState})");
            for (int f = 0; f < 20; f++) md.RunFrame();
            Check(cd.DriveState == CddState.TocReady, $"and the drive waits in status 9 ({cd.DriveState})");
            // pause after a stop (Sega's BIOS: MSCSTOP, then a read sends stop, then pause, and waits for status 4)
            Command(0x6);
            for (int f = 0; f < 2; f++) md.RunFrame();
            Check(cd.DriveState == CddState.Paused && Status()[0] == '4', $"pause after a stop pauses the drive ({cd.DriveState}, {Status()})");
            // a short seek takes about 9 frames (status 2), as Sega's BIOS saw on the reference core
            Command(0x4, 0, 0, 0, 0, 5);
            int seekFrames = 0;
            for (md.RunFrame(); cd.DriveState == CddState.Seeking && seekFrames < 100; seekFrames++) md.RunFrame();
            Check(seekFrames is >= 8 and <= 11, $"a short seek takes 8-11 frames ({seekFrames})");
            // the decoder keeps each block from its header at WA, PT = WA, WA on by 2352, both counting past 3FFFh (Sega's BIOS
            // on the reference core kept PTs 4980h, 52B0h ... after it set WA to 0)
            void CdcWrite(int reg, byte v) { cd.Write8(0xFF8005, (byte)reg); cd.Write8(0xFF8007, v); }
            int CdcRead(int reg) { cd.Write8(0xFF8005, (byte)reg); return cd.Read16(0xFF8006) & 0xFF; }
            CdcWrite(8, 0x00); CdcWrite(9, 0x3E); // WA = 3E00h
            CdcWrite(10, 0x84); // CTRL0: DECEN, WRRQ
            Command(0x3, 0, 0, 0, 0, 2, 0, 5);
            for (int f = 0; f < 40; f++) md.RunFrame();
            int pt = CdcRead(8) | CdcRead(9) << 8, wa = CdcRead(10) | CdcRead(11) << 8;
            Check(cd.DriveState == CddState.Playing && pt > 0x4000 && wa == pt + 2352,
                $"the decoder's PT and WA count past 3FFFh, WA 2352 past PT (PT {pt:X4}, WA {wa:X4})");
            int head = CdcRead(4) << 24 | CdcRead(5) << 16 | CdcRead(6) << 8 | CdcRead(7);
            CdcWrite(10, 0x00);
            // a host transfer of 4 bytes from DAC = PT to the sub CPU's host data register
            cd.Write8(0xFF8004, 3);
            CdcWrite(1, 0x02); // IFCTRL: DOUTEN
            CdcWrite(2, 3); CdcWrite(3, 0); CdcWrite(4, (byte)pt); CdcWrite(5, (byte)(pt >> 8)); CdcWrite(6, 0); // DBC, DAC, DTTRG
            int got = cd.Read16(0xFF8008) << 16 | cd.Read16(0xFF8008);
            Check(got == head, $"the block at PT starts with the header ({got:X8}, HEAD {head:X8})");
            // a bad status checksum is not what the drive sends: the nibble is NOT (sum of the first nine)
            Command(0x4, 0, 0, 0, 0, 2);
            for (int f = 0; f < 150 && cd.DriveState != CddState.Paused; f++) md.RunFrame();
            for (int f = 0; f < 2; f++) md.RunFrame();
            string st = Status();
            int stSum = 0;
            for (int i = 0; i < 9; i++) stSum += Convert.ToInt32(st[i..(i + 1)], 16);
            Check(st[0] == '4' && Convert.ToInt32(st[9..], 16) == (~stSum & 0xF), $"the pause after a seek, with the checksum NOT sum ({st})");
            // play asked for during a table-of-contents read starts once the read ends (JVC X'Eye manual: "Reading TOC -> PLAY")
            Command(0xD);
            for (int f = 0; f < 5; f++) md.RunFrame();
            Command(0xC);
            for (int f = 0; f < 2; f++) md.RunFrame();
            Check(cd.DriveState == CddState.ReadingToc, $"closing the tray reads the table of contents ({cd.DriveState})");
            Command(0x7);
            for (int f = 0; f < 150 && cd.DriveState is CddState.ReadingToc or CddState.Seeking; f++) md.RunFrame();
            Check(cd.DriveState == CddState.Playing, $"play during the table-of-contents read plays when it ends ({cd.DriveState})");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return failed;
    }
}
