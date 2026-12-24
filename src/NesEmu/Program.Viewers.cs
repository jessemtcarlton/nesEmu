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
            Check(form.OtherSystemItemsAvailable == 0, "no NES-only item (debugger, status, logger) is offered on the Game Boy");
            foreach (var item in new[] { "&Memory Viewer", "&Pattern Tables", "&Nametable (Background) Viewer", "&Audio Viewer" })
                Check(form.SystemItemOffered(item), $"the Game Boy offers {item.Replace("&", "")}");
            foreach (var item in new[] { "&Debugger", "&Code/Data Logger", "CPU / PPU &Status" })
                Check(!form.SystemItemOffered(item), $"the Game Boy does not offer {item.Replace("&", "")}");
            fail += OpenEachViewer("gb", new (string, Func<ViewerForm>)[]
            {
                ("memory", () => form.ShowMemory()), ("sprites-and-palettes", () => form.ShowPatterns()),
                ("layers", () => form.ShowNametables()), ("sound", () => form.ShowAudio()),
            }, shot, Check);
        }
        if (nesRom != null && File.Exists(nesRom) && gbRom != null && File.Exists(gbRom)) AudioMutesAcrossSystems(form, host, nesRom, gbRom, Check);
        if (nesRom != null && File.Exists(nesRom)) SoloDoesNotTickMutes(form, host, nesRom, Check);
        if (nesRom != null && File.Exists(nesRom)) RestrictionUnticksMutes(form, host, nesRom, Check);
        Console.WriteLine($"selftest: viewers pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 32;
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
        v.SafeRefresh(); // the first refresh may allocate the window's buffers; the second is the one measured
        long before = GC.GetAllocatedBytesForCurrentThread();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        v.SafeRefresh();
        double ms = sw.Elapsed.TotalMilliseconds;
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
        check(ms < 2.0 && alloc < 1 << 20, $"a Memory viewer refresh over a 256 MB space holds EmuLock {ms:0.00} ms and allocates {alloc:N0} bytes (want < 2 ms, < 1 MB)");
        v.Close(); Pump(20);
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
        Pump(200);
        check(!v.AnyMuteTicked, "a restriction that clears the core's mutes unticks the Mute boxes");
        check(CoreMuteMask(host, nes) == 0, $"the restriction leaves the core with no mute (mask {CoreMuteMask(host, nes):X2})");
        v.SetMuteForTest(2, true); Pump(200);
        check(CoreMuteMask(host, nes) == 0x04, $"a tick after the restriction is applied to the core (mask {CoreMuteMask(host, nes):X2}, want 04)");
        v.Close(); Pump(20);
    }

    static int CoreMuteMask(EmulatorHost host, IConsoleCore core)
    {
        int m = 0;
        lock (host.EmuLock) for (int c = 0; c < ((ISoundInspector)core).SoundChannelCount; c++) if (((ISoundInspector)core).SoundChannelMuted(c)) m |= 1 << c;
        return m;
    }

    static bool ChannelMuted(EmulatorHost host, IConsoleCore core, int channel)
    {
        lock (host.EmuLock) return ((ISoundInspector)core).SoundChannelMuted(channel);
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
