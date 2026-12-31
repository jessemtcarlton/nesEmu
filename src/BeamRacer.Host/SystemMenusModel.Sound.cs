using NesCore.Audio;

namespace NesEmu;

// The sound chips' output-only choices that more than one system's menu has.
public sealed partial class SystemMenusModel
{
    public const string InterpolationText = "Sound &interpolation";
    public const string InterpolationTip = NesCore.Audio.SampleInterpolator.Tip;

    /// <summary>The choices' menu names (SampleInterpolator.Names with their access keys), in enum order.</summary>
    static readonly string[] InterpolationNames = ["&Gaussian (console)", "&Cubic", "&Sinc", "&None / linear"];

    /// <summary>Sets the Super NES S-DSP's and the PlayStation SPU's interpolation from <paramref name="s"/> (every running and
    /// new chip without its own choice follows it at once, the SPC player too).</summary>
    public static void ApplyInterpolation(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        SnesCore.SnesDsp.DefaultInterpolation = SampleInterpolator.FromNumber(s.SnesInterpolation);
        Ps1Core.Spu.DefaultInterpolation = SampleInterpolator.FromNumber(s.Ps1Interpolation);
    }

    /// <summary>A system's Sound interpolation menu (Gaussian, cubic, sinc, linear: NesCore.Audio.SampleInterpolation), kept in
    /// the setting <paramref name="get"/> / <paramref name="set"/> reach. Output only: allowed in hardcore mode, netplay and
    /// movies, as the emulated state does not change.</summary>
    SettingsMenuItem InterpolationMenu(Func<int> get, Action<int> set, string row)
    {
        var items = new List<SettingsMenuItem>();
        int now = (int)SampleInterpolator.FromNumber(get());
        for (int i = 0; i < InterpolationNames.Length; i++)
        {
            int k = i;
            items.Add(new SettingsMenuItem(InterpolationNames[i], now == k, true, () =>
            {
                set(k);
                ApplyInterpolation(_settings);
                _settings.Save();
            }, Row: row));
        }
        return Menu(InterpolationText, items, InterpolationTip);
    }
}
