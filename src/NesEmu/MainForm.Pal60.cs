namespace NesEmu;

public sealed partial class MainForm
{
    const string Pal60Text = "Run 50 Hz games at 60 Hz";

    /// <summary>Emulation &gt; Speed &gt; Run 50 Hz games at 60 Hz (NesCore/Pacing/HostRate.cs). Off by default. Not in netplay:
    /// both sides must run at the console's rate, so the item is greyed out while connected.</summary>
    ToolStripMenuItem BuildPal60Item(ToolStripMenuItem speedMenu)
    {
        var it = new ToolStripMenuItem(Pal60Text)
        {
            CheckOnClick = true,
            Checked = _settings.Pal60,
            ToolTipText = "PAL and Dendy games (and any game on a PAL or Dendy console) run at 60 frames per second instead of 50:\n"
                + "about 20% faster, as smooth as an NTSC game on a 60 Hz display, with the music at its normal pitch.\n"
                + "The emulation itself is unchanged. Speed and fast-forward apply on top (100% = 60 Hz). Not available in netplay.",
        };
        Host.Pal60 = _settings.Pal60;
        it.Click += (_, _) => Host.Pal60 = _settings.Pal60 = it.Checked;
        speedMenu.DropDownOpening += (_, _) =>
        {
            bool np = Host.Netplay != null;
            it.Enabled = !np;
            it.Text = np ? Pal60Text + " (not in netplay)" : Pal60Text;
        };
        return it;
    }
}
