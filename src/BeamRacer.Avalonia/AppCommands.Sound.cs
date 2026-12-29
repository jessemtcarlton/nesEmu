using NesCore;
using NesCore.Audio;
using NesCore.Display;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Emulation > Sound's volume and mute, and the cycle hotkeys (Next / Previous filter, video signal, NES palette, TV frame), as the
// Windows app's MainForm.Sound.cs and MainForm.Cycle.cs: the same lists and names (NesCore.Display.DisplayChoices), the same
// message in the status line and, for two seconds, in the picture's HUD (EmulatorHost.ShowMessage).
sealed partial class AppCommands
{
    /// <summary>Sets the master volume and mute (settings and host); with <paramref name="announce"/> (a hotkey) names the level on screen.</summary>
    public void SetVolume(int volume, bool muted, bool announce)
    {
        volume = MasterVolume.Clamp(volume);
        Set(s => { s.Volume = volume; s.Muted = muted; }, (h, s) => { h.Volume = s.Volume; h.Muted = s.Muted; });
        if (announce) Announce(MasterVolume.Message(volume, muted));
    }

    /// <summary>A hotkey's result: in the status line and in the HUD.</summary>
    void Announce(string text)
    {
        ui.Status(text);
        Host.ShowMessage(text);
    }

    /// <summary>The volume and cycle hotkeys; false for any other.</summary>
    bool RunSoundOrCycleHotkey(Hotkey h)
    {
        var s = Session.Settings;
        int step = h is Hotkey.NextFilter or Hotkey.NextVideoSignal or Hotkey.NextPalette or Hotkey.NextTvFrame ? 1 : -1;
        switch (h)
        {
            case Hotkey.VolumeUp: SetVolume(MasterVolume.Up(s.Volume), false, true); return true;
            case Hotkey.VolumeDown: SetVolume(MasterVolume.Down(s.Volume), false, true); return true;
            case Hotkey.Mute: SetVolume(s.Volume, !s.Muted, true); return true;
            case Hotkey.NextFilter or Hotkey.PreviousFilter:
                {
                    var f = DisplayChoices.Next(DisplayChoices.Filters, s.Display.Filter, step);
                    SetDisplay(d => d.Filter = f);
                    Announce(DisplayChoices.Message("Filter", DisplayChoices.FilterName(f)));
                    return true;
                }
            case Hotkey.NextVideoSignal or Hotkey.PreviousVideoSignal:
                {
                    var v = DisplayChoices.Next(DisplayChoices.Signals, s.Display.Signal, step);
                    SetDisplay(d => d.Signal = v);
                    Announce(DisplayChoices.Message("Video signal", DisplayChoices.SignalName(v)));
                    return true;
                }
            case Hotkey.NextTvFrame or Hotkey.PreviousTvFrame:
                {
                    var t = DisplayChoices.Next(DisplayChoices.TvFrames, s.Display.TvFrame, step);
                    SetDisplay(d => d.TvFrame = t);
                    Announce(DisplayChoices.Message("TV frame", TvFrame.Name(t)));
                    return true;
                }
            case Hotkey.NextPalette or Hotkey.PreviousPalette:
                {
                    int id = DisplayChoices.NextPalette(Palettes.ActiveId, step, Palettes.HasCustom);
                    Set(x => x.PaletteId = id);
                    Palettes.Select(id);
                    Announce(DisplayChoices.Message("NES palette", Palettes.Names[id]));
                    return true;
                }
            default: return false;
        }
    }
}
