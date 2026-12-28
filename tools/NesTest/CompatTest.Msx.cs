using System.Diagnostics;
using MsxCore;
using NesCore.Systems;

// The compat sweep's runner for the MSX and MSX2.
static partial class CompatTest
{
    /// <summary>An MSX / MSX2 cartridge, tape or disk with BeamRacer's BIOS (MsxTest.Boot: the machine by the folder, the region by
    /// the name); the script's pad on both joystick ports (A / B the triggers, Select = SPACE, Start = RETURN, player 1's
    /// directions also the cursor keys); the digit keys 1 (at 10 s) and 0 (at 15 s), every 30 s, for menus that wait for them. "no-start" is BeamRacer's own start screen left showing (no cartridge, disk or tape
    /// program took over).</summary>
    static Result RunMsx(string rom, int frames, double seconds, string? shots, Stopwatch sw)
    {
        Msx m;
        string sysName = "MSX";
        try
        {
            m = MsxTest.Boot(rom);
            sysName = m.Model == MsxModel.Msx2 ? "MSX2" : "MSX";
        }
        catch (Exception ex) { return new Result(rom, sysName, "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
        string hw = m.RegionName;
        if (frames <= 0) frames = (int)Math.Round(seconds * m.FrameRate);
        var p = new Probe();
        string status = "ok", detail = "";
        var layers = LayerCheck.For(m);
        try
        {
            var kb = m.Input.Keyboard!;
            int one = kb.Find("1")?.Bit ?? -1, zero = kb.Find("0")?.Bit ?? -1;
            for (int f = 0; f < frames; f++)
            {
                var input = new InputFrame();
                byte b = DiffTest.DefaultInput(f);
                input[0] = b; input[1] = b;
                // menus that wait for a digit ("1 PLAYER", "0 START GAME"): 1 at 10 s, 0 at 15 s, every 30 s
                int t = f % 1800;
                if (t is >= 600 and < 606) kb.Set(ref input, one, true);
                if (t is >= 900 and < 906) kb.Set(ref input, zero, true);
                m.ApplyInput(input);
                layers?.Before();
                m.RunFrame();
                layers?.After();
                p.After(m.FrameBuffer, m.FrameWidth * m.FrameHeight, m.ReadSamples, true);
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        if (status is "ok" or "frozen" && MsxTest.OnStartScreen(m)) { status = "no-start"; detail = MsxTest.ScreenLine(m, 2); }
        if (status is "ok" or "frozen" && m.Bios.BasicStopped is { } basicError) { status = "basic-error"; detail = basicError; }
        return Finish(rom, sysName, hw, m.ContentCrc, m.Cart is { } c ? (int)c.Mapper : -1, status, detail, m.FrameBuffer, m.FrameWidth, m.FrameHeight, p, frames, shots, sw, layers);
    }
}
