using NesCore;

namespace NesEmu;

public sealed partial class MainForm
{
    const string Pal60Text = "Run 50 Hz games at 60 Hz";

    /// <summary>Emulation &gt; Speed &gt; Run 50 Hz games at 60 Hz (NesCore/Pacing/HostRate.cs). Off by default. In netplay the
    /// session uses the host's choice: the host's item changes it for everyone, a guest's item is greyed out.</summary>
    ToolStripMenuItem BuildPal60Item(ToolStripMenuItem speedMenu)
    {
        var it = new ToolStripMenuItem(Pal60Text)
        {
            CheckOnClick = true,
            Checked = _settings.Pal60,
            ToolTipText = "PAL and Dendy games (and any game on a PAL or Dendy console) run at 60 frames per second instead of 50:\n"
                + "about 20% faster, as smooth as an NTSC game on a 60 Hz display, with the music at its normal pitch.\n"
                + "The emulation itself is unchanged. Speed and fast-forward apply on top (100% = 60 Hz). In netplay the host's choice counts.",
        };
        Host.Pal60 = _settings.Pal60;
        it.Click += (_, _) =>
        {
            Host.Pal60 = _settings.Pal60 = it.Checked;
            if (Host.Netplay is { Role: NetplayRole.Host } np && Host.SetSessionSpeed(np.SpeedPercent, it.Checked) is { } err) _statusLabel.Text = err;
        };
        speedMenu.DropDownOpening += (_, _) =>
        {
            var np = Host.Netplay;
            bool guest = np is { Role: NetplayRole.Client };
            it.Enabled = !guest;
            it.Text = guest ? Pal60Text + " (netplay: set by the host)" : Pal60Text;
            it.Checked = guest ? np!.Pal60 : Host.Pal60;
        };
        return it;
    }

    /// <summary>Netplay &gt; Session speed: the speed every player runs at (host only; NetplaySession.RequestSpeed applies it on the
    /// same frame everywhere). Below 100% is refused when a player is in RetroAchievements hardcore mode.</summary>
    ToolStripMenuItem BuildSessionSpeedMenu()
    {
        var menu = new ToolStripMenuItem("Session s&peed") { ToolTipText = "Every player runs the game at this speed (the music keeps its pitch). Only the host can change it." };
        var items = new List<(int, ToolStripMenuItem)>();
        foreach (int pct in new[] { 50 }.Concat(NetplaySession.SpeedPresets).Concat(new[] { 250, 300 }))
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
                it.Enabled = np is { Role: NetplayRole.Host } && !(np.AnyHardcore && p < 100);
            }
        };
        return menu;
    }
}
