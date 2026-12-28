using NesCore;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// View > Show FPS and View > On-screen display, as the Windows app's MainForm.Tas.cs: the counters, the input display and its look.
sealed partial class AppCommands
{
    /// <summary>View &gt; Show FPS.</summary>
    public void ToggleFps()
    {
        Set(s => s.ShowFps = !s.ShowFps);
        Ui.Status(Session.Settings.ShowFps ? "FPS counter on" : "FPS counter off");
    }

    /// <summary>View &gt; On-screen display: one item on or off (kept in the settings).</summary>
    public void ToggleOsd(OsdItems item)
    {
        var o = Session.Osd ^ item;
        Session.Osd = o;
        Set(s => HudText.Store(s, item, (o & item) != 0));
    }

    /// <summary>View &gt; On-screen display &gt; Input display look: applies and keeps a look (text or diagram, corner, size, opacity, players).</summary>
    public void SetInputDisplay(InputDisplayOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        o = o.Normalize();
        Set(s => s.InputDisplay = o, (h, _) => h.InputDisplay.Options = o);
    }
}
