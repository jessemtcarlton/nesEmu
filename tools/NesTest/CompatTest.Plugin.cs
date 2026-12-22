using System.Diagnostics;
using BeamRacer.Sdk;
using NesCore.Systems;

// The compat sweep's runner for the platforms that go through the registry (the Atari consoles): the game through
// PluginConsoleCore as the apps run it, the compat script's Start / A taps and walking right put on the platform's own buttons by
// their roles (on the 2600: Reset, Fire, Right). "jam" is a CPU that stopped on a jam opcode; "mapper" is the cartridge type the
// platform reports (Atari2600: Scheme2600).
static partial class CompatTest
{
    static Result RunPlugin(string rom, PlatformEntry entry, int frames, double seconds, string? shots, Stopwatch sw)
    {
        string sys = entry.ShortName;
        var core = new PluginConsoleCore(entry) { SampleRate = 48000 };
        try
        {
            byte[] data = File.ReadAllBytes(rom);
            string name = Path.GetFileName(rom);
            if (RomFiles.IsZip(data)) (data, name, _, _) = RomFiles.ExtractRom(data, name, entry.Extensions);
            core.Load(data, name, PluginSettings.Defaults(entry), null, 48000);
        }
        catch (Exception ex) { return new Result(rom, sys, "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
        string hw = core.RegionName.Replace(' ', '-');
        int kind = core.Inner is AtariCore.Atari2600 a ? (int)a.Cart.Scheme : 0;
        if (frames <= 0) frames = (int)Math.Round(seconds * core.FrameRate);
        var layers = LayerCheck.For(core);
        var p = new Probe();
        string status = "ok", detail = "";
        try
        {
            for (int f = 0; f < frames; f++)
            {
                core.ApplyInput(PluginInput(entry, f));
                layers?.Before();
                core.RunFrame();
                layers?.After();
                if (core.Faulted) { status = "exception"; detail = core.FaultMessage ?? ""; break; }
                p.After(core.FrameBuffer, core.FrameWidth * core.FrameHeight, core.ReadSamples, true);
                if (core.Inner is AtariCore.Atari2600 { Cpu.Jammed: true } j) { status = "jam"; detail = $"CPU jammed at frame {f} PC=${j.Cpu.PC:X4}"; break; }
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        if (core.Inner is AtariCore.Atari2600 t) detail = (detail + $" {t.StableLines} lines").Trim();
        return Finish(rom, sys, hw, core.ContentCrc, kind, status, detail, core.FrameBuffer, core.FrameWidth, core.FrameHeight, p, frames, shots, sw, layers);
    }

    /// <summary>Frame <paramref name="f"/> of the sweep's script (<see cref="ScriptedInput"/>) on a plugin platform's first pad.</summary>
    internal static InputFrame PluginInput(PlatformEntry entry, int f)
    {
        byte nes = ScriptedInput(f);
        int std = 0;
        if ((nes & NesCore.Controller.Start) != 0) std |= Platforms.StandardBit(StandardButton.Start);
        if ((nes & NesCore.Controller.A) != 0) std |= Platforms.StandardBit(StandardButton.A);
        if ((nes & NesCore.Controller.Right) != 0) std |= Platforms.StandardBit(StandardButton.Right);
        var frame = new InputFrame();
        uint bits = entry.PortBitsFromStandard(0, std);
        for (int i = 0; i < entry.Layout!.Ports[0].Width; i++) frame[entry.Layout.Ports[0].Offset + i] = (byte)(bits >> (8 * i));
        return frame;
    }
}
