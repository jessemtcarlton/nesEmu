using NesCore;
using NesCore.Library;
using NesCore.Sync;

/// <summary>
/// "frontendtest": the shared frontend pieces used by both apps - save-state thumbnails (NesCore.StateThumbnail), the save sync
/// engine (NesCore.Sync.SaveSync: two simulated devices and a shared folder in temp directories, push / pull / conflicts /
/// sidecars / per-game runs), box-art naming and the download cache (NesCore.Library.BoxArt / BoxArtCache, with a mocked
/// fetcher: no network), the OSD text (NesCore.Osd) and the input display (FrontendTest.InputDisplay.cs), the desktop data folder choice (NesEmu.Settings.PickInstalledDir), the
/// Android hold-or-lock fast-forward / rewind buttons (NesAndroid.TouchLatch) and the slowdown indicator (NesCore.Pacing.SlowdownMonitor,
/// NesCore.Display.SlowdownMark), and the desktop host's HD picture of a narrow Game &amp; Watch artwork (FrontendTest.GwHost.cs).
/// </summary>
static partial class FrontendTest
{
    static int _fail, _pass;
    static void Check(string what, bool ok, string detail = "")
    {
        if (ok) { _pass++; return; }
        _fail++; Console.WriteLine($"FAIL  {what}{(detail.Length > 0 ? ": " + detail : "")}");
    }
    static void Eq<T>(string what, T got, T exp) => Check(what, EqualityComparer<T>.Default.Equals(got, exp), $"expected {exp}, got {got}");

    /// <summary>Every text / surface pair of the theme meets WCAG 2.2 AA (NesCore.Branding.Theme.ContrastPairs).</summary>
    static void Contrast()
    {
        foreach (var (what, fg, bg, min) in NesCore.Branding.Theme.ContrastPairs)
        {
            double r = NesCore.Branding.Theme.Contrast(fg, bg);
            Check($"contrast: {what} {r:0.00}:1 (at least {min}:1)", r >= min);
        }
        // every control state (NesCore.Branding.ControlTokens: both apps draw their controls from these)
        foreach (var (what, fg, bg, min) in NesCore.Branding.ControlTokens.StatePairs)
        {
            double r = NesCore.Branding.Theme.Contrast(fg, bg);
            Check($"contrast: {what} {r:0.00}:1 (at least {min}:1)", r >= min);
        }
        Check("control tokens: one-line controls are at least the 23 px Windows default", NesCore.Branding.ControlTokens.DesktopHeight >= 23);
        Check("control tokens: Android touch targets are at least 48 dp", NesCore.Branding.ControlTokens.AndroidTarget >= 48);
        Check("contrast: black on white is 21:1", Math.Abs(NesCore.Branding.Theme.Contrast(0xFF000000, 0xFFFFFFFF) - 21) < 0.01);
    }

    /// <summary>The About version is stamped from git: the build number is the commit count and the commit the short hash of
    /// HEAD (checked against git when it can be asked; a build outside a git checkout says build 0, commit unknown).</summary>
    static void BuildStamp()
    {
        string v = NesCore.BuildInfo.Version, c = NesCore.BuildInfo.Commit;
        Check("about: the version is 1.0.<build>", System.Text.RegularExpressions.Regex.IsMatch(v, @"^1\.0\.\d+$"), v);
        Check("about: the line names the version, build and commit", NesCore.BuildInfo.Line == $"BeamRacer {v} (build {NesCore.BuildInfo.Build}, commit {c})", NesCore.BuildInfo.Line);
        string? Git(string a)
        {
            try
            {
                using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", a) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory });
                if (p == null) return null;
                string o = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(10000);
                return p.ExitCode == 0 && o.Length > 0 ? o : null;
            }
            catch (System.ComponentModel.Win32Exception) { return null; }
        }
        // the test build is stamped like the apps (NesCore's assembly): its build number is the commit count of the commit it names
        // (asked of that commit, not HEAD, so a build made before a later commit still checks)
        string hash = c.Replace("-modified", "", StringComparison.Ordinal);
        if (NesCore.BuildInfo.HasCommit && Git($"rev-list --count {hash}") is { } count)
        {
            Check("about: the build number is the git commit count of the stamped commit", NesCore.BuildInfo.Build.ToString(System.Globalization.CultureInfo.InvariantCulture) == count, $"{NesCore.BuildInfo.Build} vs {count}");
            Check("about: the stamped commit is a short hash git knows", Git($"rev-parse --short=7 {hash}") == hash, hash);
            Check("about: the commit link names the hash", NesCore.BuildInfo.CommitUrl?.EndsWith("/commit/" + hash, StringComparison.Ordinal) == true, NesCore.BuildInfo.CommitUrl ?? "(none)");
        }
        else Console.WriteLine("frontendtest: about: no git here; build " + NesCore.BuildInfo.Build + ", commit " + c);
    }

    public static int Run(string[] args)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "nesfrontend_" + Environment.ProcessId);
        try
        {
            BuildStamp();
            Contrast();
            Thumbnails(tmp);
            Sync(tmp);
            BoxArtNames();
            BoxArtCacheTest(tmp).GetAwaiter().GetResult();
            OsdText();
            int oi = Array.IndexOf(args, "--out");
            string? idOut = oi >= 0 && oi + 1 < args.Length ? args[oi + 1] : null;
            if (idOut != null) Directory.CreateDirectory(idOut);
            InputDisplayTests(idOut); // FrontendTest.InputDisplay.cs
            DataFolder(tmp);
            TouchLatchTest();
            SlowdownTest();
            MenuStepOne(); // FrontendTest.Menus.cs: the volume, the cycle lists, the speed lists
            Consoles();
            AnaglyphTests(); // FrontendTest.Anaglyph.cs
            GwHostNarrowHd(tmp); // FrontendTest.GwHost.cs
            DesktopPs1Multitap(); // FrontendTest.Multitap.cs
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        Console.WriteLine($"frontendtest: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ Super NES and GBA games in the apps
    /// <summary>System detection by name and content, copier headers and patches (RomImage), the display options per console,
    /// the half / double copies of Super NES hi-res frames, the battery save extension and the netplay version message.</summary>
    static void Consoles()
    {
        Eq("name: .sfc", NesCore.Systems.RomFiles.SystemOfName("Game.SFC"), NesCore.Systems.ConsoleSystem.SuperNes);
        Eq("name: .smc", NesCore.Systems.RomFiles.SystemOfName("game.smc"), NesCore.Systems.ConsoleSystem.SuperNes);
        Eq("name: .gba", NesCore.Systems.RomFiles.SystemOfName("game.gba"), NesCore.Systems.ConsoleSystem.GameBoyAdvance);
        Eq("battery file: .srm for the Super NES", NesCore.Systems.RomFiles.BatteryExtension(NesCore.Systems.ConsoleSystem.SuperNes), ".srm");
        Eq("battery file: .sav for the GBA", NesCore.Systems.RomFiles.BatteryExtension(NesCore.Systems.ConsoleSystem.GameBoyAdvance), ".sav");
        // content: a GBA header (96h at 0B2h, the logo's first bytes) and a LoROM Super NES header, also behind a copier header
        var gba = new byte[0x200];
        gba[0xB2] = 0x96; gba[4] = 0x24; gba[5] = 0xFF; gba[6] = 0xAE; gba[7] = 0x51;
        Eq("content: GBA header", NesCore.Systems.RomFiles.Detect(gba, "game.bin"), NesCore.Systems.ConsoleSystem.GameBoyAdvance);
        var snes = new byte[0x8000];
        snes[0x7FDC] = 0xCB; snes[0x7FDD] = 0xED; snes[0x7FDE] = 0x34; snes[0x7FDF] = 0x12; snes[0x7FFD] = 0x80; // complement, checksum, reset 8000h
        Eq("content: Super NES LoROM header", NesCore.Systems.RomFiles.Detect(snes, "game.bin"), NesCore.Systems.ConsoleSystem.SuperNes);
        var headered = new byte[snes.Length + 512];
        snes.CopyTo(headered, 512);
        Eq("content: Super NES behind a copier header", NesCore.Systems.RomFiles.Detect(headered, "game.bin"), NesCore.Systems.ConsoleSystem.SuperNes);
        Eq("content: nothing known is NES", NesCore.Systems.RomFiles.Detect(new byte[0x8000], "game.bin"), NesCore.Systems.ConsoleSystem.Nes);
        // the copier header goes after patching: an IPS patch for the headered file counts the header
        byte[] ips = [.. "PATCH"u8, 0, 0x02, 0x05, 0, 1, 0xAB, .. "EOF"u8]; // offset 205h = ROM byte 5
        var img = NesCore.Systems.RomImage.Read(headered, "game.smc", NesCore.Systems.RomFiles.SuperNesExtensions, ips, "fix.ips", stripCopierHeader: true);
        Check("copier header removed after an IPS patch for the headered file", img.Image.Length == snes.Length && img.Image[5] == 0xAB && img.PatchedWith == "fix.ips");
        var plain = NesCore.Systems.RomImage.Read(snes, "game.sfc", NesCore.Systems.RomFiles.SuperNesExtensions, stripCopierHeader: true);
        Check("a headerless dump is kept as it is", plain.Image.AsSpan().SequenceEqual(snes) && plain.PatchedWith == null);
        // display options: the Super NES at its low-resolution size with the aspect choice and the TV frame, the GBA in its handheld
        var o = new NesCore.Display.DisplayOptions { Aspect = NesCore.Display.AspectMode.Ntsc87, CropTop = 8, TvFrame = NesCore.Display.TvFrameStyle.BlackTv, Filter = NesCore.Display.FilterMode.Ntsc };
        var so = o.ForSystem(NesCore.Systems.ConsoleSystem.SuperNes, 512, 448);
        Check("Super NES hi-res interlaced frame drawn as 256x224, 8:7 kept, no crop, the old NTSC choice as the composite signal",
            so.SourceWidth == 256 && so.SourceHeight == 224 && so.Aspect == NesCore.Display.AspectMode.Ntsc87 && so.CropTop == 0 && so.Filter == NesCore.Display.FilterMode.Nearest
            && so.Signal == NesCore.Display.SignalMode.Composite && !so.WantsNesIndices);
        Eq("Super NES overscan frame drawn 239 high", o.ForSystem(NesCore.Systems.ConsoleSystem.SuperNes, 256, 239).SourceHeight, 239);
        var go = o.ForSystem(NesCore.Systems.ConsoleSystem.GameBoyAdvance, 240, 160);
        Check("GBA drawn 240x160, square pixels, in the wide handheld (not the TV frame)", go.SourceWidth == 240 && go.SourceHeight == 160
            && go.ActiveTvFrame == NesCore.Display.TvFrameStyle.HandheldWide && go.Aspect == NesCore.Display.AspectMode.Square);
        Check("Super NES keeps the TV frame", so.ActiveTvFrame == NesCore.Display.TvFrameStyle.BlackTv);
        // the Sega 8-bit consoles: names, content, battery file, the Master System 8:7 in the TV frame, the Game Gear square, unframed
        Eq("name: .sms", NesCore.Systems.RomFiles.SystemOfName("game.sms"), NesCore.Systems.ConsoleSystem.MasterSystem);
        Eq("name: .mk3", NesCore.Systems.RomFiles.SystemOfName("game.mk3"), NesCore.Systems.ConsoleSystem.MasterSystem);
        Eq("name: .gg", NesCore.Systems.RomFiles.SystemOfName("Game.GG"), NesCore.Systems.ConsoleSystem.GameGear);
        Eq("name: .sg", NesCore.Systems.RomFiles.SystemOfName("game.sg"), NesCore.Systems.ConsoleSystem.Sg1000);
        Eq("name: .sc", NesCore.Systems.RomFiles.SystemOfName("game.sc"), NesCore.Systems.ConsoleSystem.Sg1000);
        Eq("battery file: .sav for the Master System", NesCore.Systems.RomFiles.BatteryExtension(NesCore.Systems.ConsoleSystem.MasterSystem), ".sav");
        var tmr = new byte[0x8000];
        "TMR SEGA"u8.CopyTo(tmr.AsSpan(0x7FF0));
        tmr[0x7FFF] = 0x4C; // region 4: export Master System
        Eq("content: TMR SEGA header, export region", NesCore.Systems.RomFiles.Detect(tmr, "game.bin"), NesCore.Systems.ConsoleSystem.MasterSystem);
        tmr[0x7FFF] = 0x6C; // region 6: Game Gear export
        Eq("content: TMR SEGA header, Game Gear region", NesCore.Systems.RomFiles.Detect(tmr, "game.bin"), NesCore.Systems.ConsoleSystem.GameGear);
        var mo = o.ForSystem(NesCore.Systems.ConsoleSystem.MasterSystem, 256, 192);
        Check("Master System drawn 256x192, 8:7 kept, no crop, in the TV frame", mo.SourceWidth == 256 && mo.SourceHeight == 192
            && mo.Aspect == NesCore.Display.AspectMode.Ntsc87 && mo.CropTop == 0 && mo.ActiveTvFrame == NesCore.Display.TvFrameStyle.BlackTv && mo.Filter != NesCore.Display.FilterMode.Ntsc && !mo.WantsNesIndices);
        var ggo = o.ForSystem(NesCore.Systems.ConsoleSystem.GameGear, 160, 144);
        Check("Game Gear drawn 160x144, square pixels, no frame (none drawn for it yet)", ggo.SourceWidth == 160 && ggo.SourceHeight == 144
            && ggo.ActiveTvFrame == NesCore.Display.TvFrameStyle.None && ggo.Aspect == NesCore.Display.AspectMode.Square);
        // the Mega Drive: names (.bin only by its "SEGA" header), .smd content, 8:7 at 256 front pixels in the TV frame
        Eq("name: .md", NesCore.Systems.RomFiles.SystemOfName("game.md"), NesCore.Systems.ConsoleSystem.MegaDrive);
        Eq("name: .gen", NesCore.Systems.RomFiles.SystemOfName("Game.GEN"), NesCore.Systems.ConsoleSystem.MegaDrive);
        Eq("name: .smd", NesCore.Systems.RomFiles.SystemOfName("game.smd"), NesCore.Systems.ConsoleSystem.MegaDrive);
        var mdImg = MdTest.TinyRom();
        Eq("content: SEGA at 100h in a .bin", NesCore.Systems.RomFiles.Detect(mdImg, "game.bin"), NesCore.Systems.ConsoleSystem.MegaDrive);
        var smdImg = new byte[512 + mdImg.Length];
        smdImg[8] = 0xAA; smdImg[9] = 0xBB;
        for (int b = 0; b < mdImg.Length; b += 0x4000)
            for (int i = 0; i < 0x2000; i++) { smdImg[512 + b + i] = mdImg[b + 2 * i + 1]; smdImg[512 + b + 0x2000 + i] = mdImg[b + 2 * i]; }
        Eq("content: an interleaved .smd image in a .bin", NesCore.Systems.RomFiles.Detect(smdImg, "game.bin"), NesCore.Systems.ConsoleSystem.MegaDrive);
        Eq("name: .32x", NesCore.Systems.RomFiles.SystemOfName("Game.32X"), NesCore.Systems.ConsoleSystem.Sega32X);
        Eq("name: .pce", NesCore.Systems.RomFiles.SystemOfName("Game.PCE"), NesCore.Systems.ConsoleSystem.PcEngine);
        Eq("name: .sgx", NesCore.Systems.RomFiles.SystemOfName("game.sgx"), NesCore.Systems.ConsoleSystem.SuperGrafx);
        var marsImg = (byte[])mdImg.Clone();
        "SEGA 32X        "u8.CopyTo(marsImg.AsSpan(0x100));
        Eq("content: a 32X header in a .bin", NesCore.Systems.RomFiles.Detect(marsImg, "game.bin"), NesCore.Systems.ConsoleSystem.Sega32X);
        Eq("content: a 32X header in an .md", NesCore.Systems.RomFiles.Detect(marsImg, "game.md"), NesCore.Systems.ConsoleSystem.Sega32X);
        Check("content: a .bin without a Mega Drive header is not a Mega Drive game", NesCore.Systems.RomFiles.Detect(new byte[0x10000], "game.bin") != NesCore.Systems.ConsoleSystem.MegaDrive);
        // a music playlist is the Music system (no libretro core plays it), and the Android load path refuses it with the desktop message;
        // a playlist of disk images is not music and is refused by neither
        byte[] musicBytes = System.Text.Encoding.UTF8.GetBytes("a.nsf::NSF,1\nb.kss\n");
        Eq("a music playlist is the Music system", NesCore.Systems.RomFiles.Detect(musicBytes, "list.m3u"), NesCore.Systems.ConsoleSystem.Music);
        Check("a music playlist has no libretro core (CoreFactory.SystemOf is null)", BeamRacer.Libretro.CoreFactory.SystemOf(musicBytes, "list.m3u") == null);
        string musicList = "";
        try { NesCore.Systems.RomFiles.RefuseMusicPlaylist(musicBytes, "list.m3u"); }
        catch (InvalidDataException e) { musicList = e.Message; }
        Check("Android refuses a music playlist on a load without its folder, and says to open it from its library folder", musicList.Contains("list.m3u", StringComparison.Ordinal) && musicList.Contains("Open it from that library folder", StringComparison.Ordinal), musicList);
        bool diskList = false;
        byte[] diskBytes = System.Text.Encoding.UTF8.GetBytes("disk1.d64\ndisk2.d64\n");
        try { NesCore.Systems.RomFiles.RefuseMusicPlaylist(diskBytes, "set.m3u"); }
        catch (InvalidDataException) { diskList = true; }
        Check("a playlist of disk images is not refused as a music playlist", !diskList && NesCore.Systems.RomFiles.Detect(diskBytes, "set.m3u") != NesCore.Systems.ConsoleSystem.Music);
        // S5: the Android library lists a music playlist under Music (it opens from the library folder its files are in: the playlist
        // rules are checked when it opens, MusicTest "Lists"); a rip is listed under its console and Music, a disc playlist under its console
        Check("the library lists a music playlist under Music, a rip under its console and Music, and a disc playlist under its console only",
            NesCore.Library.RomIndex.ShowsUnder(new NesCore.Library.RomEntry { File = "list.m3u", System = NesCore.Systems.ConsoleSystem.Music }, NesCore.Systems.ConsoleSystem.Music)
            && NesCore.Library.RomIndex.ShowsUnder(new NesCore.Library.RomEntry { File = "a.spc", System = NesCore.Systems.ConsoleSystem.SuperNes, IsMusic = true }, NesCore.Systems.ConsoleSystem.Music)
            && NesCore.Library.RomIndex.ShowsUnder(new NesCore.Library.RomEntry { File = "set.m3u", System = NesCore.Systems.ConsoleSystem.Nes }, NesCore.Systems.ConsoleSystem.Nes));
        var swapped = new byte[mdImg.Length];
        for (int i = 0; i < swapped.Length; i += 2) { swapped[i] = mdImg[i + 1]; swapped[i + 1] = mdImg[i]; }
        Eq("content: a byte-swapped image in a .bin", NesCore.Systems.RomFiles.Detect(swapped, "game.bin"), NesCore.Systems.ConsoleSystem.MegaDrive);
        Check("a byte-swapped image is put right", MdCore.MdCartridge.Normalize(swapped).AsSpan().SequenceEqual(mdImg));
        var smsInMd = new byte[0x8000];
        "TMR SEGA"u8.CopyTo(smsInMd.AsSpan(0x7FF0));
        smsInMd[0x7FFF] = 0x4C;
        Eq("a Master System game named .md (Phantasy Star's Japanese re-release) runs as one", NesCore.Systems.RomFiles.Detect(smsInMd, "game.md"), NesCore.Systems.ConsoleSystem.MasterSystem);
        using (var zms = new MemoryStream())
        {
            using (var za = new System.IO.Compression.ZipArchive(zms, System.IO.Compression.ZipArchiveMode.Create, true))
            {
                using (var es = za.CreateEntry("Game (Lock-on).bin").Open()) es.Write(new byte[0x400]);
                using (var es = za.CreateEntry("Game.md").Open()) es.Write(mdImg);
            }
            var picked = NesCore.Systems.RomFiles.ExtractRom(zms.ToArray(), "Game.zip", NesCore.Systems.RomFiles.Extensions(NesCore.Systems.ConsoleSystem.MegaDrive));
            Eq("a zip with a .bin and an .md: the .md is the game", picked.Name, "Game.md");
        }
        foreach (int mw in new[] { 256, 320 })
        {
            var mdo = o.ForSystem(NesCore.Systems.ConsoleSystem.MegaDrive, mw, 224);
            Check($"Mega Drive {mw} wide drawn 256 front pixels x 224, 8:7 kept, no crop, in the TV frame", mdo.SourceWidth == 256 && mdo.SourceHeight == 224
                && mdo.Aspect == NesCore.Display.AspectMode.Ntsc87 && mdo.CropTop == 0 && mdo.ActiveTvFrame == NesCore.Display.TvFrameStyle.BlackTv);
        }
        var wide = new uint[320 * 224];
        for (int i = 0; i < wide.Length; i++) wide[i] = (i % 320) < 160 ? 0xFF0000FFu : 0xFFFF0000u;
        var narrow = new uint[256 * 240];
        NesCore.Display.FrontFrame.CopyNarrow(wide, 320, 224, narrow);
        Check("narrow copy: 320 columns into 256, halves kept", narrow[10 * 256 + 60] == 0xFF0000FFu && narrow[10 * 256 + 200] == 0xFFFF0000u);
        var wideHd = new uint[320 * 240];
        NesCore.Display.FrontFrame.CopyWide(wide, 320, 224, wideHd);
        Check("wide HD copy: 320x240 rows, the last picture row repeated below", NesCore.Display.FrontFrame.HdRows(224) == 240 && NesCore.Display.FrontFrame.HdRows(448) == 480
            && wideHd[239 * 320 + 200] == 0xFFFF0000u && wideHd[5 * 320 + 10] == 0xFF0000FFu);
        // a 512x448 frame halves to 256x224 by averaging 2x2 blocks; a 256x224 one doubles to 512x448
        var hi = new uint[512 * 448];
        for (int i = 0; i < hi.Length; i++) hi[i] = (i & 1) == 0 ? 0xFF000000u : 0xFF0000FEu; // alternating black / blue columns
        var low = new uint[256 * 240];
        Eq("half copy height", NesCore.Display.FrontFrame.CopyHalf(hi, 512, 448, low), 224);
        Eq("half copy blends pseudo hi-res columns", low[100 * 256 + 50] & 0xFF, 0x7Fu);
        var lo = new uint[256 * 224];
        lo[3 * 256 + 7] = 0xFF123456u;
        var dbl = new uint[512 * 480];
        Eq("double copy height", NesCore.Display.FrontFrame.CopyDouble(lo, 256, 224, dbl), 448);
        Check("double copy fills 2x2", dbl[6 * 512 + 14] == 0xFF123456u && dbl[7 * 512 + 15] == 0xFF123456u && dbl[6 * 512 + 16] != 0xFF123456u);
        // the Virtual Boy: names, battery file, its 384 / 768-wide picture squeezed into the 256-wide front with an exact 3x copy,
        // drawn back at full width (SourceStretch) in the TV frame with square pixels; its 8 KB game pak RAM import
        Eq("name: .vb", NesCore.Systems.RomFiles.SystemOfName("Game.vb"), NesCore.Systems.ConsoleSystem.VirtualBoy);
        Eq("name: .vboy", NesCore.Systems.RomFiles.SystemOfName("game.vboy"), NesCore.Systems.ConsoleSystem.VirtualBoy);
        Eq("battery file: .sav for the Virtual Boy", NesCore.Systems.RomFiles.BatteryExtension(NesCore.Systems.ConsoleSystem.VirtualBoy), ".sav");
        var vo = o.ForSystem(NesCore.Systems.ConsoleSystem.VirtualBoy, 384, 224);
        Check("Virtual Boy drawn 384x224 (256 squeezed, stretch 1.5), square pixels, no crop, in the TV frame", vo.SourceWidth == 256 && vo.SourceHeight == 224
            && Math.Abs(vo.SourceStretch - 1.5) < 1e-9 && vo.Aspect == NesCore.Display.AspectMode.Square && vo.CropTop == 0 && vo.CropLeft == 0
            && vo.ActiveTvFrame == NesCore.Display.TvFrameStyle.BlackTv && vo.Filter != NesCore.Display.FilterMode.Ntsc && !vo.WantsNesIndices
            && Math.Abs(NesCore.Display.DisplayGeometry.DisplayAspect(vo) - 384.0 / 224) < 1e-6);
        var vs = o.ForSystem(NesCore.Systems.ConsoleSystem.VirtualBoy, 768, 224);
        Check("Virtual Boy side by side drawn 768x224", Math.Abs(vs.SourceStretch - 3) < 1e-9 && Math.Abs(NesCore.Display.DisplayGeometry.DisplayAspect(vs) - 768.0 / 224) < 1e-6);
        Check("other systems are not stretched", so.SourceStretch == 1 && mo.SourceStretch == 1 && go.SourceStretch == 1 && o.ForSystem(NesCore.Systems.ConsoleSystem.Nes, 256, 240).SourceStretch == 1);
        foreach (int vw in new[] { 384, 768 })
        {
            var vbPic = new uint[vw * 224];
            for (int y = 0; y < 224; y++)
                for (int x = 0; x < vw; x++) vbPic[y * vw + x] = 0xFF000000u | (uint)(x * 255 / (vw - 1)) << 16 | (uint)y;
            var front = new uint[256 * 240];
            var hd = new uint[NesCore.Display.FrontFrame.MaxWideWidth * 240 * NesCore.Display.FrontFrame.WideScale];
            Eq($"wide copy {vw}: height", NesCore.Display.FrontFrame.SqueezeWide(vbPic, vw, 224, front, hd), 224);
            var back = NesCore.Display.FrontFrame.FromWideHd(hd, vw, 224);
            Check($"wide copy {vw}: the exact picture comes back from the HD copy", back.AsSpan().SequenceEqual(vbPic));
            uint f0 = front[10 * 256 + 128] >> 16 & 0xFF, e0 = vbPic[10 * vw + vw / 2] >> 16 & 0xFF;
            Check($"wide copy {vw}: the squeezed front averages its columns", Math.Abs((int)f0 - (int)e0) <= 3 && (front[10 * 256 + 5] & 0xFF) == 10, $"{f0} vs {e0}");
        }
        try { NesCore.Systems.CartridgeSaves.CheckImport(new VbCore.Vb(), 8192); Check("Virtual Boy save import: 8 KB accepted", true); }
        catch (InvalidDataException e) { Check("Virtual Boy save import: 8 KB accepted", false, e.Message); }
        try { NesCore.Systems.CartridgeSaves.CheckImport(new VbCore.Vb(), 32768); Check("Virtual Boy save import: 32 KB refused", false); }
        catch (InvalidDataException e) { Check("Virtual Boy save import: 32 KB refused", e.Message.Contains("8 KB", StringComparison.Ordinal), e.Message); }
        // the Pokémon Mini: names, battery file, its 96x64 picture with square pixels in the tiny handheld (a handheld system), the
        // window twice as large, its 8 KB EEPROM import
        Eq("name: .min", NesCore.Systems.RomFiles.SystemOfName("Game.min"), NesCore.Systems.ConsoleSystem.PokemonMini);
        Eq("battery file: .sav for the Pokémon Mini", NesCore.Systems.RomFiles.BatteryExtension(NesCore.Systems.ConsoleSystem.PokemonMini), ".sav");
        var po = o.ForSystem(NesCore.Systems.ConsoleSystem.PokemonMini, 96, 64);
        Check("Pokémon Mini drawn 96x64, square pixels, no crop, in the tiny handheld", po.SourceWidth == 96 && po.SourceHeight == 64
            && po.SourceStretch == 1 && po.Aspect == NesCore.Display.AspectMode.Square && po.CropTop == 0 && po.CropLeft == 0
            && po.ActiveTvFrame == NesCore.Display.TvFrameStyle.HandheldTiny && NesCore.Display.SystemFrames.IsHandheldSystem(NesCore.Systems.ConsoleSystem.PokemonMini)
            && NesCore.Display.SystemFrames.GuessSystem(96, 64) == NesCore.Systems.ConsoleSystem.PokemonMini);
        Check("Pokémon Mini window twice the usual scale", NesCore.Display.DisplayGeometry.WindowScaleFactor(NesCore.Systems.ConsoleSystem.PokemonMini) == 2
            && NesCore.Display.DisplayGeometry.WindowScaleFactor(NesCore.Systems.ConsoleSystem.GameBoy) == 1);
        try { NesCore.Systems.CartridgeSaves.CheckImport(new PmCore.Pm(), 8192); Check("Pokémon Mini save import: 8 KB accepted", true); }
        catch (InvalidDataException e) { Check("Pokémon Mini save import: 8 KB accepted", false, e.Message); }
        try { NesCore.Systems.CartridgeSaves.CheckImport(new PmCore.Pm(), 8193); Check("Pokémon Mini save import: 8193 bytes refused", false); }
        catch (InvalidDataException e) { Check("Pokémon Mini save import: 8193 bytes refused", e.Message.Contains("8 KB", StringComparison.Ordinal), e.Message); }
        // the Game & Watch: a .bin by its layout only, its 288x152 segment grid squeezed into the 256-wide front and drawn back with
        // square pixels, a handheld without a frame of its own, no battery, 64 Hz, no RetroAchievements
        Check("name: .bin says nothing", NesCore.Systems.RomFiles.SystemOfName("Chef (World).bin") == null
            && NesCore.Systems.RomFiles.Extensions(NesCore.Systems.ConsoleSystem.GameAndWatch).SequenceEqual([".bin"]));
        var gwo = o.ForSystem(NesCore.Systems.ConsoleSystem.GameAndWatch, GwCore.Gw.FrameWidth, GwCore.Gw.FrameHeight);
        Check("Game & Watch drawn 288x152 (256 squeezed), square pixels, no crop, no frame", gwo.SourceWidth == 256 && gwo.SourceHeight == GwCore.Gw.FrameHeight
            && Math.Abs(gwo.SourceStretch - GwCore.Gw.FrameWidth / 256.0) < 1e-9 && gwo.Aspect == NesCore.Display.AspectMode.Square && gwo.CropTop == 0 && gwo.CropLeft == 0
            && gwo.ActiveTvFrame == NesCore.Display.TvFrameStyle.None && NesCore.Display.SystemFrames.IsHandheldSystem(NesCore.Systems.ConsoleSystem.GameAndWatch)
            && Math.Abs(NesCore.Display.DisplayGeometry.DisplayAspect(gwo) - (double)GwCore.Gw.FrameWidth / GwCore.Gw.FrameHeight) < 1e-6,
            $"{gwo.SourceWidth}x{gwo.SourceHeight} x{gwo.SourceStretch} {gwo.ActiveTvFrame}");
        Check("Game & Watch: 64 Hz, no battery, no achievements", NesCore.Systems.ConsoleSystems.NominalFrameRate(NesCore.Systems.ConsoleSystem.GameAndWatch) == 64
            && !new GwCore.Gw().HasBattery && !NesCore.Achievements.AchievementSession.SupportsSystem(NesCore.Systems.ConsoleSystem.GameAndWatch)
            && NesCore.Achievements.AchievementSession.SupportsSystem(NesCore.Systems.ConsoleSystem.PokemonMini));
        {
            // a system with no achievements console id is never looked up (it used to fall through to the NES id and hash)
            var jag = NesCore.Systems.Platforms.Find(AtariCore.JaguarPlatform.Id) ?? NesCore.Systems.Platforms.Register(new AtariCore.JaguarPlatform(), new AtariCore.AtariPlugin().Info, null);
            Check("achievements: the Jaguar (no console id declared) is not supported", !NesCore.Achievements.AchievementSession.SupportsSystem(jag.System), jag.System.ToString());
            var noId = NesCore.Systems.Platforms.All.Where(e => e.Info != null && e.Info.Achievements == null && NesCore.Systems.Platforms.IsPlugin(e.System)).Select(e => e.System).ToList();
            Check("achievements: no NES fallback for PC Engine CD or for platforms without a console id",
                !NesCore.Achievements.AchievementSession.SupportsSystem(NesCore.Systems.ConsoleSystem.PcEngineCd)
                && NesCore.Achievements.AchievementSession.SupportsSystem(NesCore.Systems.ConsoleSystem.Nes)
                && NesCore.Achievements.AchievementSession.SupportsSystem(NesCore.Systems.ConsoleSystem.SuperNes)
                && noId.All(s => !NesCore.Achievements.AchievementSession.SupportsSystem(s)),
                $"{noId.Count} platforms without an id: " + string.Join(", ", noId));
        }
        Check("Game & Watch keys from the NES rows", GwCore.GwNesPad.FromNesPad(NesCore.Controller.A | NesCore.Controller.B | NesCore.Controller.Start | NesCore.Controller.Select | NesCore.Controller.Up, true)
            == (GwCore.GwInputLayout.Action | GwCore.GwInputLayout.Time | GwCore.GwInputLayout.GameA | GwCore.GwInputLayout.GameB | GwCore.GwInputLayout.Up | GwCore.GwInputLayout.Alarm));
        {
            var tq = new NesCore.PortInput { Turbo = NesCore.PortInput.TurboA | NesCore.PortInput.TurboB, Flags = NesCore.PortInput.FlagReset | NesCore.PortInput.FlagMic };
            var on = GwCore.GwNesPad.FromNesPads(tq, 0); var off = GwCore.GwNesPad.FromNesPads(tq, 2);
            int bOn = on.Pad1 | on.Pad2 << 8, bOff = off.Pad1 | off.Pad2 << 8;
            Check("Game & Watch: turbo A autofires Action, turbo B is a held Alarm, reset kept, microphone dropped",
                bOn == (GwCore.GwInputLayout.Action | GwCore.GwInputLayout.Alarm) && bOff == GwCore.GwInputLayout.Alarm && on.Flags == NesCore.PortInput.FlagReset, $"{bOn:X3} {bOff:X3} {on.Flags:X2}");
        }
        string vm = NesCore.NetplaySession.VersionMismatch(NesCore.NetplaySession.ProtocolVersion, NesCore.NetplaySession.ProtocolVersion - 1);
        Check("netplay version message asks for an update", vm.Contains("please update", StringComparison.Ordinal), vm);
    }

    // ------------------------------------------------------------------ Android fast-forward / rewind: hold, slide up to lock
    static void TouchLatchTest()
    {
        var l = new NesAndroid.TouchLatch();
        // hold as before: on while the finger is down, off when it lifts
        l.Down(1, 0.2f, 0.1f);
        Check("latch: press holds", l.Active && !l.Locked);
        Eq("latch: wobble on the button", l.Move(1, -0.5f, 0.6f), NesAndroid.TouchLatch.Change.None);
        l.Up(1);
        Check("latch: lift releases", !l.Active);
        // a finger that lands off the button does nothing, even if it later slides up through it
        l.Down(2, 3f, 0f);
        Eq("latch: down off the button", l.Owner, -1);
        Eq("latch: other finger cannot lock", l.Move(2, 0f, -2f), NesAndroid.TouchLatch.Change.None);
        Check("latch: other finger inactive", !l.Active);
        // sliding off sideways or down releases (as before), never locks
        l.Down(3, 0f, 0f);
        l.Move(3, 2f, 0f);
        Check("latch: slide sideways off releases", !l.Active && !l.Locked);
        l.Up(3);
        l.Down(4, 0f, 0f);
        l.Move(4, 0f, 3f);
        Check("latch: slide down off releases", !l.Active && !l.Locked);
        l.Up(4);
        // slide up: still held on the way (off the circle), locks past LockDistance, stays on after the lift
        l.Down(5, 0f, 0f);
        Eq("latch: part way up", l.Move(5, 0.3f, -1.3f), NesAndroid.TouchLatch.Change.None);
        Check("latch: held part way up", l.Active && !l.Locked);
        Eq("latch: slide up locks", l.Move(5, 0.4f, -1.6f), NesAndroid.TouchLatch.Change.Locked);
        Eq("latch: further up, no second lock", l.Move(5, 0.4f, -3f), NesAndroid.TouchLatch.Change.None);
        l.Up(5);
        Check("latch: locked after lift", l.Active && l.Locked);
        // unlock by a tap on the locked button
        l.Down(6, 0f, 0.3f);
        Check("latch: press on locked is a hold", l.Active && !l.Locked);
        l.Up(6);
        Check("latch: tap unlocks", !l.Active);
        // lock, then press again and slide back down off it: off at once
        l.Down(7, 0f, 0f); l.Move(7, 0f, -2f); l.Up(7);
        l.Down(8, 0.1f, 0.1f);
        l.Move(8, 0f, 2.5f);
        Check("latch: slide back down unlocks", !l.Active && !l.Locked);
        l.Up(8);
        // press on locked, slide up again: stays locked
        l.Down(9, 0f, 0f); l.Move(9, 0f, -2f); l.Up(9);
        l.Down(10, 0f, 0f);
        Eq("latch: re-lock", l.Move(10, 0f, -2f), NesAndroid.TouchLatch.Change.Locked);
        l.Up(10);
        Check("latch: re-locked", l.Locked);
        // the locking finger changes its mind before lifting: back down off the button unlocks
        l.Release();
        l.Down(11, 0f, 0f); l.Move(11, 0f, -2f);
        Eq("latch: same finger slides back", l.Move(11, 0f, 2f), NesAndroid.TouchLatch.Change.Unlocked);
        l.Up(11);
        Check("latch: same finger slide back off", !l.Active);
        // the upward cone is 45 degrees: a mostly sideways slide never locks
        l.Down(12, 0f, 0f);
        l.Move(12, 2.5f, -1.6f);
        Check("latch: diagonal outside the cone releases", !l.Active);
        l.Up(12);
        // multi-touch: other fingers moving (D-pad / A / B) never touch it; a second finger landing on it is ignored while held
        l.Down(13, 0f, 0f);
        l.Down(14, 0.1f, 0f);
        Eq("latch: first finger owns it", l.Owner, 13);
        Eq("latch: other finger's moves ignored", l.Move(20, 0f, -5f), NesAndroid.TouchLatch.Change.None);
        l.Up(14);
        Check("latch: other finger lift ignored", l.Active);
        l.Up(13);
        // cancel keeps a lock, release (menu) drops it
        l.Down(15, 0f, 0f); l.Move(15, 0f, -2f);
        l.Cancel();
        Check("latch: cancel keeps lock", l.Locked && l.Owner == -1);
        l.Release();
        Check("latch: release drops lock", !l.Active);
    }

    // ------------------------------------------------------------------ slowdown indicator
    static void SlowdownTest()
    {
        const long f = 1000; // ticks per second
        var m = new NesCore.Pacing.SlowdownMonitor(f);
        Check("slow: dark at start", !m.AlertActive(0));
        m.OnTime();
        Check("slow: on time stays dark", !m.AlertActive(1) && m.SlowEvents == 0);
        m.Late(100); m.Late(116); m.Late(133);
        Eq("slow: a run of late frames counts once", m.SlowEvents, 1L);
        Check("slow: lit after late", m.AlertActive(500));
        Check("slow: dark 500 ms after the last slip", !m.AlertActive(633));
        m.OnTime(); m.Late(700);
        Eq("slow: a new run counts again", m.SlowEvents, 2L);
        m.Dropped(250.7, 2000);
        Eq("slow: drops", m.DropEvents, 1L);
        Eq("slow: dropped ms", m.DroppedMs, 250L);
        m.Late(2010);
        Eq("slow: a drop ends a run", m.SlowEvents, 3L);
        m.AudioGap(0, 5000);
        Check("slow: no gap, no flash", !m.AlertActive(5000));
        m.AudioGap(2, 5000);
        Eq("slow: audio gaps", m.AudioGaps, 2L);
        Check("slow: gap lights it", m.AlertActive(5001));
        m.Enabled = false;
        Check("slow: switched off", !m.AlertActive(5001));
        Eq("slow: summary", m.Summary, "slowed 3x, dropped 1x (250 ms), audio gaps 2");

        // the mark: 3x3 at the visible top left, scaled with the buffer, clipped
        var o = new NesCore.Display.DisplayOptions();
        Eq("mark: plain frame", NesCore.Display.SlowdownMark.Rect(256, 240, o, 0, 0, 1, 1), new NesCore.Display.IntRect(0, 0, 3, 3));
        o.CropLeft = 8; o.CropTop = 8;
        Eq("mark: cropped frame", NesCore.Display.SlowdownMark.Rect(256, 240, o, 0, 0, 1, 1), new NesCore.Display.IntRect(8, 8, 3, 3));
        Eq("mark: cropped picture (NTSC output)", NesCore.Display.SlowdownMark.Rect(600, 224, o, 8, 8, 600 / 240.0, 1), new NesCore.Display.IntRect(0, 0, 8, 3));
        Eq("mark: HD 4x", NesCore.Display.SlowdownMark.Rect(1024, 960, o, 0, 0, 4, 4), new NesCore.Display.IntRect(32, 32, 12, 12));
        var buf = new uint[256 * 240];
        NesCore.Display.SlowdownMark.Paint(buf, 256, 240, o);
        Check("mark: painted", buf[8 * 256 + 8] == NesCore.Display.SlowdownMark.Argb && buf[10 * 256 + 10] == NesCore.Display.SlowdownMark.Argb
            && buf[11 * 256 + 8] == 0 && buf[8 * 256 + 11] == 0 && buf[7 * 256 + 7] == 0);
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

        // PlayStation memory cards: a game's own .mcr and the shared cards' file sync; a sync of one game takes the shared file too
        string shared = NesCore.MemoryCards.Ps1CardChoice.SharedFile;
        Check("synced: PlayStation cards", SaveSync.IsSyncFile("Crash (USA).mcr") && SaveSync.IsSyncFile(shared) && SaveSync.IsSyncFile("CRASH.MCR"));
        Eq("game of mcr", SaveSync.GameOf("Crash (USA).mcr"), "Crash (USA)");
        string premote = Path.Combine(root, "ps1shared");
        Directory.CreateDirectory(premote);
        var pa = new Device(root, "ps1a");
        var pb = new Device(root, "ps1b");
        pa.Put("Crash (USA).mcr", "card", t0);
        pa.Put(shared, "shared cards", t0);
        pa.Put("Other.sav", "other", t0);
        r = pa.Sync(premote);
        Check("PlayStation cards pushed", r.Pushed.Count == 3 && File.Exists(Path.Combine(premote, shared)) && File.Exists(Path.Combine(premote, "Crash (USA).mcr")), $"pushed {r.Pushed.Count}");
        r = pb.Sync(premote, "Spyro (USA)");
        Check("one game's sync takes the shared cards, not other games' saves", pb.Get(shared) == "shared cards" && pb.Get("Crash (USA).mcr") == null && pb.Get("Other.sav") == null,
            string.Join(", ", r.Pulled));
        r = pb.Sync(premote, "Crash (USA)");
        Check("a game's own cards come with its sync", pb.Get("Crash (USA).mcr") == "card");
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
        Eq("osd lines (the input display is drawn in the picture, not a line)", string.Join("|", l.Select(x => x.Text)), "120|Lag 7");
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
