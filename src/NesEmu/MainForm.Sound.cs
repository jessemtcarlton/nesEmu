namespace NesEmu;

public sealed partial class MainForm
{
    /// <summary>Emulation &gt; Sound: Stereo (default) or Mono. The Game Boy, Game Boy Color, Super NES and GBA are stereo
    /// consoles; Mono mixes their left and right to the middle for a single speaker. The NES is mono either way, and recordings
    /// keep the console's own channels.</summary>
    ToolStripMenuItem BuildSoundMenu()
    {
        var menu = new ToolStripMenuItem("S&ound");
        var stereo = new ToolStripMenuItem("&Stereo") { ToolTipText = "Game Boy, Super NES and GBA sound with its left and right as the console made them." };
        var mono = new ToolStripMenuItem("&Mono (one speaker)") { ToolTipText = "Left and right mixed to the middle: nothing is lost on a single speaker or one earphone." };
        void Set(bool on)
        {
            Host.StereoAudio = _settings.StereoAudio = on;
            stereo.Checked = on;
            mono.Checked = !on;
        }
        stereo.Click += (_, _) => Set(true);
        mono.Click += (_, _) => Set(false);
        menu.DropDownItems.Add(stereo);
        menu.DropDownItems.Add(mono);
        Set(_settings.StereoAudio);
        return menu;
    }
}
