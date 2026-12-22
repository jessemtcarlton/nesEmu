using System.Diagnostics;
using MdCore;
using NesCore.Media;

// The compat sweep's runner for Sega CD discs (.cue, .iso, .chd).
static partial class CompatTest
{
    /// <summary>Sets the Sega CD boot ROM for the sweep (--mcdbios): "builtin" (BeamRacer's) or a folder holding the user's
    /// originals (bios_CD_U.bin / bios_CD_E.bin / bios_CD_J.bin, picked by the disc's region). The built-in one is the default.</summary>
    static void SetMcdBios(string bios)
    {
        McdBiosFile.SearchDirs.Clear();
        if (bios.Equals("builtin", StringComparison.OrdinalIgnoreCase)) McdBiosFile.Mode = McdBiosMode.BuiltIn;
        else
        {
            McdBiosFile.SearchDirs.Add(bios);
            McdBiosFile.Mode = McdBiosMode.Original;
        }
    }

    /// <summary>A Sega CD disc with the Mega Drive's compat script (<see cref="MdTest.ScriptedInput"/>). "jam" / "hang" as for
    /// the Mega Drive (the main 68000); the detail gives the BIOS (built-in or the original's CRC), the sub CPU's PC, the time
    /// a frame took and the disc's reads.</summary>
    static Result RunSegaCd(string path, int frames, double seconds, string? shots, Stopwatch sw)
    {
        var md = new Md { DiscardOutput = false, SampleRate = 48000 };
        try
        {
            var disc = CdImage.Open(path);
            try { md.LoadDisc(disc, path); }
            catch { disc.Dispose(); throw; }
        }
        catch (McdBiosMissingException ex) { return new Result(path, "SCD", "", 0, -1, "loadfail", ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new Result(path, "SCD", "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds);
        }
        var mcd = md.Mcd!;
        string hw = md.RegionName.Replace(' ', '-');
        if (frames <= 0) frames = (int)Math.Round(seconds * md.FrameRate);
        var p = new Probe();
        string status = "ok", detail = "";
        int stuckSince = -1;
        var run = Stopwatch.StartNew();
        double worst = 0;
        try
        {
            for (int f = 0; f < frames; f++)
            {
                long t0 = run.ElapsedTicks;
                md.SetButtons(0, MdTest.ScriptedInput(f));
                md.RunFrame();
                double ms = (run.ElapsedTicks - t0) * 1000.0 / Stopwatch.Frequency;
                if (f > 60 && ms > worst) worst = ms;
                p.After(md.FrameBuffer, md.FrameWidth * md.FrameHeight, md.ReadSamples, true);
                if (md.Cpu.Halted) { status = "jam"; detail = $"68000 halted (double bus fault) at frame {f} PC=${md.Cpu.PC:X6}"; break; }
                bool stuck = md.Cpu.Stopped && (md.Cpu.SR & 0x700) == 0x700;
                if (!stuck) stuckSince = -1;
                else if (stuckSince < 0) stuckSince = f;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        if (status == "ok" && stuckSince >= 0 && frames - stuckSince >= 300) { status = "hang"; detail = $"STOP with interrupts masked since frame {stuckSince} PC=${md.Cpu.PC:X6}"; }
        if (!md.Vdp.DisplayOn) detail = (detail + " display off at end").Trim();
        double perFrame = run.Elapsed.TotalMilliseconds / Math.Max(1, p.Frame);
        detail = (detail + FormattableString.Invariant($" bios {(mcd.Bios.Hle ? "built-in" : mcd.Bios.Id.ToString("X8"))} sub PC {mcd.Sub.PC:X6} {perFrame:F2} ms/frame (worst {worst:F1})")).Trim();
        var r = Finish(path, "SCD", hw, md.ContentCrc, 0, status, detail, md.FrameBuffer, md.FrameWidth, md.FrameHeight, p, frames, shots, sw);
        md.CloseDiscs();
        return r;
    }
}
