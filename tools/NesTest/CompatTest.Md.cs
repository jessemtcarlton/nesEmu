using System.Diagnostics;
using MdCore;

// The compat sweep's runner for the Mega Drive core.
static partial class CompatTest
{
    /// <summary>A Mega Drive or 32X game: the console by the header and the file name (Auto), six-button pads, the compat script's
    /// Start / A / C taps and walking right (<see cref="MdTest.ScriptedInput"/>). "jam" is a 68000 halted by a double bus fault,
    /// "hang" a STOP with every interrupt masked for the last 5 s; "mapper" is the save kind (0 none, 1 odd bytes, 2 even, 3
    /// word, 4 EEPROM) plus 8 for the Super Street Fighter II mapper; 10h for a cartridge with a chip not emulated (Virtua Racing's SVP).</summary>
    static Result RunMd(string rom, int frames, double seconds, string? shots, Stopwatch sw)
    {
        Md md;
        try { md = MdTest.Boot(rom, discard: false); }
        catch (NotSupportedException ex) { return new Result(rom, "MD", "", 0, 0x10, "unsupported", ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
        catch (Exception ex) { return new Result(rom, "MD", "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
        var cart = md.Cart!;
        int kind = (int)cart.Save | (cart.Ssf2Mapper ? 8 : 0);
        string hw = md.RegionName.Replace(' ', '-');
        if (frames <= 0) frames = (int)Math.Round(seconds * md.FrameRate);
        var layers = LayerCheck.For(md);
        var p = new Probe();
        string status = "ok", detail = "";
        int stuckSince = -1;
        try
        {
            for (int f = 0; f < frames; f++)
            {
                md.SetButtons(0, MdTest.ScriptedInput(f));
                layers?.Before();
                md.RunFrame();
                layers?.After();
                p.After(md.FrameBuffer, md.FrameWidth * md.FrameHeight, md.ReadSamples, true);
                if (md.Cpu.Halted) { status = "jam"; detail = $"68000 halted (double bus fault) at frame {f} PC=${md.Cpu.PC:X6}"; break; }
                bool stuck = md.Cpu.Stopped && (md.Cpu.SR & 0x700) == 0x700;
                if (!stuck) stuckSince = -1;
                else if (stuckSince < 0) stuckSince = f;
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        if (status == "ok" && stuckSince >= 0 && frames - stuckSince >= 300) { status = "hang"; detail = $"STOP with interrupts masked since frame {stuckSince} PC=${md.Cpu.PC:X6}"; }
        if (!md.Vdp.DisplayOn) detail = (detail + " display off at end").Trim();
        if (md.Mars is { } mars) detail = (detail + $" 32X mode {mars.Describe().Split(" mode ")[1].Split(' ')[0]} master {mars.Master.PC:X8} slave {mars.Slave.PC:X8}").Trim();
        return Finish(rom, md.Mars != null ? "32X" : "MD", hw, md.ContentCrc, kind, status, detail, md.FrameBuffer, md.FrameWidth, md.FrameHeight, p, frames, shots, sw, layers);
    }
}
