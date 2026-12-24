using NesCore.Systems;

namespace NesAndroid;

/// <summary>Enhancements of the other consoles (NesCore.Systems.Enhancements) in each system's section of the menu: "Remove
/// sprite limit", "Overclock CPU" and, for the handhelds with a colour LCD, "Colour correction". Off by default; kept per family
/// as "enh_&lt;key&gt;" (Enhancements.ToText). The host hands the running core its family's set before each pass of frames
/// (EnhancementGate), the same rule as the desktop's.</summary>
public partial class MainActivity
{
    const string PrefEnhancePrefix = "enh_";

    void LoadEnhancementPrefs()
    {
        var set = EnhancementSet.Empty;
        foreach (var f in EnhancementSet.All) set = set.With(f, Enhancements.Parse(Store.GetString(PrefEnhancePrefix + EnhancementSet.Key(f), "")));
        _host.EnhancementSettings = set;
    }

    void SetEnhancements(EnhancementFamily family, Enhancements value)
    {
        _host.EnhancementSettings = _host.EnhancementSettings.With(family, value);
        Store.Edit()!.PutString(PrefEnhancePrefix + EnhancementSet.Key(family), value.ToText())!.Apply();
    }

    /// <summary>The family's enhancement rows, at the end of its section.</summary>
    void EnhancementRows(EnhancementFamily family)
    {
        var offered = EnhancementSet.OfferedBy(family);
        Enhancements Now() => _host.EnhancementSettings[family];
        if ((offered & EnhancementKinds.NoSpriteLimit) != 0)
        {
            Toggle("Remove sprite &limit (less flicker)", () => Now().NoSpriteLimit, v => SetEnhancements(family, Now() with { NoSpriteLimit = v }), () => !_host.NetplayActive && !_host.Movies.Active,
                help: "Draws every sprite past the console's limit: less flicker. Only the picture changes.");
            Caption(() => _host.NetplayActive || _host.Movies.Active ? "Off in netplay and movies." : "");
        }
        var names = Enhancements.OverclockSteps.Select(p => p == 0 ? "Off" : "+" + p + "%").ToArray();
        Choice("Overclock CPU (reduce slowdown)", names, () => Array.IndexOf(Enhancements.OverclockSteps, Now().Overclock),
            i => SetEnhancements(family, Now() with { Overclock = Enhancements.OverclockSteps[Math.Clamp(i, 0, Enhancements.OverclockSteps.Length - 1)] }),
            () => !_host.NetplayActive && !_host.Movies.Active && !_host.Hardcore && !(_host.IsLoaded && _host.Core is IEnhancedCore ec
                && EnhancementSet.FamilyOf(_host.Core.System) == family && (ec.Offered & EnhancementKinds.Overclock) == 0),
            help: "Extra CPU time each frame: games slow down less. A few misbehave. Off in hardcore mode.");
        if ((offered & EnhancementKinds.ColourCorrection) != 0)
            Toggle("Colour correction (LCD colours)", () => Now().ColourCorrection, v => SetEnhancements(family, Now() with { ColourCorrection = v }));
        Caption(() => ((offered & EnhancementKinds.NoSpriteLimit) != 0
                ? $"Sprite limit: every sprite is drawn, past the console's {EnhancementSet.SpriteLimitText(family)}; games run as on the console. " : "")
            + "Overclock: extra CPU time each frame so games slow down less; off in hardcore mode"
            + (family == EnhancementFamily.MegaDrive ? " and for 32X and Sega CD games" : "") + ". In netplay everybody runs the host's choice."
            + ((offered & EnhancementKinds.ColourCorrection) != 0 ? " Colour correction: the colours of the console's own screen." : ""));
    }
}
