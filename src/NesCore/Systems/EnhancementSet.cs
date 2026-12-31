namespace NesCore.Systems;

/// <summary>
/// The enhancement settings of every family (<see cref="EnhancementFamily"/>), as the apps keep them. Immutable: the UI thread
/// makes a new set with <see cref="With"/> and the emulation thread reads whichever set it last saw.
/// </summary>
public sealed class EnhancementSet
{
    static readonly EnhancementFamily[] Families = Enum.GetValues<EnhancementFamily>();
    readonly Enhancements[] _byFamily;

    EnhancementSet(Enhancements[] byFamily) => _byFamily = byFamily;

    /// <summary>Every family off.</summary>
    public static EnhancementSet Empty { get; } = new(new Enhancements[Families.Length]);

    /// <summary>The settings of <paramref name="family"/>.</summary>
    public Enhancements this[EnhancementFamily family] => (uint)family < (uint)_byFamily.Length ? _byFamily[(int)family] : Enhancements.Off;

    /// <summary>The settings for a game of <paramref name="system"/> (off for a system without enhancements).</summary>
    public Enhancements For(ConsoleSystem system) => this[FamilyOf(system)];

    /// <summary>A copy with <paramref name="family"/>'s settings replaced.</summary>
    public EnhancementSet With(EnhancementFamily family, Enhancements value)
    {
        if (family == EnhancementFamily.None) return this;
        var a = (Enhancements[])_byFamily.Clone();
        a[(int)family] = value;
        return new EnhancementSet(a);
    }

    /// <summary>The family whose settings a game of <paramref name="system"/> uses.</summary>
    public static EnhancementFamily FamilyOf(ConsoleSystem system) => system switch
    {
        ConsoleSystem.Sg1000 or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear => EnhancementFamily.Sega8,
        ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X or ConsoleSystem.SegaCd => EnhancementFamily.MegaDrive,
        ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd => EnhancementFamily.PcEngine,
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor => EnhancementFamily.GameBoy,
        ConsoleSystem.SuperNes => EnhancementFamily.SuperNes,
        ConsoleSystem.GameBoyAdvance => EnhancementFamily.GameBoyAdvance,
        ConsoleSystem.Msx or ConsoleSystem.Msx2 => EnhancementFamily.Msx,
        ConsoleSystem.Atari8Bit => EnhancementFamily.Atari8,
        _ => EnhancementFamily.None,
    };

    /// <summary>What a family's menu offers (with no game loaded too; a running core says exactly, <see cref="IEnhancedCore.Offered"/>).</summary>
    public static EnhancementKinds OfferedBy(EnhancementFamily family) => family switch
    {
        EnhancementFamily.GameBoy => EnhancementKinds.NoSpriteLimit | EnhancementKinds.Overclock | EnhancementKinds.ColourCorrection,
        EnhancementFamily.GameBoyAdvance => EnhancementKinds.NoSpriteLimit | EnhancementKinds.Overclock | EnhancementKinds.ColourCorrection | EnhancementKinds.HiResAffine,
        EnhancementFamily.SuperNes => EnhancementKinds.NoSpriteLimit | EnhancementKinds.Overclock | EnhancementKinds.HiResAffine | EnhancementKinds.SmoothPerspective,
        EnhancementFamily.None => EnhancementKinds.None,
        EnhancementFamily.Atari8 => EnhancementKinds.Overclock,
        _ => EnhancementKinds.NoSpriteLimit | EnhancementKinds.Overclock,
    };

    /// <summary>The settings key of a family ("enh_" + this on Android, the Enhancements dictionary's key on the desktop).</summary>
    public static string Key(EnhancementFamily family) => family switch
    {
        EnhancementFamily.Sega8 => "sega8",
        EnhancementFamily.MegaDrive => "md",
        EnhancementFamily.PcEngine => "pce",
        EnhancementFamily.GameBoy => "gb",
        EnhancementFamily.SuperNes => "snes",
        EnhancementFamily.GameBoyAdvance => "gba",
        EnhancementFamily.Msx => "msx",
        EnhancementFamily.Atari8 => "atari8",
        _ => "",
    };

    /// <summary>Every family with enhancements (for loading and saving the settings).</summary>
    public static IEnumerable<EnhancementFamily> All => Families.Where(f => f != EnhancementFamily.None);

    /// <summary>The per-line sprite limit of a family, for the menu text ("8 a line").</summary>
    public static string SpriteLimitText(EnhancementFamily family) => family switch
    {
        EnhancementFamily.Sega8 => "8 sprites a line (SG-1000: 4)",
        EnhancementFamily.MegaDrive => "20 sprites / 320 dots a line",
        EnhancementFamily.PcEngine => "16 sprites a line",
        EnhancementFamily.GameBoy => "10 sprites a line",
        EnhancementFamily.SuperNes => "32 sprites / 34 tiles a line",
        EnhancementFamily.Msx => "4 sprites a line (MSX2 modes: 8)",
        EnhancementFamily.GameBoyAdvance => "the sprite drawing time of a line",
        _ => "",
    };
}

/// <summary>
/// The rule both apps apply before every pass of frames (emulation thread, with the console lock held): the running core gets its
/// family's settings, except while a netplay session or a movie decides them (the host's set, the movie's set: see
/// <see cref="NetplaySession"/> and <see cref="MovieSession"/>); overclock is blocked whenever anybody in the session is in
/// RetroAchievements hardcore mode. When the session or movie ends, the next pass puts the user's settings back.
/// </summary>
public static class EnhancementGate
{
    /// <summary>See <see cref="EnhancementGate"/>. <paramref name="decided"/>: netplay or a movie is active.</summary>
    public static void BeforeFrames(IConsoleCore core, EnhancementSet settings, bool decided, bool hardcore)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (core is not IEnhancedCore ec) return;
        ec.OverclockBlocked = hardcore;
        if (decided || !core.IsLoaded) return;
        ec.Enhancements = settings.For(core.System);
    }
}
