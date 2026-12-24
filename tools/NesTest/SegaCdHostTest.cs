using MdCore;
using NesEmu;

// The desktop host's battery saves end to end (run from segacdtest, under its work folder): an EmulatorHost on a headless platform
// with Settings.TestDir set to a folder of its own (never the user's saves). A Sega CD save in Sega's layout is replaced by an
// import in BeamRacer's layout: the file it replaces is kept as <save>.sega.bak. A change back keeps the other layout's copy. A
// backup that cannot be written (here: locked) stops that write, the save stays as it was, the write is tried again, and the
// first failure is reported once through the notice. A load that follows a save not yet written reads it as staged, and the copy
// made for the write is of the file on disk. Close and Dispose write what is pending, whatever its retry time. A cartridge that
// is not a Sega CD keeps no backup.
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
        // (not written again until a newer one is staged), and the first failure of a file is reported once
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

        // a failed write waits for its retry interval, and Flush(all: true) writes it now (close, exit, game swap)
        string due = Path.Combine(staged, "due.sav");
        Directory.CreateDirectory(due);
        stage.Stage(due, [13]);
        stage.Flush();
        Check(stage.Pending, "a failed write waits for its retry interval");
        Directory.Delete(due);
        stage.Flush(all: true);
        Check(!stage.Pending && File.Exists(due) && File.ReadAllBytes(due).AsSpan().SequenceEqual(new byte[] { 13 }),
            "Flush(all: true) writes a failed save before its retry interval, once the obstacle is gone");

        // a discarded save is not written (its file was replaced from outside: an import)
        stage.Stage(two, [12]);
        stage.Discard(two);
        stage.Flush();
        Check(!stage.Pending && File.ReadAllBytes(two).AsSpan().SequenceEqual(new byte[] { 4 }),
            "a discarded save is not written: the file keeps what it had");

        // the notice is per file: another file's first failure is reported, and a file that keeps failing is not reported again
        string b1 = Path.Combine(staged, "b1.sav"), b2 = Path.Combine(staged, "b2.sav");
        Directory.CreateDirectory(b1);
        Directory.CreateDirectory(b2);
        int noticesBefore = stagedNotes.Count;
        stage.Stage(b1, [1]);
        stage.Flush(all: true);
        stage.Stage(b2, [1]);
        stage.Flush(all: true);
        stage.Stage(b1, [2]);                            // b1 still fails: no second notice for it
        stage.Flush(all: true);
        Check(stagedNotes.Count - noticesBefore == 2, $"each file's first failure is reported once ({stagedNotes.Count - noticesBefore} notices for two files)");
        Directory.Delete(b1);
        Directory.Delete(b2);
        stage.Flush(all: true);
        Check(!stage.Pending && File.ReadAllBytes(b1).AsSpan().SequenceEqual(new byte[] { 2 }) && File.ReadAllBytes(b2).AsSpan().SequenceEqual(new byte[] { 1 }),
            "both files are written once the obstacles are gone, the latest data for each");

        // a write that fails with something other than an I/O error is kept and reported too, and does not reach the host
        string odd = Path.Combine(staged, "odd.sav");
        int oddNotices = stagedNotes.Count;
        stage.Stage(odd, [14]);
        stage.BeforeWrite = _ =>
        {
            stage.BeforeWrite = null;
            throw new InvalidOperationException("test: not an I/O error");
        };
        stage.Flush(all: true);
        Check(stage.Pending && stagedNotes.Count == oddNotices + 1 && !File.Exists(odd),
            "a write that fails with another exception is kept and reported, and does not reach the host");
        stage.Flush(all: true);
        Check(!stage.Pending && File.ReadAllBytes(odd).AsSpan().SequenceEqual(new byte[] { 14 }), "the kept save is written by the next flush");

        // a newer save staged while an older one is being written is not overwritten by the older one's failure
        string race = Path.Combine(staged, "race.sav");
        stage.Stage(race, [8]);
        stage.BeforeWrite = p =>
        {
            stage.BeforeWrite = null;
            stage.Stage(race, [9]);                       // the host stages newer data while the old write is in progress...
            throw new IOException("test: the write fails");   // ...and that write fails
        };
        stage.Flush(all: true);
        stage.Flush(all: true);
        Check(File.ReadAllBytes(race).AsSpan().SequenceEqual(new byte[] { 9 }) && !stage.Pending,
            "a newer save staged during a failing write is written, the older one is not written over it");

        string root = Path.Combine(dir, "hostsaves");
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        string? oldTestDir = Settings.TestDir;
        EmulatorHost? host = null;
        bool disposed = false;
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
            byte[] beam7 = Layout(beam: true, 0x17), sega8 = Layout(beam: false, 0x58);
            File.WriteAllBytes(sav, sega); // a save the BIOS formatted in Sega's layout

            var notes = new List<string>();
            host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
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

            // a load that follows a save not written yet reads the save as staged, and the copy the write makes is of the file
            // on disk (Sega's layout, here sega6), not of the layout the host last loaded
            byte[] onDisk = File.ReadAllBytes(sav);
            byte[]? ramAsStaged;
            using (var locked = new FileStream(segaBak, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                host.ImportBattery(beam7); // Sega -> BeamRacer: the copy of sega6 fails (locked): the save stays staged
                host.LoadRom(iso);         // the game is reopened in the same lock: it loads the staged save
                ramAsStaged = host.GetBatteryBytes();
            }
            Check(ramAsStaged is { } r && r.AsSpan().SequenceEqual(beam7),
                "a game reopened over a pending save loads the save as staged");
            host.GetBatteryBytes(); // the lock is gone: the write goes through, copying the Sega file it replaces
            Check(File.ReadAllBytes(segaBak).AsSpan().SequenceEqual(onDisk) && File.ReadAllBytes(sav).AsSpan().SequenceEqual(beam7),
                "the save written after a reopen keeps the Sega file on disk as <save>.sega.bak (not the layout the reopen read)");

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

            // Dispose writes what is pending, whatever its retry time: a Sega CD save that could not be backed up is on disk after it
            host.LoadRom(iso);
            using (var locked = new FileStream(beamBak, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                host.ImportBattery(sega8); // BeamRacer -> Sega: the copy of beam7 fails (locked): the save stays staged
            host.Dispose();
            disposed = true;
            Check(File.ReadAllBytes(sav).AsSpan().SequenceEqual(sega8) && File.ReadAllBytes(beamBak).AsSpan().SequenceEqual(beam7),
                "Dispose writes the pending save, and keeps the BeamRacer file it replaced as <save>.beamracer.bak");
        }
        finally
        {
            if (!disposed) host?.Dispose();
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
