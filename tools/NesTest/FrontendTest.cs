using NesCore;
using NesCore.Library;
using NesCore.Sync;

/// <summary>
/// "frontendtest": the shared frontend pieces used by both apps - save-state thumbnails (NesCore.StateThumbnail), the save sync
/// engine (NesCore.Sync.SaveSync: two simulated devices and a shared folder in temp directories, push / pull / conflicts /
/// sidecars / per-game runs), box-art naming and the download cache (NesCore.Library.BoxArt / BoxArtCache, with a mocked
/// fetcher: no network), the OSD text (NesCore.Osd) and the desktop data folder choice (NesEmu.Settings.PickInstalledDir).
/// </summary>
static class FrontendTest
{
    static int _fail, _pass;
    static void Check(string what, bool ok, string detail = "")
    {
        if (ok) { _pass++; return; }
        _fail++; Console.WriteLine($"FAIL  {what}{(detail.Length > 0 ? ": " + detail : "")}");
    }
    static void Eq<T>(string what, T got, T exp) => Check(what, EqualityComparer<T>.Default.Equals(got, exp), $"expected {exp}, got {got}");

    public static int Run(string[] args)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "nesfrontend_" + Environment.ProcessId);
        try
        {
            Thumbnails(tmp);
            Sync(tmp);
            BoxArtNames();
            BoxArtCacheTest(tmp).GetAwaiter().GetResult();
            OsdText();
            DataFolder(tmp);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        Console.WriteLine($"frontendtest: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ desktop data folder (rename NesEmu -> BeamRacer)
    static void DataFolder(string tmp)
    {
        string appData = Path.Combine(tmp, "appdata"), current = Path.Combine(appData, "BeamRacer"), legacy = Path.Combine(appData, "NesEmu");
        Directory.CreateDirectory(appData);
        Eq("data dir: new install", NesEmu.Settings.PickInstalledDir(appData), current);
        Directory.CreateDirectory(legacy);
        Eq("data dir: old install keeps NesEmu", NesEmu.Settings.PickInstalledDir(appData), legacy);
        Directory.CreateDirectory(current);
        Eq("data dir: BeamRacer wins when both exist", NesEmu.Settings.PickInstalledDir(appData), current);
        Check("data dir: nothing moved", Directory.Exists(legacy));
    }

    // ------------------------------------------------------------------ thumbnails
    static void Thumbnails(string tmp)
    {
        var frame = new uint[Ppu.Width * Ppu.Height];
        for (int y = 0; y < Ppu.Height; y++)
            for (int x = 0; x < Ppu.Width; x++) frame[y * Ppu.Width + x] = (x & 1) == 0 ? 0xFFFF0000u : 0xFF0000FFu; // red / blue columns
        var small = StateThumbnail.Downscale(frame);
        Eq("thumb size", small.Length, StateThumbnail.Width * StateThumbnail.Height);
        Eq("thumb 2x2 average", small[0], 0xFF800080u);
        var png = StateThumbnail.Encode(frame);
        Eq("thumb png dims", StateThumbnail.PngSize(png), (128, 120));
        Eq("thumb path", StateThumbnail.PathFor(@"saves\Game.ss3"), @"saves\Game.ss3.png");

        // a real frame from a test ROM, written next to a state file like the apps do
        string rom = Path.Combine("testroms", "other", "nestest.nes");
        if (File.Exists(rom))
        {
            var nes = new Nes();
            nes.LoadCartridge(Cartridge.Load(nes, rom));
            for (int i = 0; i < 30; i++) nes.RunFrame();
            Directory.CreateDirectory(tmp);
            string st = Path.Combine(tmp, "nestest.ss1");
            File.WriteAllBytes(st, nes.SaveState());
            StateThumbnail.Write(st, nes.Ppu.FrameBuffer);
            var b = File.ReadAllBytes(StateThumbnail.PathFor(st));
            Eq("rom thumb png", StateThumbnail.PngSize(b), (128, 120));
            Check("rom thumb not blank", StateThumbnail.Downscale(nes.Ppu.FrameBuffer).Distinct().Count() > 1);
            nes.LoadState(File.ReadAllBytes(st)); // the state format itself is unchanged by thumbnails
        }
        else Console.WriteLine("frontendtest: testroms/other/nestest.nes not found, ROM thumbnail check skipped");
    }

    // ------------------------------------------------------------------ save sync
    sealed class Device
    {
        public readonly string Dir, ManifestPath, Conflicts;
        public Device(string root, string name) { Dir = Path.Combine(root, name); ManifestPath = Path.Combine(root, name + ".manifest"); Conflicts = Path.Combine(Dir, "sync-conflicts"); Directory.CreateDirectory(Dir); }
        public SyncReport Sync(string remote, string? game = null)
        {
            var m = SyncManifest.Load(ManifestPath, remote);
            var r = SaveSync.Run(new DirectorySyncStore(Dir), new DirectorySyncStore(remote), m, game, SaveSync.KeepIn(Conflicts));
            m.Save(ManifestPath);
            return r;
        }
        public void Put(string name, string text, DateTime utc) { var p = Path.Combine(Dir, name); File.WriteAllText(p, text); File.SetLastWriteTimeUtc(p, utc); }
        public string? Get(string name) { var p = Path.Combine(Dir, name); return File.Exists(p) ? File.ReadAllText(p) : null; }
    }

    static void Sync(string tmp)
    {
        Eq("game of sav", SaveSync.GameOf("Zelda (U).sav"), "Zelda (U)");
        Eq("game of fds", SaveSync.GameOf("Doki.fds.sav"), "Doki");
        Eq("game of state", SaveSync.GameOf("Zelda.ss0"), "Zelda");
        Eq("game of thumb", SaveSync.GameOf("Zelda.ss9.png"), "Zelda");
        Eq("game of marker", SaveSync.GameOf("Zelda.ss2.mv"), "Zelda");
        Check("not synced: settings", !SaveSync.IsSyncFile("settings.json") && !SaveSync.IsSyncFile("Zelda.cht") && !SaveSync.IsSyncFile("Zelda.ss10"));

        string root = Path.Combine(tmp, "sync"), remote = Path.Combine(root, "shared");
        Directory.CreateDirectory(remote);
        var a = new Device(root, "phone");
        var b = new Device(root, "pc");
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        a.Put("Game.sav", "v1", t0);
        a.Put("Game.ss1", "state1", t0);
        a.Put("Game.ss1.png", "thumb1", t0);
        a.Put("Game.ss1.mv", "marker1", t0);
        a.Put("library.json", "not a save", t0);

        var r = a.Sync(remote);
        Eq("first push count", r.Pushed.Count, 2);
        Check("remote has sav + state + sidecars", File.Exists(Path.Combine(remote, "Game.sav")) && File.Exists(Path.Combine(remote, "Game.ss1.png")) && File.Exists(Path.Combine(remote, "Game.ss1.mv")));
        Check("other files not copied", !File.Exists(Path.Combine(remote, "library.json")));
        Eq("remote keeps source time", File.GetLastWriteTimeUtc(Path.Combine(remote, "Game.sav")), t0);

        r = b.Sync(remote);
        Eq("second device pulls", r.Pulled.Count, 2);
        Eq("pulled sav", b.Get("Game.sav"), "v1");
        Eq("pulled thumb", b.Get("Game.ss1.png"), "thumb1");
        r = b.Sync(remote);
        Check("rerun: nothing to do", !r.Changed && r.Conflicts.Count == 0, r.Summary);

        // one side changed: copied over
        b.Put("Game.sav", "v2", t0.AddHours(1));
        Eq("pc pushes v2", b.Sync(remote).Pushed.FirstOrDefault(), "Game.sav");
        r = a.Sync(remote);
        Eq("phone pulls v2", a.Get("Game.sav"), "v2");
        Check("phone: no conflict", r.Conflicts.Count == 0, r.Summary);

        // both changed: newest wins, the other is kept
        a.Put("Game.sav", "v3-phone", t0.AddHours(2));
        b.Put("Game.sav", "v4-pc", t0.AddHours(3));
        a.Sync(remote);                       // phone first: only it changed vs the folder -> pushed
        r = b.Sync(remote);                   // pc: both changed -> conflict, the pc's file is newer
        Eq("conflict reported", r.Conflicts.Count, 1);
        Eq("newest kept on pc", b.Get("Game.sav"), "v4-pc");
        Eq("newest in folder", File.ReadAllText(Path.Combine(remote, "Game.sav")), "v4-pc");
        Check("loser backed up", Directory.Exists(b.Conflicts) && Directory.GetFiles(b.Conflicts).Any(f => File.ReadAllText(f) == "v3-phone"));
        a.Sync(remote);
        Eq("phone ends with newest", a.Get("Game.sav"), "v4-pc");

        // older remote vs newer local, never synced before (fresh manifest): newest wins
        var c = new Device(root, "tablet");
        c.Put("Game.sav", "v0-old", t0.AddHours(-5));
        r = c.Sync(remote);
        Eq("fresh device conflict -> newest", c.Get("Game.sav"), "v4-pc");
        Eq("fresh device: one conflict", r.Conflicts.Count, 1);

        // identical content on a fresh device: no copy, no conflict
        var d = new Device(root, "tv");
        d.Put("Game.sav", "v4-pc", t0.AddHours(9));
        r = d.Sync(remote, "Game");
        Check("identical: no conflict / copy", r.Conflicts.Count == 0 && !r.Pulled.Contains("Game.sav") && r.Pushed.Count == 0 && d.Get("Game.ss1") != null, r.Summary);

        // a re-saved state without a movie marker: the stale marker goes away on the other side
        File.Delete(Path.Combine(a.Dir, "Game.ss1.mv"));
        a.Put("Game.ss1", "state2", t0.AddHours(4));
        a.Sync(remote);
        Check("stale marker removed in folder", !File.Exists(Path.Combine(remote, "Game.ss1.mv")) && File.Exists(Path.Combine(remote, "Game.ss1.png")));
        b.Sync(remote);
        Check("stale marker removed on pc", b.Get("Game.ss1.mv") == null && b.Get("Game.ss1") == "state2");

        // per-game run leaves other games alone
        a.Put("Other.sav", "o1", t0);
        r = a.Sync(remote, "Game");
        Check("game filter", !File.Exists(Path.Combine(remote, "Other.sav")) && !r.Changed, r.Summary);
        a.Sync(remote);
        Check("full run picks it up", File.Exists(Path.Combine(remote, "Other.sav")));

        // deletions are not mirrored: a deleted local state comes back
        File.Delete(Path.Combine(a.Dir, "Game.ss1"));
        a.Sync(remote);
        Eq("deleted file restored", a.Get("Game.ss1"), "state2");

        // a manifest of another folder is not used
        var m2 = SyncManifest.Load(a.ManifestPath, remote + "-elsewhere");
        Eq("manifest target mismatch -> empty", m2.Entries.Count, 0);
        Check("manifest round trip", SyncManifest.Load(a.ManifestPath, remote).Entries.ContainsKey("Game.sav"));

        // unreachable folder: listing throws -> the caller reports it (apps catch and show it)
        bool threw = false;
        try { SaveSync.Run(new DirectorySyncStore(a.Dir), new ThrowingStore(), new SyncManifest()); } catch (IOException) { threw = true; }
        Check("unreachable folder throws", threw);
    }

    sealed class ThrowingStore : ISyncStore
    {
        public IReadOnlyList<SyncFileInfo> List() => throw new IOException("folder gone");
        public byte[] Read(string name) => throw new IOException();
        public SyncFileInfo Write(string name, byte[] data, DateTime modifiedUtc) => throw new IOException();
        public void Delete(string name) => throw new IOException();
    }

    // ------------------------------------------------------------------ box art
    static void BoxArtNames()
    {
        Eq("sanitize", BoxArt.Sanitize("A&B: C/D?"), "A_B_ C_D_");
        var c = BoxArt.Candidates("Legend of Zelda, The (U) (PRG1) [!].nes");
        Eq("goodnes U first", c.FirstOrDefault(), "Legend of Zelda, The (USA)");
        c = BoxArt.Candidates("Super Mario Bros. (World).nes");
        Eq("no-intro name as is", c.FirstOrDefault(), "Super Mario Bros. (World)");
        c = BoxArt.Candidates("Zelda II - The Adventure of Link (USA) (Rev 1).nes");
        Eq("no-intro with rev", c.FirstOrDefault(), "Zelda II - The Adventure of Link (USA) (Rev 1)");
        Eq("no-intro fallback", c.ElementAtOrDefault(1), "Zelda II - The Adventure of Link (USA)");
        c = BoxArt.Candidates("x.nes", title: "Gradius", region: "JU", category: "Games");
        Eq("index title + JU", c.FirstOrDefault(), "Gradius (Japan, USA)");
        Check("JU tries USA", c.Contains("Gradius (USA)"));
        Eq("translation: none", BoxArt.Candidates("Akira (J) [T+Eng].nes", category: "_Translations").Count, 0);
        Check("max candidates", BoxArt.Candidates("Tetris.nes").Count <= BoxArt.MaxCandidates);
        var u = BoxArt.Url("Legend of Zelda, The (USA)", BoxArtKind.Boxart).AbsoluteUri;
        Eq("url", u, "https://raw.githubusercontent.com/libretro-thumbnails/Nintendo_-_Nintendo_Entertainment_System/master/Named_Boxarts/Legend%20of%20Zelda%2C%20The%20%28USA%29.png");
        Check("title url folder", BoxArt.Url("X", BoxArtKind.Title).AbsoluteUri.Contains("/Named_Titles/"));
    }

    static async Task BoxArtCacheTest(string tmp)
    {
        var png = StateThumbnail.Encode(new uint[Ppu.Width * Ppu.Height]);
        var asked = new List<string>();
        bool offline = false;
        Task<byte[]?> Fetch(Uri u, CancellationToken ct)
        {
            if (offline) throw new HttpRequestException("offline");
            string name = Uri.UnescapeDataString(u.AbsolutePath[(u.AbsolutePath.LastIndexOf('/') + 1)..]);
            asked.Add(name);
            Check("only the system folder + game name in the url", u.Host == "raw.githubusercontent.com" && u.Query.Length == 0 &&
                  Uri.UnescapeDataString(u.AbsolutePath).StartsWith("/libretro-thumbnails/Nintendo_-_Nintendo_Entertainment_System/master/Named_"), u.ToString());
            return Task.FromResult<byte[]?>(name == "Gradius (USA).png" ? png : null);
        }
        var cache = new BoxArtCache(Path.Combine(tmp, "boxart"), Fetch);
        var names = BoxArt.Candidates("x.nes", "Gradius", "JU", "Games");
        var p = await cache.GetAsync(names);
        Check("downloaded second candidate", p != null && File.Exists(p), string.Join("|", asked));
        Eq("asked in order", string.Join("|", asked), "Gradius (Japan, USA).png|Gradius (USA).png");
        asked.Clear();
        Eq("cached path", cache.CachedPath(names), p);
        await cache.GetAsync(names);
        Eq("cache hit: no request", asked.Count, 0);

        var none = BoxArt.Candidates("Nothing Here (U).nes");
        Check("missing -> null", await cache.GetAsync(none) == null);
        int n = asked.Count;
        Check("missing remembered", cache.KnownMissing(none));
        await cache.GetAsync(none);
        Eq("missing: no new requests", asked.Count, n);

        offline = true;
        var other = BoxArt.Candidates("Contra (U).nes");
        Check("offline -> null", await cache.GetAsync(other) == null);
        Check("offline: no missing marker", !cache.KnownMissing(other));
        Check("not an image is ignored", !BoxArtCache.IsImage("<html>"u8));
    }

    // ------------------------------------------------------------------ OSD
    static void OsdText()
    {
        var info = new OsdInfo(120, -1, 7, true, 0, "", Controller.Up | ((uint)Controller.A << 8), 2, false);
        var l = Osd.Lines(OsdItems.FrameCounter | OsdItems.LagCounter | OsdItems.InputDisplay | OsdItems.Rerecords | OsdItems.MovieMode, info);
        Eq("osd lines", string.Join("|", l.Select(x => x.Text)), "120|Lag 7|P1 U.......|P2 .......A");
        Eq("lag red", l[1].Color, OsdColor.Red);
        var m = new OsdInfo(10, 500, 0, false, 3, "PLAY RO", 0, 1, true);
        l = Osd.Lines(OsdItems.FrameCounter | OsdItems.MovieMode | OsdItems.Rerecords, m);
        Eq("osd movie", string.Join("|", l.Select(x => x.Text)), "PLAY RO|10/500|Rerecords 3");
        Eq("play green", l[0].Color, OsdColor.Green);
        Eq("osd none", Osd.Lines(OsdItems.None, m).Count, 0);

        var nes = new Nes();
        var ms = new MovieSession();
        string rom = Path.Combine("testroms", "other", "nestest.nes");
        if (File.Exists(rom))
        {
            nes.LoadCartridge(Cartridge.Load(nes, rom));
            nes.RunFrame(); nes.RunFrame();
            var o = OsdInfo.From(nes, ms);
            Check("osd from nes", o.Total == -1 && !o.HasMovie && o.Frame == (int)nes.Ppu.FrameCount && o.PadCount >= 1);
        }
    }
}
