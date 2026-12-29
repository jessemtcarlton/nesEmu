namespace NesEmu;

public sealed partial class MainForm
{
    /// <summary>Netplay &gt; Session speed: the speed every player runs at (host only; NetplaySession.RequestSpeed applies it on the
    /// same frame everywhere). Below 100% is refused when a player is in RetroAchievements hardcore mode.</summary>
    ToolStripMenuItem BuildSessionSpeedMenu()
    {
        var menu = new ToolStripMenuItem("Session s&peed") { ToolTipText = NetplayDialog.SessionSpeedTip };
        var items = new List<(int, ToolStripMenuItem)>();
        foreach (int pct in NetplayDialog.SessionSpeeds)
        {
            int p = pct;
            var it = new ToolStripMenuItem(p + "%", null, (_, _) =>
            {
                if (Host.Netplay is not { } np) return;
                _statusLabel.Text = Host.SetSessionSpeed(p, np.Pal60) is { } err ? err : $"Session speed {p}% from the next moment on (all players)";
            });
            items.Add((p, it));
            menu.DropDownItems.Add(it);
        }
        menu.DropDownOpening += (_, _) =>
        {
            var np = Host.Netplay;
            foreach (var (p, it) in items)
            {
                it.Checked = np != null && np.SpeedPercent == p;
                string block = NetplayDialog.SessionSpeedBlock(np, p);
                it.Enabled = block.Length == 0;
                it.Text = p + "%" + block;
            }
        };
        return menu;
    }
}
