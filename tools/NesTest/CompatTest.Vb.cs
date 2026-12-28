using System.Diagnostics;
using NesCore.Systems;
using VbCore;

// The compat sweep's runner for the Virtual Boy.
static partial class CompatTest
{
    /// <summary>A Virtual Boy game with the vbtest script (<see cref="VbTest.ScriptedInput"/>); the picture checked is the left
    /// eye's, as <see cref="IConsoleCore.FrameBuffer"/> gives it.</summary>
    static Result RunVb(string rom, int frames, double seconds, string? shots, Stopwatch sw)
    {
        var vb = new Vb();
        try { vb.Load(VbTest.ReadRom(rom)); }
        catch (Exception ex) { return new Result(rom, "VB", "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
        IConsoleCore core = vb;
        if (frames <= 0) frames = (int)Math.Round(seconds * vb.FrameRate);
        var p = new Probe();
        string status = "ok", detail = "";
        var layers = LayerCheck.For(vb);
        try
        {
            for (int f = 0; f < frames; f++)
            {
                vb.Buttons = VbTest.ScriptedInput(f);
                layers?.Before();
                vb.RunFrame();
                layers?.After();
                p.After(core.FrameBuffer, core.FrameWidth * core.FrameHeight, vb.ReadSamples, true);
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        return Finish(rom, "VB", "", vb.ContentCrc, -1, status, detail, core.FrameBuffer, core.FrameWidth, core.FrameHeight, p, frames, shots, sw, layers);
    }
}
