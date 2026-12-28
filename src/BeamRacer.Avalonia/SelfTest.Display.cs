using Avalonia.Controls;
using NesCore.Display;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// View > Display settings: every shared row has its control; the video signal, a TV knob, a check box and a crop preset each
// reach the options at once (the slider's value text follows); Cancel puts the options back; OK keeps them; a shot and tips.
static partial class SelfTest
{
    static void DisplaySettingsChecks(AppSession session, AppCommands commands)
    {
        var start = session.Settings.Display.Clone();
        var startInput = session.Settings.InputDisplay;
        void Live(DisplayOptions o) => commands.SetDisplayOptions(o, save: false);
        var w = new DisplaySettingsWindow(session.Settings.Display, Live, session.Settings.InputDisplay, commands.SetInputDisplay);
        w.Show();
        Pump();
        try
        {
            int missing = DisplaySettingsModel.Rows.Count(r => { try { _ = w.ControlOf(r.Key); return false; } catch (KeyNotFoundException) { return true; } });
            Check(missing == 0, $"Display settings: every shared row has its control ({DisplaySettingsModel.Rows.Length} rows, {missing} missing)");
            var signal = (ComboBox)w.ControlOf("signal");
            signal.SelectedIndex = (int)SignalMode.Composite;
            ((Slider)w.ControlOf("hue")).Value = 15;
            var integer = (CheckBox)w.ControlOf("integer");
            integer.IsChecked = !start.IntegerScaling;
            w.PressCropPreset(1);
            var d = session.Settings.Display;
            Check(d.Signal == SignalMode.Composite && d.SignalHue == 15 && d.IntegerScaling != start.IntegerScaling && d.CropTop == 8 && d.CropBottom == 8 && d.CropLeft == 0,
                $"Display settings: the signal, the tint, integer scaling and a crop preset apply at once ({d.Signal}, {d.SignalHue}, crop {d.CropTop}/{d.CropBottom})");
            Check(w.ValueTextOf("hue") == "+15°", $"Display settings: the tint's value reads +15° ({w.ValueTextOf("hue")})");
            ((ComboBox)w.ControlOf("idcorner")).SelectedIndex = (int)NesCore.InputDisplayCorner.TopRight;
            Check(session.Settings.InputDisplay.Corner == NesCore.InputDisplayCorner.TopRight, "Display settings: the input display's corner applies");
            using (var shot = Shot(w, "avalonia-display-settings")) Check(shot != null && DarkCorner(shot), "Display settings: drawn in the dark theme");
            TipsAudit(w, "Display settings");
        }
        finally { w.Close(); }
        Pump();
        var back = session.Settings.Display;
        Check(back.Signal == start.Signal && back.SignalHue == start.SignalHue && back.CropTop == start.CropTop && back.IntegerScaling == start.IntegerScaling
            && session.Settings.InputDisplay == startInput, "Display settings: closing without OK puts every option back");
        var w2 = new DisplaySettingsWindow(session.Settings.Display, Live, session.Settings.InputDisplay, commands.SetInputDisplay);
        w2.Show();
        Pump();
        ((ComboBox)w2.ControlOf("signal")).SelectedIndex = (int)SignalMode.SVideo;
        w2.Accept();
        Pump();
        Check(session.Settings.Display.Signal == SignalMode.SVideo, "Display settings: OK keeps the change");
        commands.SetDisplayOptions(start, save: true);
    }
}
