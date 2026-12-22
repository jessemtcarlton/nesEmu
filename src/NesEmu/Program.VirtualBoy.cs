using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Virtual Boy pass on a small program written here (no game is needed; it goes to the output folder as
    /// vb-selftest.vb): it turns the display on, fills both eyes' frame buffers with different bands and writes the game pak RAM.
    /// Opened through the main window: the anaglyph picture 384x224 drawn wide in the TV frame with the NES-only menus hidden, the
    /// input display, the side-by-side mode at 768x224, a save state, frame rewind, the battery RAM, and the controller setup's
    /// Virtual Boy diagram.
    /// </summary>
    static int VirtualBoySelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: Virtual Boy: FAIL " + what); } }
        string rom = Path.Combine(outDir, "vb-selftest.vb");
        try { File.WriteAllBytes(rom, VbSelfTestRom()); }
        catch (IOException e) { Console.WriteLine("selftest: Virtual Boy pass skipped (" + e.Message + ")"); return 0; }
        _selftestErrors = new();
        form.TestAnswer = _ => true;
        var keepMode = host.VbDisplayModeSetting;
        try
        {
            host.SetVbDisplayMode(StereoView.Anaglyph);
            if (!OpenAndRun(form, host, rom, 120)) { Check(false, "open " + rom); return 61; }
            Check(host.VbActive && host.RunningSystem == ConsoleSystem.VirtualBoy, "the program runs on the Virtual Boy (" + host.RunningSystem + ")");
            Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
            Check(Math.Abs(host.Vb.FrameRate - 50.27) < 0.01, $"frame rate {host.Vb.FrameRate:0.000}");
            var px = form.GameView.CaptureRaw(out int w, out int h);
            PngWriter.Save(Path.Combine(outDir, "vb-raw.png"), px, w, h);
            Check(w == 384 && h == 224, $"picture is 384x224 ({w}x{h})");
            Check(Colours(px) >= 3, $"both eyes' bands show ({Colours(px)} colours)");
            // anaglyph: the left eye's bands in red, the right eye's in cyan (the program gives the eyes different bands)
            Check(px.Any(c => (c >> 16 & 0xFF) > 0 && (c & 0xFFFF) == 0) && px.Any(c => (c >> 16 & 0xFF) == 0 && (c & 0xFF) > 0),
                "red-only (left eye) and cyan-only (right eye) pixels");
            var o = form.GameView.Options.Clone(); o.TvFrame = TvFrameStyle.BlackTv;
            var d = o.ForSystem(ConsoleSystem.VirtualBoy, 384, 224);
            Check(d.ActiveTvFrame == TvFrameStyle.BlackTv && d.SourceWidth == 256 && d.SourceHeight == 224 && Math.Abs(d.SourceStretch - 1.5) < 1e-9
                && Math.Abs(DisplayGeometry.DisplayAspect(d) - 384.0 / 224) < 1e-6, "drawn 384x224 (squeezed, stretched back) in the TV frame");
            shot(form, "vb-main");
            InputDisplayShots(form, host, outDir, "vb", Check);

            // both eyes side by side: twice as wide, at once (no restart)
            host.SetVbDisplayMode(StereoView.SideBySide);
            RunFrames(host, 10);
            px = form.GameView.CaptureRaw(out w, out h);
            PngWriter.Save(Path.Combine(outDir, "vb-sidebyside-raw.png"), px, w, h);
            Check(w == 768 && h == 224, $"side by side is 768x224 ({w}x{h})");
            Check(Math.Abs(DisplayGeometry.DisplayAspect(form.GameView.DrawnOptions) - 768.0 / 224) < 1e-6, "side by side drawn 768 wide");
            shot(form, "vb-sidebyside");
            host.SetVbDisplayMode(StereoView.Anaglyph);
            RunFrames(host, 2);
            VrFeedSelfTest(form, host, outDir, Check);

            host.SaveState(9);
            long saved = host.FrameCounter;
            RunFrames(host, 60);
            host.LoadState(9);
            Check(host.FrameCounter == saved, $"load state restores the frame ({host.FrameCounter} vs {saved})");
            RunFrames(host, 30);
            long now = host.FrameCounter;
            string r = host.FrameRewind();
            Check(r.Length == 0 && host.FrameCounter < now, $"frame rewind steps back ({now} -> {host.FrameCounter}: {r})");
            byte[]? ram;
            lock (host.EmuLock) ram = host.Vb.GetBatteryRam();
            Check(ram is { Length: 8192 } && ram[0] == 0x5A, "the game pak RAM the program wrote is the battery save (8 KB)");

            // the controller setup's drawing of the Virtual Boy pad: every button on it, each box joined to its button
            var dlg = form.ShowControllers(false);
            try
            {
                Pump(300);
                dlg.TestSelectTab(1);
                dlg.TestShowConsole(ConsoleSystem.VirtualBoy);
                dlg.TestHeld = 0x111; // left d-pad up, right d-pad up, A
                Pump(150);
                var dg = dlg.TestDiagram.Diagram;
                Check(dg != null && dg.System == ConsoleSystem.VirtualBoy && dg.Callouts.Count == 14 && dg.Callouts.All(c => !float.IsNaN(c.AnchorX)),
                    "controller diagram: the 14 buttons on the Virtual Boy pad");
                shot(dlg, "controllers-diagram-vb");
                dlg.TestHeld = null;
            }
            finally { dlg.Close(); dlg.Dispose(); }
            Check(_selftestErrors.Count == 0, "no errors");
        }
        finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; host.SetVbDisplayMode(keepMode); }
        Console.WriteLine($"selftest: Virtual Boy pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 63;
    }

    /// <summary>The headset's picture without a headset (no OpenXR, CPU only): a VR feed on the host gets each eye's picture of
    /// the running Virtual Boy program (they differ), saved side by side, and the Android Cardboard view's pre-warped pair made
    /// from them on the CPU (CardboardDistortion.Render, the same maths as its shader) for a 1920x1080 phone, saved as a preview.</summary>
    static void VrFeedSelfTest(MainForm form, EmulatorHost host, string outDir, Action<bool, string> check)
    {
        var feed = new NesCore.Vr.VrFeed { Wanted = true };
        host.VrView = VrViewInfo.From(form.GameView.DrawnOptions, host.FrameSource.Width); // as a VR session hands it over
        host.VrFeed = feed;
        try { RunFrames(host, 4); }
        finally { host.VrFeed = null; host.VrView = null; }
        var pic = new NesCore.Vr.VrPicture();
        bool got = feed.TakeLatest(pic);
        check(got && pic.Stereo && pic.Width == 384 && pic.Height == 224, $"VR feed: both eyes 384x224 ({got}, {pic.Stereo}, {pic.Width}x{pic.Height})");
        if (!got || !pic.Stereo) return;
        int n = pic.Width * pic.Height;
        check(!pic.Left.AsSpan(0, n).SequenceEqual(pic.Right.AsSpan(0, n)), "VR feed: the eyes' pictures differ");
        check(Math.Abs(pic.Aspect - 384.0 / 224) < 0.01, $"VR feed: eye aspect {pic.Aspect:0.000}");
        var sbs = new uint[n * 2];
        NesCore.Display.StereoComposer.Compose(pic.Left.AsSpan(0, n), pic.Right.AsSpan(0, n), pic.Width, pic.Height, StereoView.SideBySide, false, sbs);
        PngWriter.Save(Path.Combine(outDir, "vr-feed-sbs.png"), sbs, pic.Width * 2, pic.Height);
        // a 1920x1080 phone of 440 pixels per inch in a generic Cardboard viewer
        const int W = 1920, H = 1080;
        double ppm = 440 / 0.0254;
        var cb = new NesCore.Vr.CardboardDistortion(NesCore.Vr.CardboardParams.Default, W, H, ppm, ppm);
        var dest = new uint[W * H];
        cb.Render(pic.Left.AsSpan(0, n), pic.Right.AsSpan(0, n), pic.Width, pic.Height, pic.Aspect, 0xFF000000, dest);
        check(dest.Count(c => (c & 0xFFFFFF) != 0) > W * H / 50, "Cardboard preview shows the picture");
        PngWriter.Save(Path.Combine(outDir, "vr-cardboard-preview.png"), dest, W, H);
    }

    /// <summary>A 64 KiB Virtual Boy program (V810 code, encodings from the Sacred Tech Scroll): display on with all three
    /// brightness levels set, both of the left eye's frame buffers filled with bands of the four shades, the right eye's with the
    /// same bands the other way round, 5Ah written to the game pak RAM, then a loop forever.</summary>
    static byte[] VbSelfTestRom()
    {
        var code = new List<ushort>();
        void H(int v) => code.Add((ushort)v);
        void I(int op, int r1, int r2) => H(op << 10 | r2 << 5 | (r1 & 31));
        void II(int op, int imm, int r2) => H(op << 10 | r2 << 5 | (imm & 31));
        void V(int op, int r1, int r2, int imm) { H(op << 10 | r2 << 5 | r1); H(imm & 0xFFFF); }
        void Li(int reg, uint value)
        {
            V(0x2F, 0, reg, (int)(value >> 16) + ((value & 0x8000) != 0 ? 1 : 0)); // movhi
            V(0x28, reg, reg, (int)(value & 0xFFFF));                             // movea
        }
        const int StH = 0x35, StW = 0x37, StB = 0x34, Add = 0x11, Cmp = 0x03;
        II(0x1C, 5, 0); // ldsr r0, PSW
        Li(5, 0x0005F800); // VIP registers
        Li(10, 64);
        V(StH, 5, 10, 0x24); V(StH, 5, 10, 0x26); V(StH, 5, 10, 0x28); // BRTA / BRTB / BRTC
        Li(10, 0x0202);
        V(StH, 5, 10, 0x22); // DPCTRL: SYNCE | DISP
        Li(6, 0x00000000); Li(9, 0x00010000); Li(7, 0x0000E000); Li(8, 0x1B1B1B1B); Li(11, 0xE4E4E4E4); // both frame buffers of each eye (the display alternates them)
        int loop = code.Count;
        V(StW, 6, 8, 0); V(StW, 9, 11, 0);
        II(Add, 4, 6); II(Add, 4, 9);
        I(Cmp, 7, 6);
        H(0x8000 | 10 << 9 | ((loop - code.Count) * 2 & 0x1FF)); // bne loop
        Li(5, 0x06000000); Li(10, 0x5A);
        V(StB, 5, 10, 0); // game pak RAM
        H(0x8000 | 5 << 9); // br to itself
        var rom = new byte[0x10000];
        for (int i = 0; i < code.Count; i++) { rom[i * 2] = (byte)code[i]; rom[i * 2 + 1] = (byte)(code[i] >> 8); }
        // reset vector at FFFFFFF0h (the end of the ROM): jump to the start of the game pak (07000000h)
        var reset = new List<ushort>();
        code = reset;
        Li(1, 0x07000000);
        I(0x06, 1, 0); // jmp [r1]
        for (int i = 0; i < reset.Count; i++) { rom[0xFFF0 + i * 2] = (byte)reset[i]; rom[0xFFF0 + i * 2 + 1] = (byte)(reset[i] >> 8); }
        "BEAMRACER SELFTEST"u8.CopyTo(rom.AsSpan(0x10000 - 0x220));
        return rom;
    }
}
