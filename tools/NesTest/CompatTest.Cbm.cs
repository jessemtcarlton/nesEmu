using System.Diagnostics;
using CommodoreCore;
using NesCore.Systems;

// The compat sweep's runner for the VIC-20 and the C64.
static partial class CompatTest
{
    /// <summary>A VIC-20 / C64 program, cartridge, tape or disk with BeamRacer's firmware (NES_CBM_ROMS: a folder holding the [BIOS]
    /// zips runs the originals instead), PAL by the file name; the script's pad on both joystick ports (A / B fire, Select =
    /// SPACE, Start = RETURN). The C64's port 1 shares CIA 1's lines with the keyboard, so the stick held right there types "2" (fire a
    /// shifted space) as on the original: READY. followed only by that still counts as READY. last. "basic-error" is BASIC's error message left on the screen (the program did not load or start); "basic-ready" READY. as
    /// the last line on the screen (the program ended or never took over) even after the harness typed RUN and ran 10 s more (a program
    /// that starts with RUN is "ok"); "utility" READY. from a BASIC extension, freezer or other utility, where READY is what it shows
    /// (the No-Intro "(Program)" tag, or a freezer / utility cartridge type); "jam" a CPU stopped on a jam opcode.</summary>
    static Result RunCbm(string rom, int frames, double seconds, string? shots, Stopwatch sw)
    {
        CbmMachine m;
        string sysName = "CBM";
        try
        {
            var sys = RomFiles.Detect(rom);
            sysName = sys == ConsoleSystem.Vic20 ? "VIC20" : "C64";
            CbmRoms? originals = null;
            if (Environment.GetEnvironmentVariable("NES_CBM_ROMS") is { Length: > 0 } dir)
                originals = CbmRomFiles.Read(Path.Combine(dir, sys == ConsoleSystem.Vic20 ? @"Commodore - VIC-20\[BIOS] Commodore VIC-20 (USA).zip" : @"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip"),
                    sys == ConsoleSystem.Vic20 ? CbmKind.Vic20 : CbmKind.C64, Path.Combine(dir, @"Commodore - 64\[BIOS] Commodore 1541 (World) (R2).zip"));
            m = CbmTest.Boot(rom, originals != null ? CbmFirmwareChoice.Original : CbmFirmwareChoice.BuiltIn, originals);
        }
        catch (Exception ex) { return new Result(rom, sysName, "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
        string hw = m.RegionName;
        if (frames <= 0) frames = (int)Math.Round(seconds * m.FrameRate);
        var p = new Probe();
        string status = "ok", detail = "";
        try
        {
            for (int f = 0; f < frames; f++)
            {
                var input = new NesCore.Systems.InputFrame();
                byte b = DiffTest.DefaultInput(f);
                input[0] = b; input[1] = b;
                m.ApplyInput(input);
                m.RunFrame();
                p.After(m.FrameBuffer, m.FrameWidth * m.FrameHeight, m.ReadSamples, true);
                if (m.Cpu.Jammed) { status = "jam"; detail = $"CPU jammed at frame {f} PC=${m.Cpu.PC:X4}"; break; }
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        string screen = CbmTest.Screen(m);
        bool readyLast = ReadyLast(screen);
        int total = frames;
        if (status is "ok" or "frozen" && readyLast && !screen.Contains("  ERROR", StringComparison.Ordinal) && !IsUtility(rom, m))
        {
            // READY. with no error: a program that waits for RUN (or never took over). Clear what the stick typed (CLR through the keyboard
            // buffer, 0277h with its count in C6h on both machines), type RUN, keep the script going 10 s on port 2 alone, look again
            m.Ram[0x0277] = 0x93; m.Ram[0xC6] = 1;
            for (int f = 0; f < 5; f++) { m.ApplyInput(new NesCore.Systems.InputFrame()); m.RunFrame(); }
            m.AutoType("RUN\r");
            int more = (int)Math.Round(10 * m.FrameRate);
            try
            {
                for (int f = frames; f < frames + more; f++)
                {
                    var input = new NesCore.Systems.InputFrame();
                    byte b = DiffTest.DefaultInput(f);
                    input[0] = b;
                    m.ApplyInput(input);
                    m.RunFrame();
                    p.After(m.FrameBuffer, m.FrameWidth * m.FrameHeight, m.ReadSamples, true);
                    if (m.Cpu.Jammed) { status = "jam"; detail = $"CPU jammed at frame {f} PC=${m.Cpu.PC:X4} (after RUN)"; break; }
                }
            }
            catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
            total = frames + more;
            screen = CbmTest.Screen(m);
            readyLast = ReadyLast(screen);
            if (status is "ok" or "frozen" && !readyLast && !screen.Contains("  ERROR", StringComparison.Ordinal)) { status = "ok"; detail = "started with RUN"; }
        }
        if (status is "ok" or "frozen" && screen.Contains("  ERROR", StringComparison.Ordinal) && screen.Contains("READY.", StringComparison.Ordinal))
        {
            status = "basic-error";
            detail = screen.Split('\n').FirstOrDefault(l => l.Contains("ERROR", StringComparison.Ordinal))?.Trim() ?? "";
        }
        else if (status is "ok" or "frozen" && readyLast && IsUtility(rom, m))
        {
            status = "utility";
            detail = "READY. (a BASIC extension or utility)";
        }
        else if (status is "ok" or "frozen" && readyLast)
        {
            // back at READY with nothing else on top: the program ended, broke off or never took over the machine
            status = "basic-ready";
            detail = screen.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && l != "READY.") ?? "";
        }
        return Finish(rom, sysName, hw, m.ContentCrc, m is Vic20 v ? (int)v.Expansion : ((C64)m).Cart?.Hardware ?? -1, status, detail, m.FrameBuffer, m.FrameWidth, m.FrameHeight, p, total, shots, sw);
    }

    static bool ReadyLast(string screen)
    {
        // READY. on the last line, or followed only by what joystick 1 types on the C64 ("2", and "#" for a shifted space)
        var lines = screen.Split('\n').Select(l => l.Trim()).ToList();
        int i = lines.FindLastIndex(l => l == "READY.");
        return i >= 0 && lines.Skip(i + 1).All(l => l.All(c => c is '2' or ' ' or '#'));
    }

    /// <summary>A program whose READY. is what it is meant to show: a C64 cartridge of a freezer / utility hardware type from the .crt
    /// type list (Action Replay 1, KCS Power Cartridge 2, Final Cartridge III 3, Atomic Power 9, Epyx FastLoad 10, Final Cartridge 13,
    /// Super Snapshot 5 20), or a "(Program)" title of a family that extends BASIC or the loader and comes up at READY (fast loaders,
    /// BASIC extensions, languages, monitors started from BASIC). Other "(Program)" titles show their own screen and are judged as
    /// games are.</summary>
    static bool IsUtility(string rom, CbmMachine m)
    {
        if (m is C64 { Cart.Hardware: 1 or 2 or 3 or 9 or 10 or 13 or 20 }) return true;
        string name = Path.GetFileName(rom);
        return name.Contains("(Program)", StringComparison.Ordinal) && UtilityFamilies.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase));
    }

    static readonly string[] UtilityFamilies =
    [
        "Final Cartridge", "Action Replay", "Super Snapshot", "Fast Load", "Quickload", "Speedsaver", "Warp Speed", "Disk Booster", "Hypra-Disk",
        "Simons' BASIC", "Super Expander", "ExBASIC", "BASIC V", "BASIC 4", "Combasic", "Magic Formel", "FORTH", "COMAL", "Toolkit",
        "Programmer's Aid", "64MON", "VicTool", "Cassette Turbo", "VC Extra",
    ];
}
