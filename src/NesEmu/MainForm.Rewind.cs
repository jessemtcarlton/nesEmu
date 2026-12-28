using NesCore;

namespace NesEmu;

// Emulation > Rewind settings: speed, history length (with what it costs the running game) and save states that keep the history.
public sealed partial class MainForm
{
    /// <summary>Emulation &gt; Rewind settings.</summary>
    ToolStripMenuItem BuildRewindMenu()
    {
        var menu = new ToolStripMenuItem("Rewind settings") { ToolTipText = "Rewind speed, how far back it goes and save states that keep the history." };
        var speed = new ToolStripMenuItem("Speed") { ToolTipText = "Frames stepped back per frame shown; hold fast-forward too to go 4 times faster." };
        var length = new ToolStripMenuItem("History length") { ToolTipText = "How far back rewind can go; longer takes more memory (see the line below)." };
        var memory = new ToolStripMenuItem("") { Enabled = false };
        var inStates = new ToolStripMenuItem("Save states keep rewind history") { CheckOnClick = true,
            ToolTipText = "A save state also stores the rewind history, so you can rewind past the save point." };
        var stateSize = new ToolStripMenuItem("") { Enabled = false };
        var speedItems = new List<(int, ToolStripMenuItem)>();
        var lengthItems = new List<(int, ToolStripMenuItem)>();
        void Check()
        {
            foreach (var (v, it) in speedItems) it.Checked = v == Host.RewindSpeed;
            foreach (var (v, it) in lengthItems) it.Checked = v == Host.RewindSeconds;
            inStates.Checked = Host.RewindInStates;
            memory.Text = Host.RewindMemoryText(Host.RewindSeconds);
            stateSize.Text = Host.RewindStateText();
            stateSize.Visible = Host.RewindInStates;
        }
        foreach (int s in RewindBuffer.Speeds)
        {
            int v = s;
            var it = new ToolStripMenuItem(RewindPlan.SpeedName(v), null, (_, _) => { Host.RewindSpeed = _settings.RewindSpeed = v; Check(); })
            { ToolTipText = v == 1 ? "Rewind as fast as the game ran." : "Rewind " + v + " times as fast as the game ran." };
            speedItems.Add((v, it));
            speed.DropDownItems.Add(it);
        }
        foreach (int s in RewindBuffer.Lengths)
        {
            int v = s;
            var it = new ToolStripMenuItem(RewindPlan.LengthName(v), null, (_, _) => { Host.RewindSeconds = _settings.RewindSeconds = v; Check(); })
            { ToolTipText = "Keep the last " + RewindPlan.LengthName(v) + " of play for rewinding." };
            lengthItems.Add((v, it));
            length.DropDownItems.Add(it);
        }
        inStates.Click += (_, _) => { Host.RewindInStates = _settings.RewindInStates = inStates.Checked; Check(); };
        menu.DropDownItems.AddRange([speed, length, memory, new ToolStripSeparator(), inStates, stateSize]);
        menu.DropDownOpening += (_, _) => Check(); // the memory lines measure the running game
        Host.RewindSpeed = _settings.RewindSpeed = RewindBuffer.ValidSpeed(_settings.RewindSpeed);
        Host.RewindSeconds = _settings.RewindSeconds = RewindBuffer.ValidLength(_settings.RewindSeconds);
        Host.RewindInStates = _settings.RewindInStates;
        Check();
        return menu;
    }
}
