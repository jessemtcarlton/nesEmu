using BeamRacer.Sdk;
using MdCore;
using NesCore.Media;
using NesCore.Systems;
using NesCore.NetplayContent;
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
        Check(Same(one, new byte[] { 2, 2 }) && !stage.Pending,
            "staging twice before a flush writes the latest data only");
        Directory.CreateDirectory(two);                  // a folder where the file goes: the write fails
        stage.Stage(two, [3]);
        stage.Flush();
        Check(stage.Pending && stagedNotes.Count == 1, $"a failed write is kept and reported ({stagedNotes.Count} notices)");
        Directory.Delete(two);
        stage.Stage(two, [4]);                           // newer data replaces the failed one, and is due at once
        stage.Flush();
        Check(!stage.Pending && Same(two, new byte[] { 4 }) && stagedNotes.Count == 1,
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
        Check(!stage.Pending && File.Exists(due) && Same(due, new byte[] { 13 }),
            "Flush(all: true) writes a failed save before its retry interval, once the obstacle is gone");

        // a discarded save is not written (its file was replaced from outside: an import)
        stage.Stage(two, [12]);
        stage.Discard(two);
        stage.Flush();
        Check(!stage.Pending && Same(two, new byte[] { 4 }),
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
        Check(!stage.Pending && Same(b1, new byte[] { 2 }) && Same(b2, new byte[] { 1 }),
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
        Check(!stage.Pending && Same(odd, new byte[] { 14 }), "the kept save is written by the next flush");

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
        Check(Same(race, new byte[] { 9 }) && !stage.Pending,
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
            Check(File.Exists(segaBak) && Same(segaBak, sega),
                "importing a BeamRacer-layout save keeps the Sega-layout file it replaces as <save>.sega.bak (equal to the old file)");
            Check(MegaCd.LayoutOf(File.ReadAllBytes(sav)) == MegaCd.BramLayout.BeamRacer && !File.Exists(beamBak),
                "the save is now in BeamRacer's layout, and no BeamRacer-layout backup was needed");

            // back to Sega's layout: the BeamRacer copy is kept, the Sega copy stays
            host.ImportBattery(sega2);
            Check(Same(beamBak, beam1) && Same(segaBak, sega),
                "the change back to Sega's layout keeps BeamRacer's copy as <save>.beamracer.bak and Sega's copy stays");

            // a backup that cannot be written: the write stops, the save stays, the notice comes once, the retry writes it
            host.ImportBattery(beam4); // Sega -> BeamRacer: the Sega file is copied (not locked)
            using (var locked = new FileStream(beamBak, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                host.ImportBattery(sega5); // BeamRacer -> Sega: the BeamRacer file is copied to the locked backup
                host.ImportBattery(sega6); // the same again: no second notice
                Check(MegaCd.LayoutOf(File.ReadAllBytes(sav)) == MegaCd.BramLayout.BeamRacer && Same(sav, beam4),
                    "a locked backup stops the write: the save on disk is still the one before it");
            }
            int reports = notes.Count(n => n.StartsWith("Could not write BRTEST.sav", StringComparison.Ordinal));
            Check(reports == 1, $"a locked backup is reported once, not on every retry ({reports} notices)");
            host.GetBatteryBytes(); // the flush: the lock is gone, the write is tried again and goes through
            Check(MegaCd.LayoutOf(File.ReadAllBytes(sav)) == MegaCd.BramLayout.Sega && Same(beamBak, beam4),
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
            Check(Same(segaBak, onDisk) && Same(sav, beam7),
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
            Check(Same(sav, sega8) && Same(beamBak, beam7),
                "Dispose writes the pending save, and keeps the BeamRacer file it replaced as <save>.beamracer.bak");
        }
        finally
        {
            if (!disposed) host?.Dispose();
            Settings.TestDir = oldTestDir;
        }
        failed += DiskReopen(dir, verbose);
        failed += OtherDiskReopen(dir, verbose);
        failed += PluginSaveFault(dir, verbose);
        return failed;
    }

    /// <summary>The same reopen for the other disk machines, each on its own check: an Atari 8-bit .atr, an MSX .dsk and an FM Towns
    /// .xdf. A change to the disk is written, the same file is opened again without closing, and the change is there. Removing the lock
    /// before the overlay read in one installer fails that machine's check only.</summary>
    static int OtherDiskReopen(string dir, bool verbose)
    {
        int failed = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        }
        string root = Path.Combine(dir, "otherreopen");
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        string roms = Path.Combine(root, "roms");
        Directory.CreateDirectory(roms);
        var atr = new byte[16 + 720 * 128]; // an empty single-density .atr: the header (0x0296 magic, paragraphs, sector size), no sectors written
        atr[0] = 0x96; atr[1] = 0x02;
        int para = 720 * 128 / 16;
        atr[2] = (byte)para; atr[3] = (byte)(para >> 8); atr[4] = 128;
        string atrPath = Path.Combine(roms, "BLANK8.atr");
        string dskPath = Path.Combine(roms, "BLANKM.dsk");
        string xdfPath = Path.Combine(roms, "BLANKT.xdf");
        File.WriteAllBytes(atrPath, atr);
        File.WriteAllBytes(dskPath, new byte[737280]);   // an empty 720 KB MSX disk
        File.WriteAllBytes(xdfPath, new byte[1261568]);  // an empty 2HD FM Towns floppy (raw)
        string? oldTestDir = Settings.TestDir;
        EmulatorHost? host = null;
        try
        {
            Settings.TestDir = root;
            Directory.CreateDirectory(Settings.SaveDir);
            host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            // FM Towns needs its original ROMs to load: empty ones of the right sizes stand in (the game is not run)
            host.TownsRomsFor = () => new FmTownsCore.TownsRoms(new byte[FmTownsCore.TownsRoms.SystemSize], new byte[FmTownsCore.TownsRoms.DosSize],
                new byte[FmTownsCore.TownsRoms.FontSize]);
            const int at = 0x400;
            var machines = new (string Name, string Path, Func<EmulatorHost, MediaImage?> Image)[]
            {
                ("Atari 8-bit", atrPath, h => ((IMediaCore?)h.A8)?.Media?.Set.Images[0]),
                ("MSX", dskPath, h => ((IMediaCore?)h.Msx)?.Media?.Set.Images[0]),
                ("FM Towns", xdfPath, h => ((IMediaCore?)h.Towns)?.Media?.Set.Images[0]),
            };
            foreach (var m in machines)
            {
                host.LoadRom(m.Path);
                var img = m.Image(host);
                Check(img != null && img.Length > at, $"{m.Name}: the disk loads with its media");
                if (img == null) continue;
                img.Write(at, 0x5A);
                host.LoadRom(m.Path); // the same file again, no close
                var again = m.Image(host);
                Check(again != null && again.Data[at] == 0x5A, $"{m.Name}: a disk reopened without closing the game has the running game's change");
            }
            host.Dispose();
            host = null;
        }
        finally
        {
            host?.Dispose();
            Settings.TestDir = oldTestDir;
        }
        return failed;
    }

    /// <summary>A plugin platform whose save RAM throws (a plugin fault) stops its game when the save is written on close: the fault
    /// reaches neither the caller nor the emulation thread, the game is stopped and the host reports it.</summary>
    static int PluginSaveFault(string dir, bool verbose)
    {
        int failed = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        }
        string root = Path.Combine(dir, "pluginsave");
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        Directory.CreateDirectory(root);
        string game = Path.Combine(root, "faulty.savefault");
        File.WriteAllBytes(game, "#!save"u8.ToArray());
        string? oldTestDir = Settings.TestDir;
        EmulatorHost? host = null;
        bool disposed = false;
        try
        {
            Settings.TestDir = root;
            Platforms.Register(new SaveFaultPlatform(), new PluginInfo("SaveFault", "1.0", "segacdtest"), "test");
            host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            var errors = new List<string>();
            var underLock = new List<string>(); // the notices are raised outside EmuLock: a handler that finds the lock held is a failure
            host.Error += m => { errors.Add(m); if (System.Threading.Monitor.IsEntered(host.EmuLock)) underLock.Add(m); };
            host.LoadRom(game);
            Check(host.HasBattery && host.IsLoaded, "the plugin game loads with a save RAM");

            // the periodic save check: the fault stops the game and its notice is raised; nothing is thrown out of the tick
            SaveFaultCore.FailSave = true;
            string? tickThrown = null;
            try { host.BatteryTick(); }
            catch (PluginFaultException e) { tickThrown = e.Message; }
            Check(tickThrown == null && !host.IsLoaded && errors.Exists(m => m.Contains("was stopped", StringComparison.Ordinal)),
                $"the periodic save check stops a game whose save RAM fails, without throwing ({tickThrown ?? "no exception"})");
            errors.Clear();

            // the save read for a game whose save RAM fails: no bytes, and the game is stopped
            SaveFaultCore.FailSave = false;
            host.LoadRom(game);
            SaveFaultCore.FailSave = true;
            string? bytesThrown = null;
            byte[]? bytes = null;
            try { bytes = host.GetBatteryBytes(); }
            catch (PluginFaultException e) { bytesThrown = e.Message; }
            Check(bytesThrown == null && bytes == null && !host.IsLoaded && errors.Exists(m => m.Contains("was stopped", StringComparison.Ordinal)),
                $"GetBatteryBytes of a game whose save RAM fails gives no bytes and stops the game ({bytesThrown ?? "no exception"})");
            errors.Clear();

            // a save file that cannot be written: no bytes, and the game is stopped (the export's own fault, not the save RAM's)
            SaveFaultCore.FailSave = false;
            host.LoadRom(game);
            SaveFaultCore.FailExport = true;
            string? exportThrown = null;
            byte[]? exported = null;
            try { exported = host.GetBatteryBytes(); }
            catch (PluginFaultException e) { exportThrown = e.Message; }
            Check(exportThrown == null && exported == null && !host.IsLoaded && errors.Exists(m => m.Contains("was stopped", StringComparison.Ordinal)),
                $"GetBatteryBytes of a game whose save file cannot be written gives no bytes and stops the game ({exportThrown ?? "no exception"})");
            SaveFaultCore.FailExport = false;
            errors.Clear();

            // importing into a game whose save RAM fails: the import throws the plugin's fault (not "no battery save"), the game is
            // stopped, and the notice is raised by that call
            SaveFaultCore.FailSave = false;
            host.LoadRom(game);
            SaveFaultCore.FailSave = true;
            string? importThrown = null;
            try { host.ImportBattery(new byte[16]); }
            catch (Exception e) { importThrown = e.Message; }
            Check(importThrown != null && !importThrown.Contains("no battery save", StringComparison.OrdinalIgnoreCase) && !host.IsLoaded
                && errors.Exists(m => m.Contains("was stopped", StringComparison.Ordinal)),
                $"importing a save into a game whose save RAM fails throws the fault, stops the game and raises its notice ({importThrown ?? "no exception"})");
            errors.Clear();

            // the plugin's reset fails during the import: the fault is caught where the import is, the game stops, and the call throws it
            SaveFaultCore.FailSave = false;
            host.LoadRom(game);
            SaveFaultCore.FailReset = true;
            string? resetThrown = null;
            try { host.ImportBattery(new byte[16]); }
            catch (Exception e) { resetThrown = e.Message; }
            SaveFaultCore.FailReset = false;
            Check(resetThrown != null && !host.IsLoaded && errors.Exists(m => m.Contains("was stopped", StringComparison.Ordinal)),
                $"an import whose reset fails stops the game and throws the fault ({resetThrown ?? "no exception"})");
            errors.Clear();

            // a load that fails after the running game's save RAM failed: the load throws, and that call still raises the notice
            SaveFaultCore.FailSave = false;
            host.LoadRom(game);
            SaveFaultCore.FailSave = true;
            string tiny = Path.Combine(root, "tiny.gba");
            File.WriteAllBytes(tiny, new byte[16]);
            string? loadThrown = null;
            try { host.LoadRom(tiny); }
            catch (Exception e) { loadThrown = e.Message; }
            Check(loadThrown != null && !host.IsLoaded && errors.Exists(m => m.Contains("was stopped", StringComparison.Ordinal)),
                $"a load that throws after the running game's save RAM failed raises the notice ({loadThrown ?? "no exception"})");
            errors.Clear();

            // a netplay game that fails to load after the running game's save RAM failed: the load throws, and that call raises the notice
            SaveFaultCore.FailSave = false;
            host.LoadRom(game);
            SaveFaultCore.FailSave = true;
            string? netThrown = null;
            try { host.LoadNetplayGame(new NetplayGameLoad { Offer = new NetplayGameOffer { System = ConsoleSystem.GameBoyAdvance, FileName = "tiny.gba" }, Image = new byte[16], Received = true }, null); }
            catch (Exception e) { netThrown = e.Message; }
            Check(netThrown != null && !host.IsLoaded && errors.Exists(m => m.Contains("was stopped", StringComparison.Ordinal)),
                $"a netplay load that throws after the running game's save RAM failed raises the notice ({netThrown ?? "no exception"})");
            errors.Clear();

            // an import whose save file cannot be written: the import throws the fault, its message ending with the stop
            SaveFaultCore.FailSave = false;
            host.LoadRom(game);
            SaveFaultCore.FailExport = true;
            string? stopMessage = null;
            try { host.ImportBattery(new byte[16]); }
            catch (Exception e) { stopMessage = e.Message; }
            SaveFaultCore.FailExport = false;
            Check(stopMessage != null && stopMessage.EndsWith("The game was stopped.", StringComparison.Ordinal),
                $"an import whose save file cannot be written throws a message ending with the stop ({stopMessage ?? "no exception"})");
            errors.Clear();

            // a settings change that fails stops the game without throwing (the notice is raised after the lock, see underLock below)
            SaveFaultCore.FailSave = false;
            host.LoadRom(game);
            SaveFaultCore.FailSettings = true;
            string? settingsThrown = null;
            try { host.ApplyPluginSettings(Platforms.Find("test.savefault")!); }
            catch (Exception e) { settingsThrown = e.Message; }
            SaveFaultCore.FailSettings = false;
            Check(settingsThrown == null && !host.IsLoaded && errors.Exists(m => m.Contains("was stopped", StringComparison.Ordinal)),
                $"a settings change whose plugin fails stops the game without throwing ({settingsThrown ?? "no exception"})");
            errors.Clear();

            // closing a game whose save RAM fails
            SaveFaultCore.FailSave = false;
            host.LoadRom(game);
            SaveFaultCore.FailSave = true;
            string? thrown = null;
            try { host.CloseGame(); }
            catch (PluginFaultException e) { thrown = e.Message; }
            Check(thrown == null, $"closing a game whose save RAM fails does not throw ({thrown ?? "no exception"})");
            Check(!host.IsLoaded && errors.Exists(m => m.Contains("was stopped", StringComparison.Ordinal) && m.Contains("save RAM", StringComparison.Ordinal)),
                $"the game is stopped with a message naming the failure ({string.Join(" | ", errors)})");
            Check(underLock.Count == 0, $"no notice is raised under EmuLock ({string.Join(" | ", underLock)})");
            host.Dispose();
            disposed = true;
        }
        finally
        {
            SaveFaultCore.FailSave = false;
            SaveFaultCore.FailExport = false;
            SaveFaultCore.FailReset = false;
            SaveFaultCore.FailSettings = false;
            if (!disposed) host?.Dispose();
            Settings.TestDir = oldTestDir;
            Platforms.ResetPlugins();
        }
        return failed;
    }

    sealed class SaveFaultPlatform : IPlatform
    {
        public PlatformInfo Info { get; } = new()
        {
            Id = "test.savefault", Name = "Save fault", Extensions = [".savefault"],
            Input = new InputLayoutSpec([new PortSpec("Pad", 0, 1, [new ButtonSpec("A", StandardButton.A)])]),
        };
        public ProbeResult Probe(ReadOnlySpan<byte> head, string fileName, long fileSize) => ProbeResult.No;
        public IPlatformCore CreateCore() => new SaveFaultCore();
    }

    /// <summary>A game with a 16-byte save RAM whose save RAM throws while <see cref="FailSave"/> is set (the plugin's own fault).</summary>
    sealed class SaveFaultCore : IPlatformCore
    {
        public static bool FailSave, FailExport, FailReset, FailSettings;
        readonly uint[] _video = new uint[64 * 64];
        readonly byte[] _ram = new byte[16];
        public void Load(LoadRequest request)
        {
            if (!request.Image.AsSpan().StartsWith("#!"u8)) throw new PlatformContentException("not a save fault game");
        }
        public double FrameRate => 60;
        public string RegionName => "";
        public int VideoWidth => 64;
        public int VideoHeight => 64;
        public uint[] VideoBuffer => _video;
        public int AudioSampleRate => 48000;
        public int AudioChannels => 1;
        public int ReadAudio(Span<float> dest) => 0;
        public void SetInput(ReadOnlySpan<byte> frame) { }
        public bool LagFrame => false;
        public void RunFrame() { }
        public void Reset() { if (FailReset) throw new InvalidOperationException("the reset failed (test)"); }
        public void SettingsChanged(ISettingsView settings) { if (FailSettings) throw new InvalidOperationException("the settings failed (test)"); }
        public void PowerOn() { }
        public int StateVersion => 1;
        public void SaveState(Stream output) => output.WriteByte(0);
        public void LoadState(ReadOnlySpan<byte> data, int version) { }
        public byte[]? SaveRam => FailSave ? throw new InvalidOperationException("the save RAM is lost (test)") : _ram;
        public byte[]? ExportSave() => FailExport ? throw new InvalidOperationException("the save file cannot be written (test)") : (byte[])_ram.Clone();
        public IReadOnlyList<MemoryRegion> Memory => [];
        public void Dispose() { }
    }

    /// <summary>Opening a Commodore disk game again, without closing the running one: the running game's disk changes are staged before
    /// the saved overlays are read, so the reopened disk has them (the staged write is not on the disk yet). With the overlay file locked
    /// by another program, the changes are still there; closing writes them, and opening after that reads them from the file.</summary>
    static int DiskReopen(string dir, bool verbose)
    {
        int failed = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        }
        string root = Path.Combine(dir, "diskreopen");
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        string roms = Path.Combine(root, "roms");
        Directory.CreateDirectory(roms);
        string disk = Path.Combine(roms, "BLANK.d64");
        File.WriteAllBytes(disk, new byte[174848]); // an empty 1541 image: the machine's own changes are the only data on it
        string? oldTestDir = Settings.TestDir;
        EmulatorHost? host = null;
        try
        {
            Settings.TestDir = root;
            Directory.CreateDirectory(Settings.SaveDir);
            const int at = 0x1234, at2 = 0x1235;
            byte Byte(int offset) => ((IMediaCore)host!.Cbm!).Media!.Set.Images[0].Data[offset];

            host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            host.LoadRom(disk);
            string ovl = MediaOverlay.PathFor(Path.Combine(Settings.SaveDir, host.RomName), ((IMediaCore)host.Cbm!).Media!.Set.Images[0]);
            ((IMediaCore)host.Cbm!).Media!.Set.Images[0].Write(at, 0x5A);
            host.LoadRom(disk); // the same file again, no close: the change is still there
            Check(Byte(at) == 0x5A, "a disk reopened without closing the game has the running game's change");

            host.CloseGame();
            Check(File.Exists(ovl), "closing the game writes the disk's overlay");
            host.LoadRom(disk);
            Check(Byte(at) == 0x5A, "a disk opened after a close has the change from its overlay file");

            ((IMediaCore)host.Cbm!).Media!.Set.Images[0].Write(at2, 0x6B);
            using (var locked = new FileStream(ovl, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                host.LoadRom(disk); // the overlay is locked: its staged changes are read as staged
                Check(Byte(at) == 0x5A && Byte(at2) == 0x6B, "a reopen with the overlay file locked has both the saved and the running game's changes");
            }
            host.CloseGame();
            host.LoadRom(disk);
            Check(Byte(at) == 0x5A && Byte(at2) == 0x6B, "after the locked overlay is released and the game closed, the changes are in the file");
            host.Dispose();
            host = null;
        }
        finally
        {
            host?.Dispose();
            Settings.TestDir = oldTestDir;
        }
        return failed;
    }

    /// <summary>The file at <paramref name="p"/> holds <paramref name="want"/> (false when it is missing: a failed check, not an exception).</summary>
    static bool Same(string p, byte[] want) => File.Exists(p) && File.ReadAllBytes(p).AsSpan().SequenceEqual(want);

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
