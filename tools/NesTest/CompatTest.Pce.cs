using System.Diagnostics;
using NesCore.Media;
using PceCore;

// The compat sweep's runner for the PC Engine core.
static partial class CompatTest
{
    /// <summary>A PC Engine or SuperGrafx HuCard (the console by the extension, the region by the file name), the compat script's
    /// Run / I taps and walking right (<see cref="PceTest.ScriptedInput"/>). "mapper" is 0 for a plain card, 1 Street Fighter II's,
    /// 2 Populous's RAM, plus 8 for a bit-reversed (TurboGrafx) image.</summary>
    static Result RunPce(string rom, int frames, double seconds, string? shots, Stopwatch sw)
    {
        Pce pce;
        try { pce = PceTest.Boot(rom, discard: false); pce.DocumentedVpcOrder = DocumentedVpcOrder; }
        catch (Exception ex) { return new Result(rom, "PCE", "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
        var cart = pce.Cart!;
        int kind = (int)cart.Mapper | (cart.WasBitReversed ? 8 : 0);
        string sys = pce.SuperGrafx ? "SGX" : "PCE";
        string hw = pce.RegionName.Replace(' ', '-');
        if (frames <= 0) frames = (int)Math.Round(seconds * pce.FrameRate);
        var p = new Probe();
        string status = "ok", detail = "";
        int lagSince = -1;
        var layers = LayerCheck.For(pce);
        try
        {
            for (int f = 0; f < frames; f++)
            {
                pce.SetButtons(0, PceTest.ScriptedInput(f));
                layers?.Before();
                pce.RunFrame();
                layers?.After();
                p.After(pce.FrameBuffer, pce.FrameWidth * Pce.FrameHeight, pce.ReadSamples, true);
                // a CPU stuck with interrupts masked and no transfer running: the same PC for the last 5 s is reported below
                if (!pce.LagFrame) lagSince = -1;
                else if (lagSince < 0) lagSince = f;
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        if (status == "ok" && lagSince >= 0 && frames - lagSince >= 300 && (pce.Cpu.P & PceCore.HuC6280.FlagI) != 0)
            detail = $"pad not read for {frames - lagSince} frames, interrupts masked, PC=${pce.Cpu.PC:X4}";
        detail = (detail + $" {pce.FrameWidth}x{Pce.FrameHeight}").Trim();
        return Finish(rom, sys, hw, pce.ContentCrc, kind, status, detail, pce.FrameBuffer, pce.FrameWidth, Pce.FrameHeight, p, frames, shots, sw, layers);
    }

    /// <summary>A PC Engine CD-ROM² disc on BeamRacer's System Card with the same script. The detail gives the frames the CD-DA
    /// played, the ADPCM's, the BIOS routines called (! marks the ones the card does not implement) and the drive's commands.</summary>
    static Result RunPceCd(string path, int frames, double seconds, string? shots, Stopwatch sw)
    {
        var pce = new Pce { DiscardOutput = false, SampleRate = 48000 };
        try
        {
            var disc = CdImage.Open(path);
            try { pce.LoadCd(disc, Path.GetFileName(path)); }
            catch { disc.Dispose(); throw; }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new Result(path, "PCECD", "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds);
        }
        var cd = pce.Cd!;
        string hw = pce.RegionName.Replace(' ', '-');
        if (frames <= 0) frames = (int)Math.Round(seconds * pce.FrameRate);
        var p = new Probe();
        string status = "ok", detail = "";
        int cdda = 0, adpcm = 0;
        try
        {
            for (int f = 0; f < frames; f++)
            {
                pce.SetButtons(0, PceTest.ScriptedInput(f));
                pce.RunFrame();
                p.After(pce.FrameBuffer, pce.FrameWidth * Pce.FrameHeight, pce.ReadSamples, true);
                if (cd.Cdda == PceCd.CddaState.Playing) cdda++;
                if (cd.AdpcmPlaying) adpcm++;
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        string commands = string.Join(" ", Enumerable.Range(0, 256).Where(i => cd.DriveCommands[i] > 0).Select(i => $"{i:X2}x{cd.DriveCommands[i]}"));
        detail = (detail + $" {pce.FrameWidth}x{Pce.FrameHeight} cdda {cdda} adpcm {adpcm} PC=${pce.Cpu.PC:X4} bios [{cd.BiosUse()}] drive [{commands}]").Trim();
        var r = Finish(path, "PCECD", hw, pce.ContentCrc, 0, status, detail, pce.FrameBuffer, pce.FrameWidth, Pce.FrameHeight, p, frames, shots, sw);
        pce.CloseCd();
        return r;
    }
}
