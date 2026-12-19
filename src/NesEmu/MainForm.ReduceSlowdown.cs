using NesCore;

namespace NesEmu;

public sealed partial class MainForm
{
    /// <summary>Emulation &gt; Speed &gt; Reduce slowdown (Off, Adaptive, fixed amounts); see NesCore/Nes.Slowdown.cs.</summary>
    ToolStripMenuItem BuildReduceSlowdownMenu()
    {
        var menu = new ToolStripMenuItem("Reduce slo&wdown")
        {
            ToolTipText = "Gives games extra processing time so they slow down less than on a real NES. The picture, music and frame rate are unchanged.\n"
                + "Adaptive adds time only while a game is slowing down; the fixed amounts add it to every frame.\n"
                + "Off for netplay, movies, the TAS editor and hardcore achievements.",
        };
        var choices = new[]
        {
            (SlowdownReduction.Off, "Off (real NES)"),
            (SlowdownReduction.Adaptive, "Adaptive (only while the game slows down)"),
            (SlowdownReduction.Fixed25, "Fixed: +25% CPU time"),
            (SlowdownReduction.Fixed50, "Fixed: +50% CPU time"),
            (SlowdownReduction.Fixed100, "Fixed: +100% CPU time"),
        };
        var items = new List<(SlowdownReduction, ToolStripMenuItem)>();
        void Check() { foreach (var (m, it) in items) it.Checked = m == Host.ReduceSlowdown; }
        foreach (var (mode, name) in choices)
        {
            var m = mode;
            var it = new ToolStripMenuItem(name, null, (_, _) =>
            {
                Host.ReduceSlowdown = m;
                _settings.ReduceSlowdown = (int)m;
                Check();
            });
            items.Add((m, it));
            menu.DropDownItems.Add(it);
        }
        var saved = (SlowdownReduction)Math.Clamp(_settings.ReduceSlowdown, 0, (int)SlowdownReduction.Fixed100);
        Host.ReduceSlowdown = saved;
        _settings.ReduceSlowdown = (int)saved;
        Check();
        return menu;
    }
}
