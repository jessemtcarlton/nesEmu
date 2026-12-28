using System.Diagnostics;
using MsxCore;
using NesCore;
using NesCore.Systems;

// The compat sweep's runner for the MSX and MSX2.
static partial class CompatTest
{
    /// <summary>An MSX / MSX2 cartridge, tape or disk with BeamRacer's BIOS (MsxTest.Boot: the machine by the folder, the region by
    /// the name); the script's pad on both joystick ports (A / B the triggers, Select = SPACE, Start = RETURN, player 1's
    /// directions also the cursor keys) and the keys of <see cref="MsxScript"/>. "no-start" is BeamRacer's own start screen left showing (no cartridge, disk or tape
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
            for (int f = 0; f < frames; f++)
            {
                var input = MsxScript(m, f);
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

    /// <summary>The sweep's input for frame <paramref name="f"/>: the default pad script on both joystick ports; the digit keys 1
    /// (at 10 s) and 0 (at 15 s), for menus that wait for a digit ("1 PLAYER", "0 START GAME"), and the space bar ("PUSH SPACE
    /// KEY", the BIOS's trigger 0) at 20 s and 25 s, every 30 s (msxshot --press uses it too).</summary>
    internal static InputFrame MsxScript(Msx m, int f)
    {
        var input = new InputFrame();
        byte b = DiffTest.DefaultInput(f);
        int t = f % 1800;
        if (t is >= 1200 and < 1206 or >= 1500 and < 1506) b |= Controller.Select;
        input[0] = b; input[1] = b;
        var kb = m.Input.Keyboard!;
        if (t is >= 600 and < 606 && kb.Find("1") is { } one) kb.Set(ref input, one.Bit, true);
        if (t is >= 900 and < 906 && kb.Find("0") is { } zero) kb.Set(ref input, zero.Bit, true);
        return input;
    }
}
