using NesCore.Systems;

namespace NesAndroid;

/// <summary>Enhancements of the other consoles (NesCore.Systems.Enhancements) in each system's section of the menu: "Remove
/// sprite limit", "Overclock CPU", for the handhelds with a colour LCD "Colour correction", and the Super NES's and the GBA's
/// high-resolution Mode 7 / rotation. Off by default; kept per family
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

    Enhancements EnhancementsOf(EnhancementFamily family) => _host.EnhancementSettings[family];

    /// <summary>Settings > Enhancements: the rows of each family (Remove sprite limit, Overclock CPU, Colour correction), one row a
    /// family as the model has them; a system's page shows its family's rows too.</summary>
    void BindEnhancementRows()
    {
        Bind("sprites.sega8", () => SpriteLimitRow(EnhancementFamily.Sega8), [EnhancementPref(EnhancementFamily.Sega8)]);
        Bind("sprites.md", () => SpriteLimitRow(EnhancementFamily.MegaDrive), [EnhancementPref(EnhancementFamily.MegaDrive)]);
        Bind("sprites.pce", () => SpriteLimitRow(EnhancementFamily.PcEngine), [EnhancementPref(EnhancementFamily.PcEngine)]);
        Bind("sprites.gb", () => SpriteLimitRow(EnhancementFamily.GameBoy), [EnhancementPref(EnhancementFamily.GameBoy)]);
        Bind("sprites.snes", () => SpriteLimitRow(EnhancementFamily.SuperNes), [EnhancementPref(EnhancementFamily.SuperNes)]);
        Bind("sprites.gba", () => SpriteLimitRow(EnhancementFamily.GameBoyAdvance), [EnhancementPref(EnhancementFamily.GameBoyAdvance)]);
        Bind("sprites.msx", () => SpriteLimitRow(EnhancementFamily.Msx), [EnhancementPref(EnhancementFamily.Msx)]);
        Bind("overclock.sega8", () => OverclockRow(EnhancementFamily.Sega8), [EnhancementPref(EnhancementFamily.Sega8)]);
        Bind("overclock.md", () => OverclockRow(EnhancementFamily.MegaDrive), [EnhancementPref(EnhancementFamily.MegaDrive)]);
        Bind("overclock.pce", () => OverclockRow(EnhancementFamily.PcEngine), [EnhancementPref(EnhancementFamily.PcEngine)]);
        Bind("overclock.gb", () => OverclockRow(EnhancementFamily.GameBoy), [EnhancementPref(EnhancementFamily.GameBoy)]);
        Bind("overclock.snes", () => OverclockRow(EnhancementFamily.SuperNes), [EnhancementPref(EnhancementFamily.SuperNes)]);
        Bind("overclock.gba", () => OverclockRow(EnhancementFamily.GameBoyAdvance), [EnhancementPref(EnhancementFamily.GameBoyAdvance)]);
        Bind("overclock.msx", () => OverclockRow(EnhancementFamily.Msx), [EnhancementPref(EnhancementFamily.Msx)]);
        Bind("overclock.atari8", () => OverclockRow(EnhancementFamily.Atari8), [EnhancementPref(EnhancementFamily.Atari8)]);
        Bind("colour.gb", () => ColourRow(EnhancementFamily.GameBoy), [EnhancementPref(EnhancementFamily.GameBoy)]);
        Bind("colour.gba", () => ColourRow(EnhancementFamily.GameBoyAdvance), [EnhancementPref(EnhancementFamily.GameBoyAdvance)]);
        Bind("hires.snes", () => HiResRow(EnhancementFamily.SuperNes), [EnhancementPref(EnhancementFamily.SuperNes)]);
        Bind("smooth.snes", () => SmoothRow(EnhancementFamily.SuperNes), [EnhancementPref(EnhancementFamily.SuperNes)]);
        Bind("hires.gba", () => HiResRow(EnhancementFamily.GameBoyAdvance), [EnhancementPref(EnhancementFamily.GameBoyAdvance)]);
    }

    static string EnhancementPref(EnhancementFamily family) => PrefEnhancePrefix + EnhancementSet.Key(family);

    /// <summary>Why an enhancement is greyed now: netplay and movies run every player's game the same (the host's choice).</summary>
    string? EnhancementOff() => _host.NetplayActive || _host.Movies.Active ? "Off in netplay and movies." : null;

    void SpriteLimitRow(EnhancementFamily family)
    {
        Toggle(RL, () => EnhancementsOf(family).NoSpriteLimit, v => SetEnhancements(family, EnhancementsOf(family) with { NoSpriteLimit = v }), () => EnhancementOff() == null,
            help: "Draws every sprite past the console's limit: less flicker. Only the picture changes.");
        string limit = EnhancementSet.SpriteLimitText(family); // "the sprite drawing time of a line" on the GBA names its own owner
        Caption(() => EnhancementOff() ?? $"Every sprite is drawn, past {(limit.StartsWith("the ", StringComparison.Ordinal) ? limit : "the console's " + limit)}; games run as on the console.");
    }

    void OverclockRow(EnhancementFamily family)
    {
        var names = Enhancements.OverclockSteps.Select(p => p == 0 ? "Off" : "+" + p + "%").ToArray();
        bool NotOffered() => _host.IsLoaded && _host.Core is IEnhancedCore ec && EnhancementSet.FamilyOf(_host.Core.System) == family && (ec.Offered & EnhancementKinds.Overclock) == 0;
        Choice(RL, names, () => Array.IndexOf(Enhancements.OverclockSteps, EnhancementsOf(family).Overclock),
            i => SetEnhancements(family, EnhancementsOf(family) with { Overclock = Enhancements.OverclockSteps[Math.Clamp(i, 0, Enhancements.OverclockSteps.Length - 1)] }),
            () => EnhancementOff() == null && !_host.Hardcore && !NotOffered(),
            help: "Extra CPU time each frame: games slow down less. A few misbehave. Off in hardcore mode.");
        Caption(() => (EnhancementOff() ?? (_host.Hardcore ? "Off in hardcore mode." : NotOffered() ? "The running game's console has no overclock." : "")
            + (family == EnhancementFamily.MegaDrive ? " Not for 32X and Sega CD games." : "")).Trim());
    }

    /// <summary>High-resolution Mode 7 (Super NES) or rotation (GBA): Off, 2x, 3x, 4x (picture only).</summary>
    void HiResRow(EnhancementFamily family)
    {
        var names = Enhancements.HiResSteps.Select(p => p == 0 ? "Off" : p + "x").ToArray();
        Choice(RL, names, () => Math.Max(0, Array.IndexOf(Enhancements.HiResSteps, EnhancementsOf(family).HiResAffine)),
            i => SetEnhancements(family, EnhancementsOf(family) with { HiResAffine = Enhancements.HiResSteps[Math.Clamp(i, 0, Enhancements.HiResSteps.Length - 1)] }),
            help: family == EnhancementFamily.SuperNes ? "Draws Mode 7 at 2-4 times the console's resolution. Only the picture changes."
                : "Draws rotated and scaled layers at 2-4 times the resolution. Only the picture changes.");
    }

    void SmoothRow(EnhancementFamily family) =>
        Toggle(RL, () => EnhancementsOf(family).SmoothPerspective, v => SetEnhancements(family, EnhancementsOf(family) with { SmoothPerspective = v }),
            help: "Blends Mode 7's matrix from line to line: a smooth floor. With high-resolution Mode 7.");

    void ColourRow(EnhancementFamily family) =>
        Toggle(RL, () => EnhancementsOf(family).ColourCorrection, v => SetEnhancements(family, EnhancementsOf(family) with { ColourCorrection = v }),
            help: "The colours of the console's own screen.");
}
