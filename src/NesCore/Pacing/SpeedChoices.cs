using System.Globalization;

namespace NesCore.Pacing;

/// <summary>
/// The choices of Emulation &gt; Speed, Fast-forward speed and Frameskip, the same in the Windows app, the cross-platform app
/// and Android (before 2026-12-28 each app had its own lists). Percentages; 0 = unlimited (as fast as the machine goes).
/// </summary>
public static class SpeedChoices
{
    /// <summary>Game speed: slow motion below 100%, faster above; 0 = unlimited.</summary>
    public static readonly int[] Speeds = [25, 50, 75, 100, 150, 200, 300, 0];

    /// <summary>Fast-forward speed while the fast-forward key is held or locked; 0 = unlimited.</summary>
    public static readonly int[] FastForward = [200, 300, 400, 800, 0];

    /// <summary>Frames skipped between the frames shown: -1 = auto (skip only when behind), else 0 to 9.</summary>
    public static readonly int[] Frameskip = [-1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9];

    /// <summary>A game speed's menu text: "50% (slow motion)", "100%", "Unlimited".</summary>
    public static string SpeedName(int percent) =>
        percent == 0 ? "Unlimited" : percent.ToString(CultureInfo.InvariantCulture) + "%" + (percent < 100 ? " (slow motion)" : "");

    /// <summary>A game speed's short text for a row of buttons (Android): "50%", "Unlimited".</summary>
    public static string SpeedShortName(int percent) => percent == 0 ? "Unlimited" : percent.ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>A fast-forward speed's text: "2x", "8x", "Unlimited".</summary>
    public static string FastForwardName(int percent) =>
        percent == 0 ? "Unlimited" : (percent / 100.0).ToString("0.##", CultureInfo.InvariantCulture) + "x";

    /// <summary>A frameskip choice's text: "Auto", "0" to "9".</summary>
    public static string FrameskipName(int skip) => skip < 0 ? "Auto" : skip.ToString(CultureInfo.InvariantCulture);
}
