using System.Globalization;
using Avalonia;
using Avalonia.Media;
using NesCore;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The HUD in the picture's top-left corner, as the Windows app's DisplayControl.Hud.cs and from the same lines (NesEmu.HudText): the
// FPS counter, the RetroAchievements popups and leaderboard trackers, and the on-screen display (frame and lag counters, rerecords,
// movie mode). Drawn as text with a one-pixel shadow, at the view's own resolution; left out of screenshots, like the Windows app's.
sealed partial class GameView
{
    OsdItems Osd => _session.Osd;
    bool ShowFps => _session.Settings.ShowFps;

    static readonly Typeface HudFace = new(FontFamily.Default);
    static readonly Typeface MonoFace = new(new FontFamily("Cascadia Mono, Consolas, DejaVu Sans Mono, Menlo, monospace"), FontStyle.Normal, FontWeight.Bold);
    static readonly IBrush[] HudBrushes =
    [
        Brushes.White, Brushes.Yellow, new SolidColorBrush(Color.FromRgb(255, 80, 80)), new SolidColorBrush(Color.FromRgb(110, 255, 110)), new SolidColorBrush(Color.FromRgb(120, 220, 255)),
    ];

    /// <summary>The HUD lines now (selftest).</summary>
    public List<HudLine> HudLines() => HudText.Lines(_session.Host, Osd, ShowFps, false);

    /// <summary>Something on the HUD changes by itself (counters, popups), so the view repaints on the window's timer too.</summary>
    public bool HudLive => ShowFps || Osd != OsdItems.None || _session.Host.AchievementOsdLines().Count > 0;

    void DrawHud(DrawingContext context)
    {
        var lines = HudLines();
        if (lines.Count == 0) return;
        double y = 4;
        foreach (var l in lines)
        {
            var face = l.Mono ? MonoFace : HudFace;
            double size = l.Mono ? 14.5 : 14.5;
            var shadow = new FormattedText(l.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, Brushes.Black);
            var text = new FormattedText(l.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, HudBrushes[(int)l.Color]);
            context.DrawText(shadow, new Point(5, y + 1));
            context.DrawText(text, new Point(4, y));
            y += text.Height * 0.95;
        }
    }
}
