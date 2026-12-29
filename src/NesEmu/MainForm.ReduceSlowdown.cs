using NesCore;

namespace NesEmu;

public sealed partial class MainForm
{
    /// <summary>Emulation &gt; Speed &gt; Overclock CPU (reduce slowdown), the NES's: Off, Adaptive, fixed amounts (NesCore/Nes.Slowdown.cs);
    /// the same name as every other console's overclock.</summary>
    ToolStripMenuItem BuildReduceSlowdownMenu()
    {
        var menu = new ToolStripMenuItem(NesCore.Systems.Enhancements.OverclockMenuText)
        {
            ToolTipText = "More CPU time per frame: NES games slow down less. Off in hardcore mode, netplay, movies.",
        };
        MarkHardcoreOff(menu);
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
