using NesCore;
using NesCore.Achievements;

namespace NesEmu;

/// <summary>The colour of a HUD line (each app maps it to its own drawing colour).</summary>
public enum HudColor { White, Yellow, Red, Green, Cyan }

/// <summary>One HUD line: its text, colour and whether it is drawn in the fixed-width font (counters, input).</summary>
public readonly record struct HudLine(string Text, HudColor Color, bool Mono);

/// <summary>
/// The HUD in the picture's top-left corner, shared by both desktop apps: the FPS counter, the RetroAchievements popups and
/// leaderboard trackers, a hotkey's short message (EmulatorHost.ShowMessage), and the on-screen display chosen in View &gt; On-screen display (frame and lag counters, rerecords,
/// movie mode; the text from <see cref="NesCore.Osd"/>, as on Android). The input display is drawn apart, as an overlay
/// (<see cref="NesCore.InputDisplay"/>).
/// </summary>
public static class HudText
{
    /// <summary>The lines to draw now (empty: nothing). <paramref name="gpu"/>: the GPU path, which can say "(vsync)".</summary>
    public static List<HudLine> Lines(EmulatorHost host, OsdItems osd, bool showFps, bool gpu)
    {
        ArgumentNullException.ThrowIfNull(host);
        var lines = new List<HudLine>(8);
        if (showFps)
            lines.Add(new($"{host.Fps:0.0} fps" + (host.RateText is { Length: > 0 } rt ? " " + rt : "") +
                          (host.Paused ? " (paused)" : host.IsFastForwarding ? " (FF)" : gpu && host.PacingLocked ? " (vsync)" : ""), HudColor.Yellow, false));
        foreach (var (text, kind) in host.AchievementOsdLines())
            lines.Add(new(text, kind switch
            {
                RaNotificationKind.Unlocked or RaNotificationKind.Mastered => HudColor.Yellow,
                RaNotificationKind.Error or RaNotificationKind.LeaderboardFailed => HudColor.Red,
                RaNotificationKind.LeaderboardStarted or RaNotificationKind.LeaderboardSubmitted => HudColor.Cyan,
                RaNotificationKind.Progress => HudColor.Green,
                _ => HudColor.White,
            }, false));
        if (host.HudMessage is { } message) lines.Add(new(message, HudColor.Cyan, false)); // a hotkey's new choice (EmulatorHost.Messages.cs)
        if (osd == OsdItems.None || !host.IsLoaded) return lines;
        foreach (var l in Osd.Lines(osd, host.OsdNow()))
            lines.Add(new(l.Text, l.Color switch { OsdColor.Red => HudColor.Red, OsdColor.Green => HudColor.Green, OsdColor.Cyan => HudColor.Cyan, _ => HudColor.White }, l.Mono));
        return lines;
    }

    /// <summary>The on-screen display items the settings choose (View &gt; On-screen display).</summary>
    public static OsdItems FromSettings(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var o = OsdItems.None;
        if (s.OsdFrameCounter) o |= OsdItems.FrameCounter;
        if (s.OsdLagCounter) o |= OsdItems.LagCounter;
        if (s.OsdInputDisplay) o |= OsdItems.InputDisplay;
        if (s.OsdRerecords) o |= OsdItems.Rerecords;
        if (s.OsdMovieMode) o |= OsdItems.MovieMode;
        return o;
    }

    /// <summary>Keeps one on-screen display item's choice in the settings.</summary>
    public static void Store(Settings s, OsdItems item, bool on)
    {
        ArgumentNullException.ThrowIfNull(s);
        switch (item)
        {
            case OsdItems.FrameCounter: s.OsdFrameCounter = on; break;
            case OsdItems.LagCounter: s.OsdLagCounter = on; break;
            case OsdItems.InputDisplay: s.OsdInputDisplay = on; break;
            case OsdItems.Rerecords: s.OsdRerecords = on; break;
            case OsdItems.MovieMode: s.OsdMovieMode = on; break;
        }
    }
}
