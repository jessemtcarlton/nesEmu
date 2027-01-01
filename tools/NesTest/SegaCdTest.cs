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
            failed += BuiltInBackupRam(dir, verbose);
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
            Check(System.Text.Encoding.ASCII.GetString(cd.BackupRam, 0x1FC0, 16) == "BEAMRACER-BRAM02" && cd.BackupRam.AsSpan(0, 0x1FC0).IndexOfAnyExcept((byte)0) < 0,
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
            Check(returned && !carry && System.Text.Encoding.ASCII.GetString(cd.BackupRam, 0x1FC0, 16) == "BEAMRACER-BRAM02",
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
            Check(returned && !carry && System.Text.Encoding.ASCII.GetString(cd.BackupRam, 0x1FC0, 16) == "BEAMRACER-BRAM02"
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

    /// <summary>The built-in BIOS's _BURAM answers as Sega's BIOS gave them on Eye of the Beholder's calls (scdprobe --calls,
    /// docs/cleanroom/SEGACD.md "Backup RAM"): BRMINIT d0 = 2 (8 KB), d1 = 12 and SEGA_CD_ROM at a1; BRMSTAT 125 free blocks on an
    /// empty RAM; BRMSERCH of a missing file d0 = d1 = 0 with carry. BeamRacer's layout: a directory that takes one more block
    /// from the data for the ninth file and gives it back when the file goes, and a RAM in the first layout (BRAM01) converted
    /// with its file kept. Also two _CDBIOS answers matched to Sega's: CDBSTAT's lead-out time and CDBTOCREAD past the last
    /// track.</summary>
    static int BuiltInBackupRam(string dir, bool verbose)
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
        CallBuram(md, 1); // the test program runs to its end first
        var prg = cd.ProgramRam;
        const uint nameAt = 0x7F000, bufAt = 0x7E000, dispAt = 0x7FD00;
        (bool returned, bool carry, uint d0, uint d1) Call(uint fn, uint d1 = 0)
        {
            const uint park = 0x7FE00, stack = 0x7FF00;
            prg[park] = 0x60; prg[park + 1] = 0xFE;
            prg[stack] = 0x00; prg[stack + 1] = 0x07; prg[stack + 2] = 0xFE; prg[stack + 3] = 0x00;
            var cpu = cd.Sub;
            cpu.D[0] = fn; cpu.D[1] = d1; cpu.A[0] = nameAt; cpu.A[1] = fn is 0 or 1 ? dispAt : bufAt; cpu.A[7] = stack;
            cpu.SetSR(0x2700); cpu.PC = 0x5F16; cpu.Refill(); cpu.Stopped = false;
            for (int f = 0; f < 5 && cpu.PC != park; f++) md.RunFrame();
            return (cpu.PC == park, (cpu.SR & 1) != 0, cpu.D[0], cpu.D[1]);
        }
        void Name(string n, int blocks)
        {
            var b = System.Text.Encoding.ASCII.GetBytes(n.PadRight(11, '\0'));
            b.CopyTo(prg, (int)nameAt);
            prg[nameAt + 11] = 0; prg[nameAt + 12] = (byte)(blocks >> 8); prg[nameAt + 13] = (byte)blocks;
        }
        Array.Clear(cd.BackupRam);
        var fmt = Call(6);
        var init = Call(0);
        bool display = System.Text.Encoding.ASCII.GetString(prg, (int)dispAt, 12) == "SEGA_CD_ROM\0";
        Check(fmt.returned && !fmt.carry && init.returned && !init.carry && (init.d0 & 0xFFFF) == 2 && (init.d1 & 0xFFFF) == 12 && display,
            $"BRMINIT on a formatted RAM: d0 2, d1 12, SEGA_CD_ROM at a1 ({init.d0:X}, {init.d1:X}, display {(display ? "ok" : "other")})");
        var stat = Call(1);
        Check(stat.returned && !stat.carry && (stat.d0 & 0xFFFF) == 125 && (stat.d1 & 0xFFFF) == 0, $"BRMSTAT on an empty RAM: 125 blocks free, no file ({stat.d0 & 0xFFFF}, {stat.d1 & 0xFFFF})");
        Name("NOSUCHFILE", 0);
        var serch = Call(2, 0x1234);
        Check(serch.returned && serch.carry && serch.d0 == 0 && (serch.d1 & 0xFFFF) == 0, $"BRMSERCH of a missing file: d0 0, d1 0, carry ({serch.d0:X}, {serch.d1:X})");
        // nine files of 10 blocks: the ninth takes a third directory block
        for (int i = 0; i < 10 * 64; i++) prg[bufAt + i] = unchecked((byte)(i * 7 + 1));
        bool wrote = true;
        for (int k = 0; k < 8; k++) { Name($"FILE{k}", 10); wrote &= !Call(4).carry; }
        int free8 = (int)(Call(1).d0 & 0xFFFF);
        Name("FILE8", 10); wrote &= !Call(4).carry;
        int free9 = (int)(Call(1).d0 & 0xFFFF);
        Check(wrote && free8 == 125 - 80 && free9 == 125 - 90 - 1, $"the ninth file takes a directory block from the data (free {free8}, then {free9})");
        Name("FILE8", 0); bool del = !Call(5).carry;
        int freeDel = (int)(Call(1).d0 & 0xFFFF);
        Name("FILE3", 10); Array.Clear(prg, (int)bufAt, 640); bool read = !Call(3).carry && prg[bufAt + 5] == (byte)(5 * 7 + 1) && prg[bufAt + 639] == unchecked((byte)(639 * 7 + 1));
        Check(del && freeDel == 125 - 80 && read, $"deleting the ninth gives the block back ({freeDel}), the others read back");
        // the first layout, a fixed directory of 28 entries at block 120 and the data from block 0: converted at the first call
        Array.Clear(cd.BackupRam);
        var bram = cd.BackupRam;
        "BEAMRACER-BRAM01"u8.CopyTo(bram.AsSpan(0x1FC0));
        "OLDSAVE"u8.CopyTo(bram.AsSpan(120 * 64));
        bram[120 * 64 + 13] = 3; bram[120 * 64 + 15] = 2; // blocks 3-4
        for (int i = 0; i < 128; i++) bram[3 * 64 + i] = (byte)(0xA0 + i);
        Name("OLDSAVE", 2); Array.Clear(prg, (int)bufAt, 128);
        bool oldRead = !Call(3).carry && prg[bufAt] == 0xA0 && prg[bufAt + 127] == unchecked((byte)(0xA0 + 127));
        var oldStat = Call(1);
        Check(oldRead && System.Text.Encoding.ASCII.GetString(bram, 0x1FC0, 16) == "BEAMRACER-BRAM02" && (oldStat.d0 & 0xFFFF) == 123 && (oldStat.d1 & 0xFFFF) == 1,
            $"a RAM in the first layout is converted, its file kept (free {oldStat.d0 & 0xFFFF}, files {oldStat.d1 & 0xFFFF})");
        // CDBSTAT (_CDBIOS 81h): the status table's bytes 20-23 hold the lead-out's time in BCD and a zero, as under Sega's BIOS
        // (Ecco the Dolphin's table compared with Sega's, docs/cleanroom/SEGACD.md)
        var cpu2 = cd.Sub;
        prg[0x7FE00] = 0x60; prg[0x7FE01] = 0xFE;
        prg[0x7FF00] = 0x00; prg[0x7FF01] = 0x07; prg[0x7FF02] = 0xFE; prg[0x7FF03] = 0x00;
        cpu2.D[0] = 0x81; cpu2.A[7] = 0x7FF00; cpu2.SetSR(0x2700); cpu2.PC = 0x5F22; cpu2.Refill(); cpu2.Stopped = false;
        for (int f = 0; f < 5 && cpu2.PC != 0x7FE00; f++) md.RunFrame();
        var (lm, ls, lf) = Msf.FromLba(disc.LeadOut);
        uint table = cpu2.A[0], leadOut = (uint)(prg[table + 20] << 24 | prg[table + 21] << 16 | prg[table + 22] << 8 | prg[table + 23]);
        Check(cpu2.PC == 0x7FE00 && leadOut == (uint)(Msf.ToBcd(lm) << 24 | Msf.ToBcd(ls) << 16 | Msf.ToBcd(lf) << 8),
            $"CDBSTAT: the lead-out's time in BCD at the table's byte 20 ({leadOut:X8})");
        // CDBSTAT's time: about 1050 sub-CPU clocks, the rate The Terminator polls it at under Sega's BIOS (157 calls a frame
        // with its loop); the CPU stepped by hand from the call to its return
        cpu2.D[0] = 0x81; cpu2.A[7] = 0x7FF00; cpu2.SetSR(0x2700); cpu2.PC = 0x5F22; cpu2.Refill(); cpu2.Stopped = false;
        long clocks = 0;
        for (int n = 0; n < 50 && cpu2.PC != 0x7FE00; n++) clocks += cpu2.Step();
        Check(cpu2.PC == 0x7FE00 && clocks is >= 1000 and <= 1200, $"CDBSTAT takes about 1050 sub-CPU clocks ({clocks})");
        // CDBTOCREAD (83h) of the track after the last: the first track's start, track 0, carry clear, as Sega's BIOS answered
        // Ecco the Dolphin's track 17 of 16 (the game stops its walk through the tracks on it)
        cpu2.D[0] = 0x83; cpu2.D[1] = (uint)(disc.Tracks[^1].Number + 1); cpu2.A[7] = 0x7FF00;
        cpu2.SetSR(0x2700); cpu2.PC = 0x5F22; cpu2.Refill(); cpu2.Stopped = false;
        for (int f = 0; f < 5 && cpu2.PC != 0x7FE00; f++) md.RunFrame();
        var (fm, fs, ff) = Msf.FromLba(disc.Tracks[0].Start);
        uint first = (uint)(Msf.ToBcd(fm) << 24 | Msf.ToBcd(fs) << 16 | Msf.ToBcd(ff) << 8);
        Check(cpu2.PC == 0x7FE00 && cpu2.D[0] == first && (cpu2.D[1] & 0xFF) == 0 && (cpu2.SR & 1) == 0,
            $"CDBTOCREAD past the last track: the first track's start, track 0, carry clear (d0 {cpu2.D[0]:X8}, carry {cpu2.SR & 1})");
        // _CDBIOS answers fitted to games under Sega's BIOS (docs/cleanroom/SEGACD.md, "Learned from commercial discs")
        bool Bios(int fn, uint d1 = 0, uint a0 = 0x7F000)
        {
            cpu2.D[0] = (uint)fn; cpu2.D[1] = d1; cpu2.A[0] = a0; cpu2.A[7] = 0x7FF00;
            cpu2.SetSR(0x2700); cpu2.PC = 0x5F22; cpu2.Refill(); cpu2.Stopped = false;
            for (int f = 0; f < 5 && cpu2.PC != 0x7FE00; f++) md.RunFrame();
            return cpu2.PC == 0x7FE00;
        }
        void Frames(int n) { for (int f = 0; f < n; f++) md.RunFrame(); }
        // ROMPAUSEON with the drive stopped pauses it where the head is (Lunar: Eternal Blue waits for the pause after DRVINIT)
        Bios(0x02); Frames(3);
        bool stopped = cd.DriveState is CddState.Stopped or CddState.TocReady;
        Bios(0x08); Frames(120);
        Check(stopped && cd.DriveState == CddState.Paused, $"ROMPAUSEON with the drive stopped pauses it ({cd.DriveState})");
        // MSCSEEK1 seeks to the track and pauses; MSCPAUSEOFF then plays it (Robo Aleste and Wing Commander wait for the pause)
        var audio = disc.Tracks[^1];
        prg[0x7F000] = 0; prg[0x7F001] = (byte)audio.Number;
        Bios(0x19); Frames(150);
        bool seekPaused = cd.DriveState == CddState.Paused && cd.DriveLba == audio.Start;
        Bios(0x04); Frames(5);
        Check(seekPaused && cd.DriveState == CddState.Playing && disc.TrackAt(cd.DriveLba)?.Number == audio.Number,
            $"MSCSEEK1 pauses at the track's start, MSCPAUSEOFF plays it ({(seekPaused ? "paused" : "not paused")}, then {cd.DriveState})");
        // CDCREAD comes back with d1's low word 0, its high word kept, as Sega's BIOS answers (Lunar: Eternal Blue tests it)
        prg[0x7F000] = 0; prg[0x7F001] = 0; prg[0x7F002] = 0; prg[0x7F003] = 16;
        Bios(0x17); // ROMREAD from sector 16
        bool ready = false;
        for (int f = 0; f < 200 && !ready; f++) { Bios(0x8A); ready = (cpu2.SR & 1) == 0; }
        Bios(0x8B, 0x1234FFFF);
        Check(ready && (cpu2.SR & 1) == 0 && cpu2.D[1] == 0x12340000, $"CDCREAD clears d1's low word (d1 {cpu2.D[1]:X8}, carry {cpu2.SR & 1})");
        // CDCSTAT after a CDCREAD not acknowledged: ready only for a sector beyond that one (Flashback reads on with CDCREAD,
        // CDCTRN and CDCSTAT without CDCACK); the drive paused so no sector comes in between
        Bios(0x08); Frames(10); Bios(0x8D);
        int queued = cd.HleQueued;
        for (int n = 1; n < queued; n++) Bios(0x8B);
        Bios(0x8A);
        bool oneLeft = (cpu2.SR & 1) == 0;
        Bios(0x8B);
        bool lastRead = (cpu2.SR & 1) == 0;
        Bios(0x8A);
        bool noneLeft = (cpu2.SR & 1) != 0;
        Check(queued >= 2 && oneLeft && lastRead && noneLeft,
            $"CDCSTAT is ready for a sector beyond the one read and not acknowledged, and only then ({queued} queued: {(oneLeft ? "ready" : "not ready")} with one left, then {(noneLeft ? "not ready" : "ready")})");
        // CDCSTOP turns the sub CPU's level 5 off until the next read, as under Sega's BIOS (mask 34h to 14h)
        bool l5On = (cd.Read16(0xFF8032) & 0x20) != 0;
        Bios(0x89);
        Check(l5On && (cd.Read16(0xFF8032) & 0x20) == 0, $"CDCSTOP turns level 5 off (mask {cd.Read16(0xFF8032):X2}, on before: {l5On})");
        // 634h holds an RTE (Flashback's level 5 handler ends with a jump there)
        Check(prg[0x634] == 0x4E && prg[0x635] == 0x73, $"an RTE at 634h ({prg[0x634]:X2}{prg[0x635]:X2})");
        // the BIOS's start turns levels 2 and 4 on before it calls the game's init routine, as Sega's BIOS does (Dungeon Explorer's
        // init waits in _WAITVSYNC): the first instruction at the sub CPU's entry, stepped by hand
        cd.Write16(0xFF8032, 0);
        cpu2.SetSR(0x2700); cpu2.PC = 0x1000; cpu2.Refill(); cpu2.Stopped = false;
        cpu2.Step();
        Check((cd.Read16(0xFF8032) & 0x14) == 0x14, $"levels 2 and 4 are on before the game's init routine (mask {cd.Read16(0xFF8032):X2})");
        md.CloseDiscs();
        return failed;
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
    /// <summary>The boot ROM's VDP routines (scdprobe --romdiff and scdromcall on Sega's BIOS, docs/cleanroom/SEGACD.md "Boot ROM
    /// routines"): 2CCh and 2C4h (name table blocks), 2D4h and 2D0h (68000-to-VRAM DMA from Word RAM and work RAM), 2BCh (a VRAM
    /// fill), 2A0h (CRAM colour 0, VSRAM and VRAM cleared), 2A8h (VSRAM), 2B8h (zero words), 378h (command words), 2E4h and 2E8h
    /// (the palette buffer at FFFB80h and its upload to CRAM).</summary>
    static void BootVdpRoutines(Md md, MegaCd cd, Action<bool, string> Check)
    {
        const uint park = 0xFFFC00, stack = 0xFFFB00;
        var cpu = md.Cpu;
        bool Call(uint addr, uint d0, uint d1, uint d2, uint a1)
        {
            cpu.D[0] = d0; cpu.D[1] = d1; cpu.D[2] = d2; cpu.A[1] = a1; cpu.A[7] = stack;
            md.Write16(park, 0x60FE); md.Write16(stack, 0x00FF); md.Write16(stack + 2, 0xFC00);
            cpu.SetSR(0x2700); cpu.PC = addr; cpu.Refill();
            for (int f = 0; f < 10 && cpu.PC != park; f++) md.RunFrame();
            return cpu.PC == park;
        }
        var vram = md.Vdp.Vram;
        int V(int a) => vram[a] << 8 | vram[a + 1];
        // VDP command words: a VRAM write at an address
        static uint VramWrite(int a) => 0x40000000u | (uint)(a & 0x3FFF) << 16 | (uint)(a >> 14);
        uint buf = 0xFFF000;
        for (uint i = 0; i < 6; i++) md.Write16(buf + i * 2, (ushort)(0x1111 * (i + 1)));
        md.Write8(0xFFFDB7, 0x24); // register 1's copy: VINT on, display off
        // 2CCh: D2 + 1 rows of D1 + 1 words, rows 80h bytes apart, A1 kept, D0 past the last row
        Array.Clear(vram, 0xC000, 0x200);
        bool ok = Call(0x2CC, VramWrite(0xC000), 1, 2, buf);
        Check(ok && V(0xC000) == 0x1111 && V(0xC002) == 0x2222 && V(0xC080) == 0x3333 && V(0xC082) == 0x4444 && V(0xC100) == 0x5555
            && V(0xC102) == 0x6666 && V(0xC004) == 0 && (cpu.A[1] & 0xFFFFFF) == buf && cpu.D[0] == VramWrite(0xC000) + 3 * 0x800000,
            $"boot ROM 2CCh writes a block of name table words (rows {V(0xC000):X4} {V(0xC080):X4} {V(0xC100):X4}, D0 {cpu.D[0]:X8})");
        // 2C4h: the same with A1 left after the block
        Array.Clear(vram, 0xC000, 0x200);
        ok = Call(0x2C4, VramWrite(0xC000), 2, 1, buf);
        Check(ok && V(0xC000) == 0x1111 && V(0xC004) == 0x3333 && V(0xC080) == 0x4444 && V(0xC084) == 0x6666 && (cpu.A[1] & 0xFFFFFF) == buf + 12,
            $"boot ROM 2C4h writes a block and leaves A1 after it (A1 {cpu.A[1]:X8})");
        // 2D0h: a DMA of D2 words from work RAM D1 to the VRAM address of the command in D0
        Array.Clear(vram, 0x1100, 0x20);
        ok = Call(0x2D0, VramWrite(0x1100), buf, 4, 0);
        Check(ok && V(0x1100) == 0x1111 && V(0x1106) == 0x4444 && V(0x1108) == 0 && (md.Vdp.Regs[1] & 0x10) == 0 && md.Vdp.Regs[1] == 0x24,
            $"boot ROM 2D0h copies work RAM to VRAM by DMA and puts register 1 back ({V(0x1100):X4} {V(0x1106):X4}, reg 1 {md.Vdp.Regs[1]:X2})");
        // 2D4h: the same from Word RAM (2M, the main CPU's): its source is read a word late, so it adds 2, then writes the first
        // two words again through the data port
        cd.Write16(0xFF8002, 0x0001);
        for (uint i = 0; i < 6; i++) md.Write16(0x200100 + i * 2, (ushort)(0xA0A0 + i));
        Array.Clear(vram, 0x1200, 0x20);
        ok = Call(0x2D4, VramWrite(0x1200), 0x200100, 4, 0);
        Check(ok && V(0x1200) == 0xA0A0 && V(0x1202) == 0xA0A1 && V(0x1204) == 0xA0A2 && V(0x1206) == 0xA0A3 && V(0x1208) == 0
            && (cpu.A[6] & 0xFFFFFF) == 0xC00004 && md.Vdp.Regs[1] == 0x24,
            $"boot ROM 2D4h copies Word RAM to VRAM by DMA ({V(0x1200):X4} {V(0x1202):X4} {V(0x1204):X4} {V(0x1206):X4})");
        // 2BCh: a fill of D1 + 1 bytes with 0 from the VRAM address of the command in D0
        Array.Fill(vram, (byte)0xFF, 0x2000, 0x40);
        ok = Call(0x2BC, VramWrite(0x2000), 0x1F, 0, 0);
        bool zero = true;
        for (int i = 0x2000; i < 0x2020; i++) zero &= vram[i] == 0;
        Check(ok && zero && vram[0x2021] == 0xFF && md.Vdp.Regs[1] == 0x24 && md.Vdp.Regs[15] == 2,
            $"boot ROM 2BCh fills VRAM with 0 by DMA (2000h-201Fh {(zero ? "zero" : "not zero")}, 2021h {vram[0x2021]:X2})");
        // 2B8h: D1 + 1 zero words at the command's address
        Array.Fill(vram, (byte)0xFF, 0x3000, 0x10);
        ok = Call(0x2B8, VramWrite(0x3000), 3, 0, 0);
        Check(ok && V(0x3000) == 0 && V(0x3006) == 0 && V(0x3008) == 0xFFFF, $"boot ROM 2B8h writes D1 + 1 zero words ({V(0x3006):X4} {V(0x3008):X4})");
        // 2A8h: VSRAM cleared; 2A0h: CRAM colour 0, VSRAM and all of VRAM
        md.Vdp.Vsram[5] = 0x123;
        ok = Call(0x2A8, 0, 0, 0, 0);
        Check(ok && md.Vdp.Vsram[5] == 0 && cpu.D[0] == 0x40000010, $"boot ROM 2A8h clears VSRAM (D0 {cpu.D[0]:X8})");
        md.Vdp.Vsram[7] = 0x55; md.Vdp.Cram[0] = 0xE0; md.Vdp.Cram[1] = 0x0E; vram[0x8000] = 0x77; vram[0xFFFF] = 0x77;
        ok = Call(0x2A0, 0, 0, 0, 0);
        Check(ok && md.Vdp.Vsram[7] == 0 && md.Vdp.Cram[0] == 0 && md.Vdp.Cram[1] == 0x0E && vram[0x8000] == 0 && vram[0xFFFF] == 0 && V(0x1200) == 0
            && md.Vdp.Regs[1] == 0x24,
            $"boot ROM 2A0h clears colour 0, VSRAM and VRAM (CRAM 1 kept {md.Vdp.Cram[1]:X3}, VRAM 8000h {vram[0x8000]:X2}, reg 1 {md.Vdp.Regs[1]:X2})");
        // 378h: 0019h and D1's low word to the command words at FFFDE0h
        ok = Call(0x378, 0x12345600, 0xABCD1234, 0, 0);
        Check(ok && md.Read16(0xFFFDE0) == 0x0019 && md.Read16(0xFFFDE2) == 0x1234 && (cpu.D[0] & 0xFF) == 0xFF,
            $"boot ROM 378h stores 0019h and D1 at FFFDE0h ({md.Read16(0xFFFDE0):X4} {md.Read16(0xFFFDE2):X4})");
        // 2E4h: colours at A1 (a word: the first colour, the count - 1) to the buffer at FFFB80h, FFFE29h set; 2E8h uploads the
        // buffer to CRAM and clears FFFE29h, and with FFFE29h clear changes nothing
        md.Write16(buf, 0x0201); md.Write16(buf + 2, 0x0246); md.Write16(buf + 4, 0x0ACE);
        md.Write16(0xFFFB80, 0x0E00); md.Write8(0xFFFE29, 0);
        ok = Call(0x2E4, 0x40000000, 0, 0, buf);
        Check(ok && md.Read16(0xFFFB84) == 0x0246 && md.Read16(0xFFFB86) == 0x0ACE && md.Read8(0xFFFE29) == 1 && (cpu.A[1] & 0xFFFFFF) == buf + 6
            && cpu.D[0] == 0xFFFF,
            $"boot ROM 2E4h copies colours to the palette buffer and marks it (FFFB84h {md.Read16(0xFFFB84):X4}, flag {md.Read8(0xFFFE29)}, A1 {cpu.A[1]:X8})");
        md.Vdp.Cram[2] = 0; md.Vdp.Cram[3] = 0;
        ok = Call(0x2E8, 0, 0, 0, 0);
        Check(ok && md.Vdp.Cram[0] == 0xE00 && md.Vdp.Cram[2] == 0x246 && md.Vdp.Cram[3] == 0xACE && md.Read8(0xFFFE29) == 0 && md.Vdp.Regs[1] == 0x24,
            $"boot ROM 2E8h uploads the palette buffer to CRAM and clears the mark (CRAM 0 {md.Vdp.Cram[0]:X3}, 2 {md.Vdp.Cram[2]:X3}, 3 {md.Vdp.Cram[3]:X3})");
        md.Vdp.Cram[2] = 0x111;
        ok = Call(0x2E8, 0, 0, 0, 0);
        Check(ok && md.Vdp.Cram[2] == 0x111, "boot ROM 2E8h with the buffer not marked leaves CRAM alone");
    }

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
        // the state the IP starts in, as Sega's BIOS leaves it (scdprobe --mapat on its IP entry): Word RAM 1M with RET 1 and
        // program RAM protected below 5400h (WP 2Ah), the VDP register copy at FFFDB4h with register 1's display on, and work RAM
        // FF0000h-FF7FFFh holding the disc from 200h, past the IP area the header names (here the SP's first bytes at FF0E00h)
        string ipState = "";
        bool copyOk = false, ip32k = false;
        var user = SegaCdTestDisc.UserData();
        cd.BootTrace = () =>
        {
            ipState = cd.WordRamState;
            copyOk = md.Read16(0xFFFDB6) == 0x8164 && md.Read16(0xFFFDB4) == 0x8004 && md.Read16(0xFFFDB4 + 12 * 2) == 0x8C81;
            ip32k = true;
            for (int i = 0x0E00; i < 0x0E40; i++) ip32k &= md.Read8(0xFF0000 + (uint)i) == user[0x200 + i];
            ip32k &= md.Read8(0xFF7FFF) == user[0x81FF];
        };
        for (int f = 0; f < 900 && cd.Read16(0xFF8020) != 0x600D; f++) md.RunFrame();
        cd.BootTrace = null;
        Check(cd.Read16(0xFF8020) == 0x600D, "the test program finished before the BIOS checks");
        Check(ipState == "WP 2A 1M DMNA 0 RET 1", $"the IP starts with Word RAM 1M, RET 1 and WP 2Ah ({ipState})");
        Check(copyOk, "the IP starts with the VDP register copy at FFFDB4h, register 1 with the display on (8164h)");
        Check(ip32k, "the IP starts with FF0000h-FF7FFFh loaded from the disc's 200h-81FFh");

        // the Z80: running after the boot, its bus granted when the 68000 requests it (A11100h bit 8 reads 0)
        md.Write16(0xA11100, 0x0100);
        Check((md.Read16(0xA11100) & 0x0100) == 0, "the built-in BIOS starts the Z80: its bus is granted when a game requests it");
        md.Write16(0xA11100, 0);

        // 2M mode: the main CPU's DMNA gives Word RAM to the sub CPU after a short switch: RET 1 DMNA 0 right after the write, then
        // RET 0 DMNA 1 (Silpheed's sub CPU writes RET and reads the register a few clocks after its main CPU's DMNA)
        cd.Write16(0xFF8002, 0x0001);
        md.Write8(0xA12003, 0x02);
        int right = cd.Read16(0xFF8002) & 3;
        md.RunFrame();
        int later = cd.Read16(0xFF8002) & 3;
        Check(right == 1 && later == 2, $"2M mode: DMNA reads 0 and RET 1 right after the main CPU's DMNA, then DMNA 1 RET 0 ({right}, {later})");
        cd.Write16(0xFF8002, 0x0001);

        // 1M mode: the sub CPU's RET (FF8003h, 1M and RET) shows DMNA 1 at once and 0 once the sub CPU has run on
        cd.Write16(0xFF8002, 0x0005);
        Check((md.Read16(0xA12002) & 2) != 0, "1M mode: DMNA reads 1 right after the sub CPU writes RET");
        md.RunFrame();
        Check((md.Read16(0xA12002) & 2) == 0, "1M mode: DMNA reads 0 a little later, after the swap");
        // the main CPU's DMNA written in 1M mode, then the sub CPU's switch to 2M with RET 0: Word RAM goes to the sub CPU (Rise of
        // the Dragon's sub CPU waits for it)
        md.Write8(0xA12003, 0x02);
        cd.Write16(0xFF8002, 0x0000);
        md.RunFrame();
        int handed = cd.Read16(0xFF8002) & 3;
        Check(handed == 2, $"the main CPU's DMNA in 1M mode, then 2M with RET 0: Word RAM to the sub CPU (DMNA 1 RET 0; read {handed})");
        cd.Write16(0xFF8002, 0x0001);
        md.Write8(0xA12003, 0x00);
        md.RunFrame();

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
        returned = Call(0x34C, 0, 0, 0, 1);
        Check(returned == 1, "an unknown boot ROM entry (34Ch) returns at once");

        // 350h and 358h: D0 and D1 to the command words at FFFDE0h / FFFDE2h and FFFDECh / FFFDEEh
        returned = Call(0x350, 0x1357, 0x2468, 0) & Call(0x358, 0x9ABC, 0xDEF0, 0);
        Check(returned == 1 && Long(0xFFFDE0) == 0x13572468 && Long(0xFFFDEC) == 0x9ABCDEF0,
            $"boot ROM 350h and 358h store D0 and D1 at FFFDE0h and FFFDECh ({Long(0xFFFDE0):X8} {Long(0xFFFDEC):X8})");
        // 2B0h: register words from A1 to the VDP while bit 15 is set, registers 0-18 also into the copy at FFFDB4h (two bytes
        // a register); A1 left at the word that ends the list, D1 the last word; 2ACh the same from its own table
        uint table = 0xFFF000;
        ushort[] list = [0x8212, 0x8D1D, 0x9301, 0x0000];
        for (uint i = 0; i < list.Length; i++) md.Write16(table + i * 2, list[i]);
        md.Write16(0xFFFDB4 + 19 * 2, 0xAAAA);
        returned = Call(0x2B0, 0, 0, table);
        Check(returned == 1 && md.Vdp.Regs[2] == 0x12 && md.Vdp.Regs[13] == 0x1D && md.Vdp.Regs[19] == 0x01 && md.Read16(0xFFFDB4 + 13 * 2) == 0x8D1D
            && md.Read16(0xFFFDB4 + 2 * 2) == 0x8212 && md.Read16(0xFFFDB4 + 19 * 2) == 0xAAAA && (md.Cpu.A[1] & 0xFFFFFF) == table + 6
            && (md.Cpu.D[1] & 0xFFFF) == 0x9301 && md.Cpu.D[0] == 0,
            $"boot ROM 2B0h writes the register list at A1 to the VDP and its copy up to a word without bit 15 (reg 2 {md.Vdp.Regs[2]:X2}, reg 13 {md.Vdp.Regs[13]:X2}, A1 {md.Cpu.A[1]:X8}, D1 {md.Cpu.D[1]:X8})");
        returned = Call(0x2AC, 0, 0, 0);
        Check(returned == 1 && md.Vdp.Regs[1] == 0x24 && md.Vdp.Regs[2] == 0x30 && md.Vdp.Regs[12] == 0x81 && md.Read16(0xFFFDB4 + 5 * 2) == 0x855C,
            $"boot ROM 2ACh loads the VDP registers Sega's BIOS leaves (reg 1 {md.Vdp.Regs[1]:X2}, reg 2 {md.Vdp.Regs[2]:X2}, reg 12 {md.Vdp.Regs[12]:X2})");
        // 2D8h and 2DCh: the display on and off (VDP register 1 bit 6, and its copy)
        returned = Call(0x2D8, 0, 0, 0);
        bool on = (md.Vdp.Regs[1] & 0x40) != 0 && md.Read8(0xFFFDB7) == 0x64;
        returned &= Call(0x2DC, 0, 0, 0);
        Check(returned == 1 && on && md.Vdp.Regs[1] == 0x24 && md.Read8(0xFFFDB7) == 0x24, $"boot ROM 2D8h and 2DCh turn the display on and off (reg 1 {md.Vdp.Regs[1]:X2})");
        // 298h: the pads into FFFE20h-FFFE23h, held and newly pressed (Start A C B Right Left Down Up)
        md.Write16(0xFFFE20, 0); md.Write16(0xFFFE22, 0);
        md.SetButtons(0, Md.ButtonC | Md.ButtonUp);
        returned = Call(0x298, 0, 0, 0);
        int first = md.Read16(0xFFFE20);
        md.SetButtons(0, Md.ButtonC | Md.ButtonStart | Md.ButtonA);
        returned &= Call(0x298, 0, 0, 0);
        int second = md.Read16(0xFFFE20);
        md.SetButtons(0, 0);
        Check(returned == 1 && first == 0x2121 && second == 0xE0C0 && md.Read16(0xFFFE22) == 0 && (md.Cpu.A[5] & 0xFFFFFF) == 0xFFFE24,
            $"boot ROM 298h reads the pads: held and newly pressed ({first:X4}, then {second:X4})");
        // 308h waits for the next vertical blank
        // (a caller in work RAM waits for line 40h, calls it and reads the V counter right after it returns:
        // cmpi.b #$40,$C00008; bne *-8; jsr $308.w; move.w $C00008,$FFF100; rts)
        ushort[] caller = [0x0C39, 0x0040, 0x00C0, 0x0008, 0x66F6, 0x4EB8, 0x0308, 0x33F9, 0x00C0, 0x0008, 0x00FF, 0xF100, 0x4E75];
        for (uint i = 0; i < caller.Length; i++) md.Write16(0xFFF200 + i * 2, caller[i]);
        md.Write16(0xFFF100, 0);
        returned = Call(0xFFF200, 0, 0, 0, 3);
        int vAtReturn = md.Read16(0xFFF100) >> 8;
        Check(returned == 1 && vAtReturn >= 0xE0, $"boot ROM 308h returns in the vertical blank (V counter {vAtReturn:X2})");
        BootVdpRoutines(md, cd, Check);
        // FFFDAEh, the main CPU's backup RAM call: no RAM cartridge (carry set, D0 = D1 = 0)
        returned = Call(0xFFFDAE, 0, 0x1234, 0xFFF300);
        Check(returned == 1 && (md.Cpu.SR & 1) == 1 && md.Cpu.D[0] == 0 && md.Cpu.D[1] == 0,
            $"FFFDAEh (backup RAM, cartridge) answers no RAM: carry {md.Cpu.SR & 1}, D0 {md.Cpu.D[0]:X}, D1 {md.Cpu.D[1]:X}");
        // the security block's region: BeamRacer's test disc has no Sega security block, so its header's region stands
        Check(MegaCd.SecurityRegion(disc) == null, "a disc without the US security block keeps its header's region");
        // 360h and 344h raise the sub CPU's level 2 (seen as a write of A12000h with bit 8); 344h also sets the main flag's bits
        // 0 and 1 and, when the sub CPU's flag has bit 0, trades the command and status words with FFFDDEh-FFFDFFh
        int level2 = 0;
        cd.IoTrace = (a, v, w) => { if (w && a == 0xA12000 && (v & 0x0100) != 0) level2++; };
        returned = Call(0x360, 0, 0, 0);
        Check(returned == 1 && level2 == 1, $"boot ROM 360h raises the sub CPU's level 2 ({level2} times)");
        md.Write8(0xA1200E, 0);
        cd.Write8(0xFF800F, 0);
        for (uint i = 0; i < 8; i++) { md.Write16(0xFFFDE0 + i * 2, (ushort)(0x1110 + i)); md.Write16(0xA12010 + i * 2, 0); }
        level2 = 0;
        returned = Call(0x344, 0, 0, 0);
        Check(returned == 1 && level2 == 1 && md.Read8(0xA1200E) == 3 && md.Read16(0xA12010) == 0 && md.Read16(0xFFFDE0) == 0x1110,
            $"boot ROM 344h with the sub flag clear: level 2 and main flag 3, no words traded (flag {md.Read8(0xA1200E):X2}, A12010h {md.Read16(0xA12010):X4})");
        md.Write8(0xA1200E, 0);
        cd.Write8(0xFF800F, 0x11);
        for (uint i = 0; i < 8; i++) cd.Write16(0xFF8020 + i * 2, (ushort)(0x2220 + i));
        level2 = 0;
        returned = Call(0x344, 0, 0, 0);
        bool traded = true;
        for (uint i = 0; i < 8; i++)
            traded &= md.Read16(0xA12010 + i * 2) == 0x1110 + i && md.Read16(0xFFFDE0 + i * 2) == 0 && md.Read16(0xFFFDF0 + i * 2) == 0x2220 + i;
        Check(returned == 1 && level2 == 1 && traded && md.Read16(0xFFFDDE) == 0x0111 && md.Read8(0xA1200E) == 3,
            $"boot ROM 344h with sub flag bit 0: flags to FFFDDEh ({md.Read16(0xFFFDDE):X4}), commands out and cleared, status in, level 2 ({level2})");
        cd.IoTrace = null;

        // CDCREAD twice without CDCACK: the second call gives the next sector (Demolition Man passes over the sectors the
        // decoder reads before the one it asked for this way). The sub CPU runs ROMREADN of sectors 16-19, then CDCSTAT /
        // CDCREAD until a header comes, twice, and stores both headers at 70110h and 70114h.
        ushort[] subProgram =
        [
            0x41F9, 0x0007, 0x0100, // lea $70100,a0
            0x303C, 0x0020, 0x4EB8, 0x5F22, // ROMREADN
            0x303C, 0x008A, 0x4EB8, 0x5F22, 0x65F6, // CDCSTAT, bcs back
            0x303C, 0x008B, 0x4EB8, 0x5F22, 0x65EC, // CDCREAD, bcs back to CDCSTAT
            0x23C0, 0x0007, 0x0110, // move.l d0,$70110
            0x303C, 0x008A, 0x4EB8, 0x5F22, 0x65F6,
            0x303C, 0x008B, 0x4EB8, 0x5F22, 0x65EC,
            0x23C0, 0x0007, 0x0114, // move.l d0,$70114
            0x60FE, // bra *
        ];
        var prg = cd.ProgramRam;
        for (int i = 0; i < subProgram.Length; i++) { prg[0x70000 + i * 2] = (byte)(subProgram[i] >> 8); prg[0x70001 + i * 2] = (byte)subProgram[i]; }
        byte[] readParams = [0, 0, 0, 16, 0, 0, 0, 4];
        readParams.CopyTo(prg, 0x70100);
        Array.Clear(prg, 0x70110, 8);
        // the level 5 entry of the jump table (5F8Eh) to a counter, as Mortal Kombat puts its own handler there: a read turns the
        // decoder's interrupt and level 5 on
        ushort[] level5 = [0x5279, 0x0007, 0x0120, 0x4E73]; // addq.w #1,$70120; rte
        for (int i = 0; i < level5.Length; i++) { prg[0x70200 + i * 2] = (byte)(level5[i] >> 8); prg[0x70201 + i * 2] = (byte)level5[i]; }
        byte[] jmp = [0x4E, 0xF9, 0x00, 0x07, 0x02, 0x00];
        jmp.CopyTo(prg, 0x5F8E);
        prg[0x70120] = prg[0x70121] = 0;
        var sub = cd.Sub;
        sub.SetSR(0x2400); sub.Stopped = false; sub.PC = 0x70000; sub.Refill();
        for (int f = 0; f < 120 && sub.PC != 0x70042; f++) md.RunFrame();
        uint SubLong(int a) => (uint)(prg[a] << 24 | prg[a + 1] << 16 | prg[a + 2] << 8 | prg[a + 3]);
        Check(sub.PC == 0x70042 && SubLong(0x70110) == 0x00021601 && SubLong(0x70114) == 0x00021701,
            $"CDCREAD again without CDCACK gives the next sector (headers {SubLong(0x70110):X8} {SubLong(0x70114):X8}, sub PC {sub.PC:X6})");
        int level5Count = prg[0x70120] << 8 | prg[0x70121];
        Check(level5Count > 0 && (cd.Read16(0xFF8032) & 0x20) != 0, $"a read turns on level 5: the game's handler ran {level5Count} times");

        // DRVINIT with the disc in: the table of contents is read again (Flink waits to see bios_status 2xxxh, then its end)
        // and CDBCHK right after it shows the request taken (carry clear, stored by SCS at 70140h)
        ushort[] drvInit = [0x41F9, 0x0007, 0x0130, 0x303C, 0x0010, 0x4EB8, 0x5F22, 0x303C, 0x0080, 0x4EB8, 0x5F22, 0x55F9, 0x0007, 0x0140,
            0x60FE];
        for (int i = 0; i < drvInit.Length; i++) { prg[0x70300 + i * 2] = (byte)(drvInit[i] >> 8); prg[0x70301 + i * 2] = (byte)drvInit[i]; }
        prg[0x70130] = 0;
        prg[0x70140] = 0xAA;
        sub.SetSR(0x2700); sub.Stopped = false; sub.PC = 0x70300; sub.Refill();
        for (int f = 0; f < 10 && sub.PC != 0x7031C; f++) md.RunFrame();
        var during = cd.DriveState;
        for (int f = 0; f < 60; f++) md.RunFrame();
        Check(sub.PC == 0x7031C && during == CddState.ReadingToc && cd.DriveState == CddState.TocReady,
            $"DRVINIT reads the table of contents again ({during}, then {cd.DriveState})");
        Check(prg[0x70140] == 0, $"CDBCHK during DRVINIT's table of contents read: the request taken (carry {(prg[0x70140] != 0 ? 1 : 0)})");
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
            // the communication flags: a sub-CPU byte write at FF800Eh (the main CPU's half, read only) sets the sub CPU's flag,
            // as Dragon's Lair's sub CPU does (the 68000 drives the byte on both halves of the bus); the main CPU's flag is kept
            md.Write8(0xA1200E, 0x04);
            cd.Write8(0xFF800F, 0x11);
            Check(md.Read8(0xA1200F) == 0x11 && md.Read8(0xA1200E) == 0x04, $"the sub CPU's flag written at FF800Fh ({md.Read16(0xA1200E):X4})");
            cd.Write8(0xFF800E, 0x0C);
            Check(md.Read8(0xA1200F) == 0x0C && md.Read8(0xA1200E) == 0x04, $"a sub-CPU byte write at FF800Eh sets the sub CPU's flag, not the main CPU's ({md.Read16(0xA1200E):X4})");
            cd.Write16(0xFF800E, 0x7733);
            Check(md.Read16(0xA1200E) == 0x0433, $"a sub-CPU word write sets only the sub CPU's flag ({md.Read16(0xA1200E):X4})");
            md.Write8(0xA1200E, 0x00); cd.Write8(0xFF800F, 0x00);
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
