using System.Diagnostics;
using AtariCore;

// The compat sweep's runner for the Atari 400/800/XL/XE.
static partial class CompatTest
{
    /// <summary>An Atari computer disk, tape, program or cartridge on the 800XL with BeamRacer's OS, PAL by the file name; the
    /// script's pad on both joysticks (A / B fire, Select = SELECT, Start = START). "memo-pad" is the built-in OS's start-up
    /// screen left showing (nothing booted); "jam" a CPU stopped on a jam opcode.</summary>
    static Result RunA8(string rom, int frames, double seconds, string? shots, Stopwatch sw)
    {
        Atari8 m;
        try { m = BootA8(rom); }
        catch (Exception ex) { return new Result(rom, "A8", "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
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
                ((NesCore.Systems.IConsoleCore)m).RunFrame();
                layers?.After();
                p.After(m.FrameBuffer, m.FrameWidth * m.FrameHeight, m.ReadSamples, true);
                if (m.Cpu.Jammed) { status = "jam"; detail = $"CPU jammed at frame {f} PC=${m.Cpu.PC:X4}"; break; }
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        if (status == "ok" && m.InMemoPad)
        { status = "memo-pad"; detail = "nothing booted"; }
        return Finish(rom, "A8", m.RegionName, m.ContentCrc, (int)(m.Cart?.Type ?? 0), status, detail, m.FrameBuffer, m.FrameWidth, m.FrameHeight, p, frames, shots, sw, layers);
    }

    internal static Atari8 BootA8(string rom)
    {
        var content = Atari8Content.Open(File.ReadAllBytes(rom), rom);
        var m = new Atari8(Atari8Model.Xl, Atari8Content.IsPalName(rom)) { SampleRate = 48000 };
        content.LoadInto(m);
        return m;
    }
}
