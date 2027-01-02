using NesCore.Vr;

namespace NesEmu;

/// <summary>
/// The VR settings window of both desktop apps (Settings &gt; VR &gt; VR settings): its numbers and switches in order, with their
/// labels, tips and ranges, read from and written to <see cref="Settings"/>, and the placement a headset session uses.
/// </summary>
public static class VrSettingsModel
{
    /// <summary>A number in metres (two decimals, steps of 0.1).</summary>
    public sealed record Number(string Label, string Tip, double Min, double Max, Func<Settings, double> Get, Action<Settings, double> Set);

    /// <summary>A switch.</summary>
    public sealed record Switch(string Label, string Tip, Func<Settings, bool> Get, Action<Settings, bool> Set);

    /// <summary>The window's title.</summary>
    public const string Title = "VR settings";
    public const string OkTip = "Keep these settings.";
    public const string CancelTip = "Close without changing anything.";

    /// <summary>The numbers, in the window's order.</summary>
    public static readonly IReadOnlyList<Number> Numbers =
    [
        new("Screen width (metres)", "How wide the virtual screen is.", VrSettings.MinScreenWidth, VrSettings.MaxScreenWidth,
            s => s.VrScreenWidth, (s, v) => s.VrScreenWidth = v),
        new("Distance (metres)", "How far away the virtual screen is.", VrSettings.MinDistance, VrSettings.MaxDistance,
            s => s.VrDistance, (s, v) => s.VrDistance = v),
        new("Height (metres)", "How far above (below: negative) eye level the screen's centre is.", -VrSettings.MaxHeight, VrSettings.MaxHeight,
            s => s.VrHeight, (s, v) => s.VrHeight = v),
    ];

    /// <summary>The switches, in the window's order (after the numbers).</summary>
    public static readonly IReadOnlyList<Switch> Switches =
    [
        new("Screen follows the head (head-locked)", "The screen moves with your head; off: it stays in place in the room.", s => s.VrHeadLocked, (s, v) => s.VrHeadLocked = v),
        new("Dim room behind the screen (else black)", "A dim room behind the screen; off: black.", s => s.VrDimRoom, (s, v) => s.VrDimRoom = v),
        new("TV / handheld frame around the screen", "The TV or handheld frame around the virtual screen.", s => s.VrShowFrame, (s, v) => s.VrShowFrame = v),
        new("Light scanlines (CRT-lite)", "Faint scanlines across the virtual screen.", s => s.VrCrtLite, (s, v) => s.VrCrtLite = v),
    ];

    /// <summary>The headset's placement from the settings, within its limits.</summary>
    public static VrSettings FromSettings(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new VrSettings
        {
            ScreenWidth = s.VrScreenWidth, Distance = s.VrDistance, Height = s.VrHeight,
            HeadLocked = s.VrHeadLocked, DimRoom = s.VrDimRoom, CrtLite = s.VrCrtLite, ShowFrame = s.VrShowFrame,
        }.Clamped();
    }

    /// <summary>The menu item that starts or ends a headset session, its tip and the recenter item, as both apps' View menus show them.</summary>
    public const string HeadsetText = "&VR headset", HeadsetTip = "Play on a big screen in a VR headset (SteamVR, Windows Mixed Reality, Oculus).",
        RecenterText = "&Recenter VR view", RecenterTip = "Put the virtual screen in front of you again.";

    /// <summary>The status line while a session starts and ends.</summary>
    public const string Starting = "Starting VR…", Leaving = "Leaving VR…";
}
