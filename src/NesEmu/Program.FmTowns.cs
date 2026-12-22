using FmTownsCore;
using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's FM Towns pass, run only when FMTOWNS_ROMS names the user's ROM set (a folder or zip: BeamRacer has no FM
    /// Towns boot ROM of its own, and no ROMs are part of the repository): a blank 2HD floppy image written here, opened through
    /// the main window; the boot ROM's start-up picture, the per-system menus, and a save state. The ROM set stays in use for
    /// the Close game pass, which reopens this game.
    /// </summary>
    static int FmTownsSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        string? romsPath = Environment.GetEnvironmentVariable("FMTOWNS_ROMS");
        if (string.IsNullOrEmpty(romsPath)) { Console.WriteLine("selftest: fmtowns pass skipped (set FMTOWNS_ROMS to the ROM set)"); return 0; }
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: fmtowns: FAIL " + what); } }
        var roms = TownsRoms.Read(romsPath);
        if (roms == null) { Check(false, "no fmt_sys.rom, fmt_dos.rom and fmt_fnt.rom in " + romsPath); return 95; }
        host.TownsRomsFor = () => roms;
        string disk = Path.Combine(outDir, "blank.hdm");
        File.WriteAllBytes(disk, new byte[77 * 2 * 8 * 1024]); // 2HD: 77 cylinders, 2 sides, 8 sectors of 1024 bytes
        try
        {
            _selftestErrors = new();
            if (!OpenAndRun(form, host, disk, 240)) { Check(false, "open " + disk); return 96; }
            Check(host.RunningSystem == ConsoleSystem.FmTowns && host.Towns != null, "the floppy runs on the FM Towns");
            Check(SystemMenusScoped(form, host, out var scopeWhy), "fmtowns: " + scopeWhy); // Program.CloseGame.cs
            // the core's own picture (the window's front holds it narrowed to 256 wide; the 640-wide one goes through the HD path)
            var t = host.Towns!;
            int pw = t.FrameWidth, ph = t.FrameHeight;
            var px = t.FrameBuffer.AsSpan(0, pw * ph).ToArray();
            PngWriter.Save(Path.Combine(outDir, "fmtowns-raw.png"), px, pw, ph);
            Check(pw >= 640 && ph >= 400 && Colours(px) >= 2, $"the boot ROM's picture {pw}x{ph} with {Colours(px)} colours");
            var front = form.GameView.CaptureRaw(out int fw, out int fh);
            Check(Colours(front) >= 2, $"the window's picture {fw}x{fh} with {Colours(front)} colours");
            shot(form, "fmtowns-main");
            host.SaveState(9);
            long saved = host.FrameCounter;
            RunFrames(host, 60);
            host.LoadState(9);
            Check(host.FrameCounter == saved, "load state restores the frame");
            Check(_selftestErrors.Count == 0, "no errors");
        }
        finally { _selftestErrors = null; host.Paused = true; }
        Console.WriteLine($"selftest: fmtowns pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 97;
    }
}
