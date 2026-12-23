using MdCore;
using NesEmu;

// The desktop host's battery saves end to end (run from segacdtest, under its work folder): an EmulatorHost on a headless platform
// with Settings.TestDir set to a folder of its own (never the user's saves). A Sega CD save in Sega's layout is replaced by an
// import in BeamRacer's layout: the file it replaces is kept as <save>.sega.bak. A change back keeps the other layout's copy. A
// backup that cannot be written (here: locked) stops that write, the save stays as it was, the write is tried again, and the
// first failure is reported once through the notice. A cartridge that is not a Sega CD keeps no backup.
static class SegaCdHostTest
{
    public static int Run(string dir, bool verbose)
    {
        int failed = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        }

        // the staging the hosts use under their emulation lock: the latest data per path is written, a failed write is kept
        // (not written again until a newer one is staged), and the first failure of a run is reported once
        string staged = Path.Combine(dir, "staged");
        if (Directory.Exists(staged)) Directory.Delete(staged, recursive: true);
        Directory.CreateDirectory(staged);
        var stagedNotes = new List<string>();
        var stage = new NesCore.Sync.StagedSaves(stagedNotes.Add);
        string one = Path.Combine(staged, "one.sav"), two = Path.Combine(staged, "two.sav");
        stage.Stage(one, [1]);
        stage.Stage(one, [2, 2]);
        stage.Flush();
        Check(File.ReadAllBytes(one).AsSpan().SequenceEqual(new byte[] { 2, 2 }) && !stage.Pending,
            "staging twice before a flush writes the latest data only");
        Directory.CreateDirectory(two);                  // a folder where the file goes: the write fails
        stage.Stage(two, [3]);
        stage.Flush();
        Check(stage.Pending && stagedNotes.Count == 1, $"a failed write is kept and reported ({stagedNotes.Count} notices)");
        Directory.Delete(two);
        stage.Stage(two, [4]);                           // newer data replaces the failed one, and is due at once
        stage.Flush();
        Check(!stage.Pending && File.ReadAllBytes(two).AsSpan().SequenceEqual(new byte[] { 4 }) && stagedNotes.Count == 1,
            "newer data staged after a failure is written at once, and the failure stays reported only once");

        // a read sees what is staged before it is written: a load that follows a save in the same lock reads the save
        stage.Stage(one, [7, 7, 7]);
        bool readStaged = stage.Read(one) is { } before && before.AsSpan().SequenceEqual(new byte[] { 7, 7, 7 }) && File.ReadAllBytes(one).Length == 2;
        stage.Flush();
        stage.Stage(one, null);                           // a pending delete reads as no file, before the file goes
        bool readDeleted = stage.Read(one) is null && File.Exists(one);
        stage.Flush();
        Check(readStaged && readDeleted && !File.Exists(one) && stage.Read(one) is null && !stage.Pending,
            "a read returns the staged data (and a pending delete as no file) until the write is done, then the file");

        string root = Path.Combine(dir, "hostsaves");
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        string? oldTestDir = Settings.TestDir;
        try
        {
            Settings.TestDir = root;
            string roms = Path.Combine(root, "roms");
            Directory.CreateDirectory(roms);
            string disc = Path.Combine(root, "disc");
            Directory.CreateDirectory(disc);
            SegaCdTestDisc.WriteDisc(disc);
            string iso = Path.Combine(roms, "BRTEST.iso");
            File.Copy(Path.Combine(disc, "BRTEST.iso"), iso);
            Directory.Delete(disc, recursive: true);

            string saves = Settings.SaveDir;
            Directory.CreateDirectory(saves);
            string sav = Path.Combine(saves, "BRTEST.sav"), segaBak = sav + ".sega.bak", beamBak = sav + ".beamracer.bak";
            byte[] sega = Layout(beam: false, 0x51), beam1 = Layout(beam: true, 0x11), sega2 = Layout(beam: false, 0x52);
            byte[] beam4 = Layout(beam: true, 0x14), sega5 = Layout(beam: false, 0x55), sega6 = Layout(beam: false, 0x56);
            File.WriteAllBytes(sav, sega); // a save the BIOS formatted in Sega's layout

            var notes = new List<string>();
            var host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            host.Notice += notes.Add;
            host.LoadRom(iso);
            Check(host.HasBattery && host.BatterySize == 0x2000 && Path.GetFileName(host.BatteryFile) == "BRTEST.sav",
                $"the disc loads with its battery RAM ({host.BatterySize} bytes, {host.BatteryFile})");

            // Sega's layout replaced by BeamRacer's: the old file is kept as the Sega layout's backup
            host.ImportBattery(beam1);
            Check(File.Exists(segaBak) && File.ReadAllBytes(segaBak).AsSpan().SequenceEqual(sega),
                "importing a BeamRacer-layout save keeps the Sega-layout file it replaces as <save>.sega.bak (equal to the old file)");
            Check(MegaCd.LayoutOf(File.ReadAllBytes(sav)) == MegaCd.BramLayout.BeamRacer && !File.Exists(beamBak),
                "the save is now in BeamRacer's layout, and no BeamRacer-layout backup was needed");

            // back to Sega's layout: the BeamRacer copy is kept, the Sega copy stays
            host.ImportBattery(sega2);
            Check(File.ReadAllBytes(beamBak).AsSpan().SequenceEqual(beam1) && File.ReadAllBytes(segaBak).AsSpan().SequenceEqual(sega),
                "the change back to Sega's layout keeps BeamRacer's copy as <save>.beamracer.bak and Sega's copy stays");

            // a backup that cannot be written: the write stops, the save stays, the notice comes once, the retry writes it
            host.ImportBattery(beam4); // Sega -> BeamRacer: the Sega file is copied (not locked)
            using (var locked = new FileStream(beamBak, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                host.ImportBattery(sega5); // BeamRacer -> Sega: the BeamRacer file is copied to the locked backup
                host.ImportBattery(sega6); // the same again: no second notice
                Check(MegaCd.LayoutOf(File.ReadAllBytes(sav)) == MegaCd.BramLayout.BeamRacer && File.ReadAllBytes(sav).AsSpan().SequenceEqual(beam4),
                    "a locked backup stops the write: the save on disk is still the one before it");
            }
            int reports = notes.Count(n => n.StartsWith("Could not write BRTEST.sav", StringComparison.Ordinal));
            Check(reports == 1, $"a locked backup is reported once, not on every retry ({reports} notices)");
            host.GetBatteryBytes(); // the flush: the lock is gone, the write is tried again and goes through
            Check(MegaCd.LayoutOf(File.ReadAllBytes(sav)) == MegaCd.BramLayout.Sega && File.ReadAllBytes(beamBak).AsSpan().SequenceEqual(beam4),
                "the write is retried once the backup can be written: the latest save is on disk, and the BeamRacer copy holds the file it replaced");

            // a cartridge that is not a Sega CD keeps no backup
            string nes = Path.Combine(roms, "BatteryTest.nes");
            var image = new byte[16 + 0x4000];
            image[0] = 0x4E; image[1] = 0x45; image[2] = 0x53; image[3] = 0x1A; image[4] = 1; image[6] = 0x02; // one PRG bank, battery
            File.WriteAllBytes(nes, image);
            host.LoadRom(nes);
            Check(host.HasBattery && host.BatterySize > 0, "a battery cartridge (NES) loads");
            host.ImportBattery(new byte[host.BatterySize]);
            Check(File.Exists(Path.Combine(saves, "BatteryTest.sav")) && Directory.GetFiles(saves, "BatteryTest.*.bak").Length == 0,
                "a cartridge that is not a Sega CD writes its save and keeps no backup");
        }
        finally
        {
            Settings.TestDir = oldTestDir;
        }
        return failed;
    }

    /// <summary>An 8 KB backup RAM in BeamRacer's layout (its signature in block 127) or Sega's (the string the BIOS looks for in the
    /// last 16 bytes); <paramref name="mark"/> is a byte nothing else depends on, so two saves of one layout differ.</summary>
    static byte[] Layout(bool beam, byte mark)
    {
        var b = new byte[0x2000];
        if (beam) "BEAMRACER-BRAM01"u8.CopyTo(b.AsSpan(0x1FC0));
        else "RAM_CARTRIDGE___"u8.CopyTo(b.AsSpan(0x2000 - 16));
        b[5] = mark;
        return b;
    }
}
