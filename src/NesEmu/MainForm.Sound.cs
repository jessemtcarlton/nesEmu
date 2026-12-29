using NesCore.Audio;

namespace NesEmu;

public sealed partial class MainForm
{
    readonly ToolStripMenuItem _volumeMenu = new(""), _muteItem = new(MasterVolume.MuteText) { ToolTipText = MasterVolume.MuteTip };
    readonly Dictionary<int, ToolStripMenuItem> _volumeItems = new();

    /// <summary>Emulation &gt; Sound: Stereo (default) or Mono, the volume and mute. The Game Boy, Game Boy Color, Super NES and GBA
    /// are stereo consoles; Mono mixes their left and right to the middle for a single speaker. The NES is mono either way, and
    /// recordings keep the console's own channels and level. The menu stays open on a choice (MenuStaysOpen.cs).</summary>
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
        menu.DropDownItems.Add(new ToolStripSeparator());
        _volumeMenu.ToolTipText = MasterVolume.MenuTip;
        foreach (int v in MasterVolume.Choices)
        {
            int level = v;
            var it = new ToolStripMenuItem(MasterVolume.ChoiceName(v), null, (_, _) => SetVolume(level, false, false));
            _volumeItems[v] = it;
            _volumeMenu.DropDownItems.Add(it);
        }
        _muteItem.Click += (_, _) => SetVolume(_settings.Volume, !_settings.Muted, false);
        menu.DropDownItems.Add(_volumeMenu);
        menu.DropDownItems.Add(_muteItem);
        SetVolume(_settings.Volume, _settings.Muted, false);
        return MenuStaysOpen.Apply(menu);
    }

    /// <summary>Sets the master volume and mute (settings and host), ticks the menu, and with <paramref name="announce"/> (a
    /// hotkey) names the new level on screen.</summary>
    internal void SetVolume(int volume, bool muted, bool announce)
    {
        volume = MasterVolume.Clamp(volume);
        Host.Volume = _settings.Volume = volume;
        Host.Muted = _settings.Muted = muted;
        _volumeMenu.Text = MasterVolume.MenuLabel(volume, muted).Replace("Volume", "&Volume", StringComparison.Ordinal);
        foreach (var (v, it) in _volumeItems) it.Checked = v == volume;
        _muteItem.Checked = muted;
        if (announce) Announce(MasterVolume.Message(volume, muted));
    }
}
