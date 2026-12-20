using NesCore;
using NesCore.Display;
using NesCore.Scripting;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// Selftest: the input display on the GPU for the running system, text and diagram, with a few buttons held on player 1 (and
    /// player 2 where the console has one): 1280x720 shots, and where the CPU-rasterized display is opaque the GPU capture shows
    /// exactly it (the GPU and the CPU paths draw the same overlay). Paused, nothing is applied to the game; the user's look and
    /// the held buttons are put back afterwards.
    /// </summary>
    static int InputDisplayShots(MainForm form, EmulatorHost host, string outDir, string name, Action<bool, string> check)
    {
        var view = form.GameView;
        if (!view.GpuActive) { Console.WriteLine("selftest: input display shots skipped (no Direct3D)"); return 0; }
        var core = host.Core;
        if (core == null) return 0;
        bool wasPaused = host.Paused, wasOn = host.InputDisplay.UserEnabled;
        var keep = host.InputDisplay.Options;
        host.Paused = true;
        Pump(100);
        var layout = core.Input;
        int ports = Math.Min(2, layout.Ports.Count);
        var before = new uint[ports];
        try
        {
            for (int p = 0; p < ports; p++)
            {
                before[p] = core.GetPortButtons(p);
                // player 1: Up and A (and L where there is one); player 2: B and Start
                var names = layout.Ports[p].Buttons;
                uint m = 0;
                foreach (var b in p == 0 ? new[] { "Up", "A", "L" } : ["B", "Start"])
                {
                    int i = -1;
                    for (int k = 0; k < names.Count; k++) if (string.Equals(names[k], b, StringComparison.OrdinalIgnoreCase)) i = k;
                    if (i >= 0) m |= 1u << i;
                }
                core.SetPortButtons(p, m);
            }
            host.InputDisplay.UserEnabled = true;
            foreach (var mode in new[] { InputDisplayMode.Text, InputDisplayMode.Diagram })
            {
                host.InputDisplay.Options = InputDisplayOptions.Default with { Mode = mode };
                var o = view.DrawnOptions.Clone();
                o.Filter = FilterMode.Nearest;
                var with = view.CaptureGpuView(o, 1280, 720, inputDisplay: true);
                var frame = host.InputDisplay.Frame(core, o);
                check(with != null && !frame.IsEmpty, $"{name} {mode}: captured with the input display");
                if (with == null || frame.IsEmpty) continue;
                string file = $"inputdisplay-{name}-{mode.ToString().ToLowerInvariant()}.png";
                PngWriter.Save(Path.Combine(outDir, file), with, 1280, 720);
                var cpu = new uint[1280 * 720];
                OverlayRenderer.Render(frame, OverlayView.From(o, 1280, 720), cpu);
                int opaque = 0, same = 0, cyan = 0;
                for (int i = 0; i < cpu.Length; i++)
                {
                    if (cpu[i] >> 24 != 255) continue;
                    opaque++;
                    uint a = cpu[i], b = with[i];
                    if (Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) <= 2 && Math.Abs((int)(a >> 8 & 0xFF) - (int)(b >> 8 & 0xFF)) <= 2 && Math.Abs((int)(a >> 16 & 0xFF) - (int)(b >> 16 & 0xFF)) <= 2) same++;
                    if ((a & 0xFFFFFF) == (NesCore.Branding.Theme.Cyan & 0xFFFFFF)) cyan++;
                }
                Console.WriteLine($"selftest: {file}: {same}/{opaque} opaque pixels as the CPU draws them, {cyan} lit");
                check(opaque > 100 && same >= opaque * 99 / 100, $"{name} {mode}: GPU matches the CPU overlay ({same}/{opaque})");
                check(cyan > 0, $"{name} {mode}: held buttons lit");
                var without = view.CaptureGpuView(o, 1280, 720);
                check(without != null && !without.AsSpan().SequenceEqual(with), $"{name} {mode}: drawn only when asked (screenshots and recordings leave it out)");
            }
        }
        finally
        {
            for (int p = 0; p < ports; p++) core.SetPortButtons(p, before[p]);
            host.InputDisplay.Options = keep;
            host.InputDisplay.UserEnabled = wasOn;
            host.Paused = wasPaused;
        }
        return 0;
    }
}
