using GwCore;
using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Game &amp; Watch pass on a small SM510 program written here (no game is needed; it goes to the output folder
    /// as gw-selftest.bin): it fills the LCD's two display files with ones and loops. Opened through the main window by its
    /// content (a .bin with the dumps' page layout): the 288x152 segment grid squeezed and stretched back with square pixels and
    /// no frame, the NES-only menus hidden, no battery save, the input display, a save state, frame rewind, the Game &amp; Watch
    /// keys from the NES rows, and the controller setup's Game &amp; Watch diagram.
    /// </summary>
    static int GameAndWatchSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: Game & Watch: FAIL " + what); } }
        string rom = Path.Combine(outDir, "gw-selftest.bin");
        try { File.WriteAllBytes(rom, GwSelfTestRom()); }
        catch (IOException e) { Console.WriteLine("selftest: Game & Watch pass skipped (" + e.Message + ")"); return 0; }
        _selftestErrors = new();
        form.TestAnswer = _ => true;
        try
        {
            Check(RomFiles.Detect(rom) == ConsoleSystem.GameAndWatch, "the .bin is recognised as a Game & Watch program by its layout");
            if (!OpenAndRun(form, host, rom, 120)) { Check(false, "open " + rom); return 69; }
            Check(host.GwActive && host.RunningSystem == ConsoleSystem.GameAndWatch, "the program runs on the Game & Watch (" + host.RunningSystem + ")");
            Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
            Check(Math.Abs(host.Gw.FrameRate - 64) < 1e-9 && host.Gw.Chip == GwChip.Sm510, $"frame rate {host.Gw.FrameRate:0.000} on the SM510");
            var px = form.GameView.CaptureRaw(out int w, out int h);
            PngWriter.Save(Path.Combine(outDir, "gw-raw.png"), px, w, h);
            Check(w == Gw.FrameWidth && h == Gw.FrameHeight, $"picture is {Gw.FrameWidth}x{Gw.FrameHeight} ({w}x{h})");
            int dark = px.Count(c => (c & 0xFF) < 0x60);
            Check(Colours(px) >= 2 && dark > 500, $"the lit display files show dark segments ({Colours(px)} colours, {dark} dark pixels)");
            var drawn = form.GameView.DrawnOptions;
            Check(drawn.ActiveTvFrame == TvFrameStyle.None && drawn.Aspect == AspectMode.Square && drawn.SourceWidth == 256 && drawn.SourceHeight == Gw.FrameHeight
                && Math.Abs(DisplayGeometry.DisplayAspect(drawn) - (double)Gw.FrameWidth / Gw.FrameHeight) < 1e-6,
                $"drawn {Gw.FrameWidth}x{Gw.FrameHeight} (squeezed, stretched back), square pixels, no frame ({drawn.ActiveTvFrame}, {drawn.SourceWidth}x{drawn.SourceHeight})");
            Check(!host.Gw.HasBattery && host.Gw.GetBatteryRam() == null, "no battery save");
            shot(form, "gw-main");
            InputDisplayShots(form, host, outDir, "gw", Check);

            host.SaveState(9);
            long saved = host.FrameCounter;
            RunFrames(host, 60);
            host.LoadState(9);
            Check(host.FrameCounter == saved, $"load state restores the frame ({host.FrameCounter} vs {saved})");
            RunFrames(host, 30);
            long now = host.FrameCounter;
            string r = host.FrameRewind();
            Check(r.Length == 0 && host.FrameCounter < now, $"frame rewind steps back ({now} -> {host.FrameCounter}: {r})");

            // the keys from the NES rows: A = Action, B = Time, Start = Game A, Select = Game B, Turbo B = Alarm (never autofire)
            var q = new NesCore.PortInput { Pad1 = (byte)(NesCore.Controller.A | NesCore.Controller.Start | NesCore.Controller.Left), Turbo = NesCore.PortInput.TurboB };
            var k = GwNesPad.FromNesPads(q, 0);
            int bits = k.Pad1 | (k.Pad2 << 8);
            Check(bits == (GwInputLayout.Action | GwInputLayout.GameA | GwInputLayout.Left | GwInputLayout.Alarm), $"NES A + Start + Left + Turbo B = Action, Game A, Left, Alarm ({bits:X3})");

            // the controller setup's drawing: the NES rows under the Game & Watch's names, turbo Action beside the drawing
            var dlg = form.ShowControllers(false);
            try
            {
                Pump(300);
                dlg.TestSelectTab(1);
                dlg.TestShowConsole(ConsoleSystem.GameAndWatch);
                dlg.TestHeld = 0x91; // Up, A (Action), Start (Game A)
                Pump(150);
                var dg = dlg.TestDiagram.Diagram;
                Check(dg != null && dg.System == ConsoleSystem.GameAndWatch && dg.Callouts.Count == 10
                    && dg.Callouts.Count(c => !float.IsNaN(c.AnchorX)) == 9 && dg.Callouts.Any(c => c.Name == "Alarm") && dg.Callouts.Any(c => c.Name == "Game A"),
                    "controller diagram: the movement keys, Action, Time, Game A, Game B and Alarm on the Game & Watch");
                shot(dlg, "controllers-diagram-gw");
                dlg.TestHeld = null;
            }
            finally { dlg.Close(); dlg.Dispose(); }
            Check(_selftestErrors.Count == 0, "no errors");
        }
        finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; }
        Console.WriteLine($"selftest: Game & Watch pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 71;
    }

    /// <summary>A 4 KiB SM510 program (encodings from Sharp's SM510 instruction table, laid out along the page counter's step order
    /// like the dumps): from the ACL address (Pu 3, PM 7, PL 0) it stores Fh in every word of display file 6 and then file 7
    /// (LBL, LAX, EXCI until it skips at BL = Fh, T back), then jumps to itself forever.</summary>
    static byte[] GwSelfTestRom()
    {
        var rom = new byte[Gw.Sm510RomSize];
        const int page = (3 * 16) + 7;
        int pl = 0;
        void B(params int[] bytes) { foreach (int v in bytes) { rom[(page * 64) + pl] = (byte)v; pl = GwCpu.NextStep(pl); } }
        foreach (int file in new[] { 0x60, 0x70 })
        {
            B(0x5F, file);          // LBL: BM = file, BL = 0
            int loop = pl;
            B(0x2F);                // LAX Fh
            B(0x14);                // EXCI 0: M = Acc, BL + 1, skip at the wrap
            B(0x80 | loop);         // T loop
        }
        int self = pl;
        B(0x80 | self);             // T self
        return rom;
    }
}
