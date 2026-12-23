using System.Diagnostics;
using NesCore;
using NesCore.Firmware;
using NesCore.Systems;

namespace NesEmu;

// Selftest of the per-system menus, Close game, the auto states and the library's Systems view: every system pass checks that no
// other system's menus show (SystemMenusScoped, which also remembers the game); the final pass opens each of those games again,
// closes it (back to the idle state, every system's menus shown), reopens it and resumes from its "on close" auto state, writes a
// periodic autosave, opens and closes games 20 times watching the memory and the handle count, and checks the Systems view.
static partial class Program
{
    /// <summary>The games the system passes ran (path, system), for the Close game pass.</summary>
    static readonly List<(string Path, ConsoleSystem System)> _systemGames = new();

    /// <summary>A system pass's check: the running system's menus show, no other system's do. Remembers the game.</summary>
    static bool SystemMenusScoped(MainForm form, EmulatorHost host, out string why)
    {
        if (host.RomPath is { } p && !_systemGames.Any(g => g.System == host.RunningSystem)) _systemGames.Add((p, host.RunningSystem));
        int other = form.OtherSystemItemsAvailable, hidden = form.OwnSystemItemsHidden;
        why = $"{ConsoleSystems.Name(host.RunningSystem)}: no other system's menus shown ({other}: {form.OtherSystemItemNames}), its own shown ({hidden} hidden)";
        return other == 0 && hidden == 0;
    }

    static int CloseGameSelfTest(MainForm form, EmulatorHost host, string rom, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: close game: FAIL " + what); } }
        if (!_systemGames.Any(g => g.System == ConsoleSystem.Nes)) _systemGames.Insert(0, (Path.GetFullPath(rom), ConsoleSystem.Nes));
        var created = new List<string>();
        form.AppSettings.AutoStateOnClose = host.AutoStateOnClose = true;
        try
        {
            foreach (var (path, system) in _systemGames)
            {
                string name = ConsoleSystems.Name(system);
                if (!OpenAndRun(form, host, path, 90)) { Check(false, name + ": open " + path); continue; }
                Check(SystemMenusScoped(form, host, out var why), why);
                var auto = host.AutoStatePath(0)!;
                bool existed = File.Exists(auto);
                host.Paused = true;
                Pump(60);
                long frame = host.FrameCounter;
                form.CloseGame(false);
                Pump(60);
                if (!existed && File.Exists(auto)) created.AddRange([auto, auto + ".png"]);
                Check(!host.IsLoaded && host.RomPath == null, name + ": Close game leaves no game loaded");
                Check(host.RunningSystem == ConsoleSystem.Nes && !host.Nes.IsLoaded, name + ": the consoles are empty");
                bool idle; lock (host.FrontLock) idle = host.Front.All(px => px == 0);
                Check(idle, name + ": the picture is the idle screen");
                Check(form.OtherSystemItemsAvailable == 0 && form.OwnSystemItemsHidden == 0, name + $": with no game every system's menus show ({form.OwnSystemItemsHidden} hidden)");
                Check(File.Exists(auto) && frame > 30, name + ": the \"on close\" auto state was written (" + auto + ")");
                // reopen: "Resume where you left off" answered yes loads it (the console's frame count comes back)
                form.ResumeAnswer = () => true;
                host.Paused = false;
                bool opened = form.OpenRom(path);
                host.Paused = true;
                form.ResumeAnswer = () => false;
                Pump(60);
                Check(opened && host.IsLoaded && host.RunningSystem == system, name + ": reopened");
                Check(host.FrameCounter >= frame, $"{name}: resumed from the auto state (frame {host.FrameCounter}, closed at {frame})");
            }

            // the periodic autosave: written in the background from the running game, rotating over three files
            if (OpenAndRun(form, host, Path.GetFullPath(rom), 30))
            {
                int before = host.AutoSavesWritten;
                host.Paused = false; // the autosave clock runs only while the game runs
                var t = Stopwatch.StartNew();
                for (int i = 0; i < 4; i++)
                {
                    host.AutoSave.DueNow();
                    while (host.AutoSavesWritten < before + i + 1 && t.Elapsed.TotalSeconds < 10) Pump(20);
                    Thread.Sleep(20); // distinct write times for the rotation
                }
                host.WaitAutoSave();
                Check(host.AutoSavesWritten >= before + 4, $"periodic autosaves written ({host.AutoSavesWritten - before} of 4)");
                var list = host.AutoStateList();
                Check(list.Count(e => e.Index > 0) == AutoStates.PeriodicCount, $"three rotating autosaves kept ({list.Count(e => e.Index > 0)})");
                foreach (var e in list) if (!created.Contains(e.Path)) created.AddRange([e.Path, e.Path + ".png"]);
                host.Paused = true;
                Pump(50);
                try { host.LoadAutoState(list.First(e => e.Index > 0).Index); } catch (Exception ex) { Check(false, "an autosave loads: " + ex.Message); }
            }

            // 20 opens and closes: the heap and the handle count stay flat (nothing keeps the closed games)
            var games = _systemGames.Select(g => g.Path).ToList();
            long mem0 = 0; int handles0 = 0;
            for (int i = 0; i < 20; i++)
            {
                if (!OpenAndRun(form, host, games[i % games.Count], 10)) { Check(false, "leak loop: open " + games[i % games.Count]); break; }
                form.CloseGame(false);
                Pump(20);
                if (i == 1)
                {
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    mem0 = GC.GetTotalMemory(true); handles0 = Process.GetCurrentProcess().HandleCount;
                }
            }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long mem1 = GC.GetTotalMemory(true); int handles1 = Process.GetCurrentProcess().HandleCount;
            Console.WriteLine($"selftest: 20 opens / closes over {games.Count} systems: heap {mem0 / 1048576.0:0.0} -> {mem1 / 1048576.0:0.0} MB, handles {handles0} -> {handles1}");
            Check(mem1 - mem0 < 48L << 20, $"heap does not grow over 20 opens / closes ({(mem1 - mem0) / 1048576.0:0.0} MB)");
            Check(handles1 - handles0 < 60, $"handle count does not grow over 20 opens / closes ({handles1 - handles0})");
            foreach (var (path, _) in _systemGames)
                foreach (var suffix in Enumerable.Range(0, AutoStates.PeriodicCount + 1).Select(AutoStates.Suffix))
                {
                    var f = Path.Combine(Settings.SaveDir, EmulatorHost.RomNameFor(path, null) + suffix);
                    if (!created.Contains(f) && File.Exists(f) && File.GetLastWriteTime(f) > DateTime.Now.AddMinutes(-5)) created.AddRange([f, f + ".png"]);
                }

            fail += SystemsViewSelfTest(form, host, rom, outDir, shot);
        }
        finally
        {
            form.AppSettings.AutoStateOnClose = host.AutoStateOnClose = false;
            foreach (var f in created.Distinct()) try { File.Delete(f); } catch (IOException) { } // the selftest's own auto states only
        }
        Console.WriteLine($"selftest: close game: {_systemGames.Count} systems closed, resumed and reopened, {fail} failures");
        return fail == 0 ? 0 : 95;
    }

    /// <summary>The library's Systems view on a folder of two systems' games: Close game lands on it, a tile filters the list.</summary>
    static int SystemsViewSelfTest(MainForm form, EmulatorHost host, string rom, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: systems view: FAIL " + what); } }
        var gb = _systemGames.FirstOrDefault(g => g.System is ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor).Path;
        if (gb == null) { Console.WriteLine("selftest: systems view skipped (no Game Boy game)"); return 0; }
        string dir = Path.Combine(Path.GetFullPath(outDir), "library-systems");
        Directory.CreateDirectory(dir);
        File.Copy(rom, Path.Combine(dir, Path.GetFileName(rom)), true);
        File.Copy(gb, Path.Combine(dir, Path.GetFileName(gb)), true);
        // a synthetic Game Boy "boot ROM" (random bytes; its hashes registered for this test only) in a BIOS folder of the library
        var fwData = new byte[256];
        new Random(7).NextBytes(fwData);
        Directory.CreateDirectory(Path.Combine(dir, "BIOS Files"));
        File.WriteAllBytes(Path.Combine(dir, "BIOS Files", "selftest-boot.bin"), fwData);
        var fwKnown = new FirmwareKnown("gb", "dmg", "TEST", "selftest-boot.bin", 256, NesCore.RomPatcher.Crc32(fwData),
            Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(fwData)));
        FirmwareCatalog.Register(fwKnown);
        var keepFw = FirmwareIndex.Current;
        var lib = form.AppSettings.Library;
        string? folder = lib.Folder;
        int system = lib.System;
        lib.Folder = dir;
        try
        {
            if (!OpenAndRun(form, host, Path.GetFullPath(rom), 10)) return 1;
            form.CloseGame(true);
            var l = form.ShowLibrary();
            var t = Stopwatch.StartNew();
            while (!l.SystemsShown && t.Elapsed.TotalSeconds < 20) Pump(20);
            Pump(200);
            Check(l.SystemsShown, "Close game opens the Systems view (two systems in the library)");
            // the NES tile also counts the ROM + patch games the patch pass remembered
            Check(l.SystemTiles.Count(x => x.Games > 0) == 2 && l.SystemTiles[0].System == ConsoleSystem.Nes && l.SystemTiles[1].Games == 1, "a tile per system with its count: " + string.Join(", ", l.SystemTiles));
            shot(l, "library-systems");
            l.SelectView("*all");
            l.ShowSystems();
            Pump(50);
            l.ChooseSystem(l.SystemTiles.Count > 1 ? l.SystemTiles[1].System : null);
            Pump(100);
            Check(!l.SystemsShown && l.RowCount == 1, $"a tile filters the list to its system ({l.RowCount} rows)");
            Check(l.SystemsButtonText.Contains(NesCore.Systems.ConsoleSystems.Name(l.SystemTiles[1].System), StringComparison.Ordinal) && !l.MapperShown,
                $"the Systems button names the system shown and the mapper filter is hidden for it: \"{l.SystemsButtonText}\"");
            // the BIOS / firmware section: the scan found the file, it is no game, and it shows only for its system
            t.Restart();
            while (!l.FirmwareScanned && t.Elapsed.TotalSeconds < 20) Pump(20);
            Check(FirmwareIndex.Current.Found.Exists(f => f.Variant == "TEST" && f.Verified), "the library scan finds the firmware file by its hashes");
            l.ChooseSystem(l.SystemTiles.Count > 1 ? l.SystemTiles[1].System : null);
            Pump(100);
            Check(l.RowCount == 1 && l.FirmwareLines.Any(x => x.Contains("TEST", StringComparison.Ordinal)), "the Game Boy list shows its BIOS / firmware section, the file not as a game: "
                + string.Join(" / ", l.FirmwareLines));
            shot(l, "library-firmware");
            l.ChooseSystem(ConsoleSystem.Nes);
            Pump(100);
            Check(l.MapperShown && l.SystemsButtonText.Contains("NES", StringComparison.Ordinal), "the mapper filter shows for NES games: " + l.SystemsButtonText);
            Check(l.FirmwareLines.Count == 0, "no BIOS / firmware section for a system without firmware found");
            Check(!MainForm.LibraryChoiceEnabled("gba") && form.LibraryChoiceCount >= 5, $"From library in each BIOS menu ({form.LibraryChoiceCount}), greyed out without the platform's firmware");
            l.ChooseSystem(null);
            l.Close();
            Pump(100);
        }
        finally
        {
            lib.Folder = folder;
            lib.System = system;
            FirmwareCatalog.Unregister(fwKnown);
            FirmwareIndex.Current = keepFw;
        }
        return fail;
    }
}
