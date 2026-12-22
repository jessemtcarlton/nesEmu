using System.Diagnostics;
using CommodoreCore;
using NesCore.Systems;

// The compat sweep's runner for the VIC-20 and the C64.
static partial class CompatTest
{
    /// <summary>A VIC-20 / C64 program, cartridge, tape or disk with BeamRacer's firmware (NES_CBM_ROMS: a folder holding the [BIOS]
    /// zips runs the originals instead), PAL by the file name; the script's pad on both joystick ports (A / B fire, Select = SPACE,
    /// Start = RETURN). "basic-error" is BASIC's error message left on the screen (the program did not load or start); "basic-ready" READY. as
    /// the last line on the screen (the program ended or never took over); "jam" a
    /// CPU stopped on a jam opcode.</summary>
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
        var layers = LayerCheck.For(m);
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
                layers?.Before();
                m.RunFrame();
                layers?.After();
                p.After(m.FrameBuffer, m.FrameWidth * m.FrameHeight, m.ReadSamples, true);
                if (m.Cpu.Jammed) { status = "jam"; detail = $"CPU jammed at frame {f} PC=${m.Cpu.PC:X4}"; break; }
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        string screen = CbmTest.Screen(m);
        bool readyLast = screen.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) == "READY.";
        if (status is "ok" or "frozen" && screen.Contains("  ERROR", StringComparison.Ordinal) && screen.Contains("READY.", StringComparison.Ordinal))
        {
            status = "basic-error";
            detail = screen.Split('\n').FirstOrDefault(l => l.Contains("ERROR", StringComparison.Ordinal))?.Trim() ?? "";
        }
        else if (status is "ok" or "frozen" && readyLast)
        {
            // back at READY with nothing else on top: the program ended, broke off or never took over the machine
            status = "basic-ready";
            detail = screen.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && l != "READY.") ?? "";
        }
        return Finish(rom, sysName, hw, m.ContentCrc, m is Vic20 v ? (int)v.Expansion : ((C64)m).Cart?.Hardware ?? -1, status, detail, m.FrameBuffer, m.FrameWidth, m.FrameHeight, p, frames, shots, sw, layers);
    }
}
