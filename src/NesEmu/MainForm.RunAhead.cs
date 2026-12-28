namespace NesEmu;

public sealed partial class MainForm
{
    /// <summary>Emulation &gt; Run-ahead (Off, 1-4 frames).</summary>
    ToolStripMenuItem BuildRunAheadMenu()
    {
        var menu = new ToolStripMenuItem("Run-&ahead")
        {
            ToolTipText = "Cut input lag by N frames. Off in netplay, above 100% speed and in the debugger."};
        var items = new List<(int, ToolStripMenuItem)>();
        void Check() { foreach (var (n, it) in items) it.Checked = n == Host.RunAhead; }
        foreach (int frames in new[] { 0, 1, 2, 3, 4 })
        {
            int f = frames;
            var it = new ToolStripMenuItem(f == 0 ? "Off" : f == 1 ? "1 frame" : f + " frames", null, (_, _) =>
            {
                Host.RunAhead = _settings.RunAhead = f;
                Check();
            });
            items.Add((f, it));
            menu.DropDownItems.Add(it);
        }
        Host.RunAhead = _settings.RunAhead = Math.Clamp(_settings.RunAhead, 0, 4);
        Check();
        return menu;
    }
}
