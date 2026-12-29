using NesEmu.Controls;
using NesEmu.Viewers;
using NesCore.Systems;
using NesCore.Inspect;

namespace NesEmu;

// Selftest: every shared viewer opened headlessly on the NES and on a Game Boy, each drawn into a bitmap in the --out folder. The
// viewers are given a few frames to fill; nothing polls screen pixels.
static partial class Program
{
    static int ViewersSelfTest(MainForm form, EmulatorHost host, string? nesRom, string? gbRom, Action<Form, string> shot)
    {
        // an unexpected error during the pass (a UI or emulation thread exception) fails it, whatever the checks said
        _selftestErrors = new();
        try
        {
            int rc = ViewersSelfTestPass(form, host, nesRom, gbRom, shot);
            if (rc == 0 && _selftestErrors.Count > 0) { Console.Error.WriteLine($"selftest: viewers: FAIL no unexpected errors ({_selftestErrors.Count} raised)"); return 32; }
            return rc;
        }
        finally { _selftestErrors = null; }
    }

    static int ViewersSelfTestPass(MainForm form, EmulatorHost host, string? nesRom, string? gbRom, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: viewers: FAIL " + what); } }
        gbRom ??= FindUp(Path.Combine("testroms", "gb", "acid2", "dmg-acid2.gb"));

        if (nesRom != null && File.Exists(nesRom))
        {
            host.Paused = false;
            if (!form.OpenRom(nesRom)) { Console.Error.WriteLine("selftest: viewers: could not open " + nesRom); return 30; }
            Pump(200);
            Check(host.RunningSystem == ConsoleSystem.Nes, "the NES viewers run on the NES");
            Check(form.OtherSystemItemsAvailable == 0, "no other system's menu item is offered on the NES");
            foreach (var item in NesViewerItems) Check(form.SystemItemOffered(item), $"the NES offers {item.Replace("&", "")}");
            ViewerRefreshHoldsLock(host, Check);
            LargeSpaceRefresh(host, Check);
            WindowAcrossScroll(host, Check);
            fail += OpenEachViewer("nes", new (string, Func<ViewerForm>)[]
            {
                ("memory", () => form.ShowMemory()), ("pattern", () => form.ShowPatterns()),
                ("nametable", () => form.ShowNametables()), ("audio", () => form.ShowAudio()),
            }, shot, Check);
        }

        if (gbRom != null && File.Exists(gbRom))
        {
            if (!form.OpenRom(gbRom)) { Console.Error.WriteLine("selftest: viewers: could not open " + gbRom); return 31; }
            Pump(200);
            Check(host.RunningSystem == ConsoleSystem.GameBoy, "the Game Boy viewers run on the Game Boy");
            Check(form.OtherSystemItemsAvailable == 0, "no NES-only item (status, logger) is offered on the Game Boy");
            foreach (var item in new[] { "&Memory Viewer", "&Pattern Tables", "&Nametable (Background) Viewer", "&Audio Viewer", "&Debugger" })
                Check(form.SystemItemOffered(item), $"the Game Boy offers {item.Replace("&", "")}");
            foreach (var item in new[] { "&Code/Data Logger", "CPU / PPU &Status" })
                Check(!form.SystemItemOffered(item), $"the Game Boy does not offer {item.Replace("&", "")}");
            GameBoyCheats(host, Check);
            fail += OpenEachViewer("gb", new (string, Func<ViewerForm>)[]
            {
                ("memory", () => form.ShowMemory()), ("sprites-and-palettes", () => form.ShowPatterns()),
                ("layers", () => form.ShowNametables()), ("sound", () => form.ShowAudio()),
            }, shot, Check);
        }
        if (nesRom != null && File.Exists(nesRom) && gbRom != null && File.Exists(gbRom)) AudioMutesAcrossSystems(form, host, nesRom, gbRom, Check);
        if (nesRom != null && File.Exists(nesRom)) SoloDoesNotTickMutes(form, host, nesRom, Check);
        if (nesRom != null && File.Exists(nesRom)) RestrictionUnticksMutes(form, host, nesRom, Check);
        fail += OtherSystemsViewers(form, host, shot, Check); // Program.ViewersOther.cs
        Console.WriteLine($"selftest: viewers pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 32;
    }

    /// <summary>Tools > Cheats on the Game Boy: the window hints the Game Boy's codes, a GameShark code writes the RAM before each
    /// frame, and removing it leaves the list as it was.</summary>
    static void GameBoyCheats(EmulatorHost host, Action<bool, string> check)
    {
        check(CheatEditing.System(host) == ConsoleSystem.GameBoy && CheatEditing.Unavailable(host) == null, "cheats on the Game Boy: the list reads the Game Boy's codes");
        using (var cf = new CheatsForm(host)) check(cf.CodeTip == NesCore.CheatCodes.Tip(ConsoleSystem.GameBoy), "cheats on the Game Boy: the code box's tip names its formats: " + cf.CodeTip);
        int before = CheatEditing.List(host).Length;
        check(CheatEditing.TryAdd(host, "01A520C0", "selftest gb", out string err), "cheats on the Game Boy: a GameShark code is added " + err);
        var added = CheatEditing.List(host).FirstOrDefault(c => c.Description == "selftest gb");
        if (added == null) return;
        if (!added.Enabled) CheatEditing.SetEnabled(host, added, true);
        Pump(300);
        byte held;
        lock (host.EmuLock) held = host.Core.FindMemory(MemoryKind.Bus)!.Peek(0xC020);
        CheatEditing.Remove(host, added);
        check(held == 0xA5 && CheatEditing.List(host).Length == before, $"cheats on the Game Boy: the code holds C020h (${held:X2}) and is removed");
    }

    /// <summary>A viewer whose refresh records whether EmuLock is held: the core is read only under it (ViewerForm.SafeRefresh).</summary>
    sealed class LockProbe : ViewerForm
    {
        public int Calls;
        public bool Held;
        public LockProbe(EmulatorHost host) : base(host, "Lock probe") { }
        protected override void RefreshView() { Calls++; Held = System.Threading.Monitor.IsEntered(Host.EmuLock); }
    }

    /// <summary>A Memory viewer over a 256 MB space refreshes within the lock's budget: only the rows on screen are copied.</summary>
    static void LargeSpaceRefresh(EmulatorHost host, Action<bool, string> check)
    {
        const int size = 256 << 20;
        var big = new MemorySpace("Synthetic 256 MB", MemoryKind.Other, size, a => (byte)a);
        var v = new MemoryViewerForm(host);
        v.ShowSpacesForTest(new[] { big });
        v.Show(); Pump(50);
        v.SafeRefresh(); // the first refresh may allocate the window's buffers
        long before = GC.GetAllocatedBytesForCurrentThread();
        var times = new double[5];
        for (int t = 0; t < times.Length; t++) { var sw = System.Diagnostics.Stopwatch.StartNew(); v.SafeRefresh(); times[t] = sw.Elapsed.TotalMilliseconds; }
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
        Array.Sort(times);
        double ms = times[2];
        check(ms < 2.0 && alloc < 1 << 20, $"a Memory viewer refresh over a 256 MB space takes {ms:0.00} ms (median of 5 SafeRefresh calls, the lock's wait included) and allocates {alloc:N0} bytes (want < 2 ms, < 1 MB)");
        v.Close(); Pump(20);
    }

    /// <summary>The Memory viewer's window holds the bytes on screen through scrolling and region changes: scrolled to the end of a
    /// 256 MB space and then a smaller one (with no pump between), a list swap while scrolled past the new end, steps across the
    /// window edges both ways, the change fade, and a typed digit whose byte is off screen.</summary>
    static void WindowAcrossScroll(EmulatorHost host, Action<bool, string> check)
    {
        static byte Pat(int a) => (byte)(a ^ (a >> 8) ^ (a >> 16) ^ 0x5A);
        const int bigSize = 256 << 20;
        var big = new MemorySpace("Synthetic 256 MB", MemoryKind.Other, bigSize, a => Pat(a));
        var smallArr = new byte[0x2000];
        for (int i = 0; i < smallArr.Length; i++) smallArr[i] = Pat(i);
        var small = MemorySpace.OfArray("Small", MemoryKind.Other, smallArr);
        var ramArr = new byte[0x4000];
        for (int i = 0; i < ramArr.Length; i++) ramArr[i] = Pat(i);
        var ram = MemorySpace.OfArray("Ram", MemoryKind.Other, ramArr);

        // the on-screen rows that are not held, or hold a byte other than the space's
        static int Mismatches(HexView h, MemorySpace s)
        {
            int bad = 0, first = h.FirstVisibleOffset, last = Math.Min(h.ByteCount, first + h.VisibleByteCount);
            for (int off = first; off < last; off++)
                if (!h.HeldForTest(off, out byte b) || b != s.Peek(off)) bad++;
            return bad;
        }

        var v = new MemoryViewerForm(host);
        v.ShowSpacesForTest(new[] { big, small });
        v.Show(); Pump(50);
        var hex = v.HexForTest;
        hex.GoTo(bigSize - 16);
        int m = Mismatches(hex, big);
        check(m == 0, $"scrolled to the end of 256 MB, every row on screen is held and right ({m} not)");
        // the median of five timed refreshes: one slow refresh on a busy machine is not a slow refresh
        long before = GC.GetAllocatedBytesForCurrentThread();
        var times = new double[5];
        for (int t = 0; t < times.Length; t++) { var sw = System.Diagnostics.Stopwatch.StartNew(); v.SafeRefresh(); times[t] = sw.Elapsed.TotalMilliseconds; }
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
        Array.Sort(times);
        double ms = times[2];
        check(ms < 2.0 && alloc < 1 << 20, $"a refresh at the end of 256 MB holds EmuLock {ms:0.00} ms (median of 5) and allocates {alloc:N0} bytes (want < 2 ms, < 1 MB)");
        v.SelectRegionForTest(1);
        m = Mismatches(hex, small);
        check(m == 0, $"switching to the smaller space while scrolled past its end holds every row on screen, with no pump ({m} not)");
        v.Close(); Pump(20);

        var w = new MemoryViewerForm(host);
        w.ShowSpacesForTest(new[] { big });
        w.Show(); Pump(50);
        var wh = w.HexForTest;
        wh.GoTo(bigSize - 16);
        w.ShowSpacesForTest(new[] { small });
        m = Mismatches(wh, small);
        check(m == 0, $"a list swap to a smaller space, while scrolled past its end, holds every row on screen ({m} not)");
        w.Close(); Pump(20);

        var s = new MemoryViewerForm(host);
        s.ShowSpacesForTest(new[] { big });
        s.Show(); Pump(50);
        var sh = s.HexForTest;
        int badSteps = 0, steps = 0;
        for (int off = 0; off < 0x40000; off += 0x2F0, steps++) { sh.GoTo(off); if (Mismatches(sh, big) > 0) badSteps++; }
        for (int off = 0x40000; off >= 0; off -= 0x2F0, steps++) { sh.GoTo(off); if (Mismatches(sh, big) > 0) badSteps++; }
        check(badSteps == 0, $"stepping the view {steps} times across the window edges, down and up, holds the rows on screen ({badSteps} steps wrong)");
        s.Close(); Pump(20);

        var f = new MemoryViewerForm(host);
        f.ShowSpacesForTest(new[] { ram });
        f.Show(); Pump(50);
        var fh = f.HexForTest;
        fh.GoTo(0x1000);
        ramArr[0x1005] = (byte)~ramArr[0x1005];
        f.SafeRefresh();
        check(fh.FadeForTest(0x1005) == 255, $"a byte changed under the viewer shows the change at full fade ({fh.FadeForTest(0x1005)})");
        fh.ScrollToForTest(fh.FirstVisibleOffset + fh.VisibleByteCount / 2);
        f.SafeRefresh();
        check(fh.FadeForTest(0x1005) == 215, $"after the window moves half a screen the change is at fade 215 ({fh.FadeForTest(0x1005)})");
        try
        {
            fh.GoTo(0x1400);
            fh.TypeForTest('a'); fh.TypeForTest('b');
            check(ramArr[0x1400] == 0xAB, $"two typed digits at offset 1400 write AB there ({ramArr[0x1400]:X2})");
            fh.ScrollToForTest(0x3000);   // the selection (1401) is now off the bytes held
            fh.TypeForTest('c'); fh.TypeForTest('d');
            check(ramArr[0x1401] == 0xCD, $"a digit typed while the selection is off screen is brought back and written ({ramArr[0x1401]:X2})");
        }
        catch (Exception ex) { check(false, "typing into the Memory viewer's window threw " + ex.GetType().Name); }
        f.Close(); Pump(20);
    }

    static void ViewerRefreshHoldsLock(EmulatorHost host, Action<bool, string> check)
    {
        var p = new LockProbe(host);
        p.Show(); Pump(50);
        p.SafeRefresh();
        check(p.Calls > 0 && p.Held, $"a viewer's refresh runs under EmuLock ({p.Calls} refreshes, lock held: {p.Held})");
        p.Close(); Pump(20);
    }

    // the NES's Debug menu items for its viewers (the captions as the menu has them)
    static readonly string[] NesViewerItems =
    {
        "&Memory Viewer", "&Pattern Tables", "&Nametable (Background) Viewer", "&Audio Viewer", "&Debugger", "&Code/Data Logger", "CPU / PPU &Status",
    };

    /// <summary>A viewer open when the system changes closes, and takes its own core's mutes off with it: the NES audio viewer's mute
    /// on the NES, the Game Boy's on the Game Boy (the mute is never left on a core that is not running).</summary>
    static void AudioMutesAcrossSystems(MainForm form, EmulatorHost host, string nesRom, string gbRom, Action<bool, string> check)
    {
        form.OpenRom(nesRom); Pump(200);
        var nes = host.Nes;
        var nesView = form.ShowAudio(); Pump(150);
        host.SetDebugSoundMutes(nes, 1);
        form.OpenRom(gbRom); Pump(300);
        check(nesView.IsDisposed || !nesView.Visible, "the NES audio viewer closes when a Game Boy game opens");
        check(!ChannelMuted(host, nes, 0), "closing the NES audio viewer leaves no mute on the NES (host.Nes.Apu.MuteMask is 0)");

        IConsoleCore gb = host.Core;
        var gbView = form.ShowAudio(); Pump(150);
        host.SetDebugSoundMutes(gb, 1);
        form.OpenRom(nesRom); Pump(300);
        check(gbView.IsDisposed || !gbView.Visible, "the Game Boy audio viewer closes when a NES game opens");
        check(!ChannelMuted(host, gb, 0), "closing the Game Boy audio viewer leaves no mute on the Game Boy");
    }

    /// <summary>Solo on channel 0 mutes the others; the boxes stay as the user set them (no Mute box is ticked from the core), and
    /// unticking Solo leaves the core with no mute.</summary>
    static void SoloDoesNotTickMutes(MainForm form, EmulatorHost host, string nesRom, Action<bool, string> check)
    {
        form.OpenRom(nesRom); Pump(200);
        var nes = host.Nes;
        var v = form.ShowAudio(); Pump(150);
        v.SetSoloForTest(0, true); Pump(200);
        check(CoreMuteMask(host, nes) == 0x3E, $"solo on channel 0 leaves the other five channels muted on the core (mask {CoreMuteMask(host, nes):X2})");
        check(!v.AnyMuteTicked, "solo on channel 0 ticks no Mute box");
        v.SetSoloForTest(0, false); Pump(200);
        check(CoreMuteMask(host, nes) == 0, $"unticking Solo leaves the core with no mute (mask {CoreMuteMask(host, nes):X2})");
        check(!v.AnyMuteTicked && !v.AnySoloTicked, "after unticking Solo no Mute or Solo box is ticked");
        v.Close(); Pump(20);
    }

    /// <summary>A restriction that clears the core's mutes unticks the Audio viewer's Mute boxes (the boxes are the request, the core is not
    /// read back into them when they differ); a later tick is applied again.</summary>
    static void RestrictionUnticksMutes(MainForm form, EmulatorHost host, string nesRom, Action<bool, string> check)
    {
        form.OpenRom(nesRom); Pump(200);
        var nes = host.Nes;
        var v = form.ShowAudio(); Pump(150);
        v.SetMuteForTest(1, true); Pump(200);
        check(CoreMuteMask(host, nes) == 0x02, $"muting channel 1 leaves mask 0x02 on the core (mask {CoreMuteMask(host, nes):X2})");
        lock (host.EmuLock) NesCore.Inspect.DebugMutes.ClearIfRestricted(nes, hardcore: true, netplay: false);
        for (int i = 0; i < 40 && v.AnyMuteTicked; i++) Pump(50); // the viewer unticks on its next refresh, which a fixed pump can miss
        check(!v.AnyMuteTicked, "a restriction that clears the core's mutes unticks the Mute boxes");
        check(CoreMuteMask(host, nes) == 0, $"the restriction leaves the core with no mute (mask {CoreMuteMask(host, nes):X2})");
        v.SetMuteForTest(2, true); Pump(200);
        check(CoreMuteMask(host, nes) == 0x04, $"a tick after the restriction is applied to the core (mask {CoreMuteMask(host, nes):X2}, want 04)");
        v.Close(); Pump(20);
    }

    static int CoreMuteMask(EmulatorHost host, IConsoleCore core)
    {
        int m = 0;
        var snd = (ISoundInspector)InspectTarget.Of(core)!;
        lock (host.EmuLock) for (int c = 0; c < snd.SoundChannelCount; c++) if (snd.SoundChannelMuted(c)) m |= 1 << c;
        return m;
    }

    static bool ChannelMuted(EmulatorHost host, IConsoleCore core, int channel)
    {
        lock (host.EmuLock) return ((ISoundInspector)InspectTarget.Of(core)!).SoundChannelMuted(channel);
    }

    static int OpenEachViewer(string system, (string Name, Func<ViewerForm> Open)[] viewers, Action<Form, string> shot, Action<bool, string> check)
    {
        int fail = 0;
        foreach (var (name, open) in viewers)
        {
            var v = open();
            Pump(150);
            bool shown = v.Visible && !v.IsDisposed;
            check(shown, $"{system} {name} viewer opens");
            v.SafeRefresh();
            check(v.RefreshFailures == 0, $"{system} {name} viewer refreshes without an error ({v.RefreshFailures} failed)");
            shot(v, $"viewer-{system}-{name}");
            if (!shown || v.RefreshFailures != 0) fail++;
            v.Close();
            Pump(20);
        }
        return fail;
    }
}
