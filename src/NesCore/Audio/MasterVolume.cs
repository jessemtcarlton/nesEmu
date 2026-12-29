using System.Globalization;

namespace NesCore.Audio;

/// <summary>
/// The master volume and mute of every app's sound output (the Windows app, the cross-platform app and Android): one gain on
/// the samples just before they go to the sound device, after the speed and rate stages. A setting of the app, never of the
/// game: save states, movies, video recordings and netplay do not see it (a recording keeps the console's own level).
/// </summary>
public static class MasterVolume
{
    /// <summary>The loudest setting: the console's own level (percent).</summary>
    public const int Max = 100;
    /// <summary>One press of Volume up or Volume down (percent).</summary>
    public const int Step = 10;

    /// <summary>The choices the menus list, loudest first (percent).</summary>
    public static readonly int[] Choices = [100, 90, 80, 70, 60, 50, 40, 30, 20, 10, 0];

    /// <summary>A volume from settings or a caller kept within 0 to <see cref="Max"/>.</summary>
    public static int Clamp(int volume) => Math.Clamp(volume, 0, Max);

    /// <summary>The gain for <paramref name="volume"/> percent: linear (50% halves every sample), 0 while muted.</summary>
    public static float Gain(int volume, bool muted) => muted ? 0f : Clamp(volume) / (float)Max;

    /// <summary>Multiplies the first <paramref name="count"/> samples of <paramref name="samples"/> by <paramref name="gain"/> in
    /// place (nothing to do at full volume). Runs once per sound batch on the emulation thread: no allocation.</summary>
    public static void Apply(float[] samples, int count, float gain)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (gain == 1f) return;
        int n = Math.Min(count, samples.Length);
        if (gain == 0f) { Array.Clear(samples, 0, Math.Max(0, n)); return; }
        for (int i = 0; i < n; i++) samples[i] *= gain;
    }

    /// <summary>One step louder (Volume up), at most <see cref="Max"/>.</summary>
    public static int Up(int volume) => Clamp(Clamp(volume) + Step);

    /// <summary>One step quieter (Volume down), at least 0.</summary>
    public static int Down(int volume) => Clamp(Clamp(volume) - Step);

    /// <summary>A choice's menu text: "100%", "50%", "0% (silent)".</summary>
    public static string ChoiceName(int volume) => Clamp(volume).ToString(CultureInfo.InvariantCulture) + "%" + (volume <= 0 ? " (silent)" : "");

    /// <summary>The on-screen message after a change: "Volume 70%", "Sound muted".</summary>
    public static string Message(int volume, bool muted) => muted ? "Sound muted" : "Volume " + Clamp(volume).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>The menu label of the volume submenu, with the current level ("Volume (70%)", "Volume (muted)").</summary>
    public static string MenuLabel(int volume, bool muted) => "Volume (" + (muted ? "muted" : Clamp(volume).ToString(CultureInfo.InvariantCulture) + "%") + ")";

    /// <summary>The mute switch's menu text.</summary>
    public const string MuteText = "Mute";
    /// <summary>The volume submenu's description (one sentence, at most 90 characters).</summary>
    public const string MenuTip = "How loud the game plays; not saved in states or movies.";
    /// <summary>The mute switch's description.</summary>
    public const string MuteTip = "Silence the game's sound; the volume stays as set.";
}
