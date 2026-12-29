using NesCore;
using NesCore.Display;

namespace NesEmu;

// The cycle hotkeys (Next / Previous filter, video signal, NES palette, TV frame): the next choice of the View menu's list,
// wrapping round, named in the HUD and the status line (NesCore.Display.DisplayChoices: the lists and names both desktop apps use).
public sealed partial class MainForm
{
    /// <summary>Runs one of the cycle hotkeys.</summary>
    void CycleHotkey(Hotkey h)
    {
        int step = h is Hotkey.NextFilter or Hotkey.NextVideoSignal or Hotkey.NextPalette or Hotkey.NextTvFrame ? 1 : -1;
        var o = _display.Options;
        switch (h)
        {
            case Hotkey.NextFilter or Hotkey.PreviousFilter:
                {
                    var f = DisplayChoices.Next(DisplayChoices.Filters, o.Filter, step);
                    UpdateDisplay(d => d.Filter = f);
                    Announce(DisplayChoices.Message("Filter", DisplayChoices.FilterName(f)));
                    break;
                }
            case Hotkey.NextVideoSignal or Hotkey.PreviousVideoSignal:
                {
                    var s = DisplayChoices.Next(DisplayChoices.Signals, o.Signal, step);
                    UpdateDisplay(d => d.Signal = s);
                    Announce(DisplayChoices.Message("Video signal", DisplayChoices.SignalName(s)));
                    break;
                }
            case Hotkey.NextTvFrame or Hotkey.PreviousTvFrame:
                {
                    var t = DisplayChoices.Next(DisplayChoices.TvFrames, o.TvFrame, step);
                    UpdateDisplay(d => d.TvFrame = t);
                    Announce(DisplayChoices.Message("TV frame", TvFrame.Name(t)));
                    break;
                }
            default:
                {
                    int id = DisplayChoices.NextPalette(Palettes.ActiveId, step, Palettes.HasCustom);
                    _settings.PaletteId = id;
                    Palettes.Select(id);
                    Announce(DisplayChoices.Message("NES palette", Palettes.Names[id]));
                    break;
                }
        }
    }

    /// <summary>A hotkey's result: in the status line and, for two seconds, in the picture's HUD.</summary>
    void Announce(string text)
    {
        _statusLabel.Text = text;
        Host.ShowMessage(text);
        _display.Invalidate();
    }
}
