using NesCore.Audio;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Emulation > Sound, as the Windows app's MainForm.Sound.cs: stereo or mono, the volume (a level in the submenu's label) and
// mute. The list stays open on a choice, so levels can be tried while the game plays.
static partial class AppMenus
{
    static MenuNode SoundMenu(AppCommands c)
    {
        var s = c.Session.Settings;
        var menu = new MenuNode { Text = "S_ound", StaysOpen = true };
        menu.Items.Add(new MenuNode { Text = "_Stereo", Checked = () => s.StereoAudio, Click = () => c.Set(x => x.StereoAudio = true, (h, x) => h.StereoAudio = x.StereoAudio),
            Description = "Game Boy, Super NES and GBA sound with its left and right as the console made them." });
        menu.Items.Add(new MenuNode { Text = "_Mono (one speaker)", Checked = () => !s.StereoAudio, Click = () => c.Set(x => x.StereoAudio = false, (h, x) => h.StereoAudio = x.StereoAudio),
            Description = "Left and right mixed to the middle: nothing is lost on a single speaker." });
        menu.Items.Add(MenuNode.Separator());
        var volume = new MenuNode { Text = "_Volume", Label = () => "_" + MasterVolume.MenuLabel(s.Volume, s.Muted), Description = MasterVolume.MenuTip };
        foreach (int v in MasterVolume.Choices)
        {
            int level = v;
            volume.Items.Add(new MenuNode { Text = MasterVolume.ChoiceName(level), Checked = () => s.Volume == level, Click = () => c.SetVolume(level, false, false) });
        }
        menu.Items.Add(volume);
        menu.Items.Add(new MenuNode { Text = "M_ute", Checked = () => s.Muted, Click = () => c.SetVolume(s.Volume, !s.Muted, false), Description = MasterVolume.MuteTip,
            Shortcut = () => MenuKey(c, Hotkey.Mute) });
        return menu;
    }
}
