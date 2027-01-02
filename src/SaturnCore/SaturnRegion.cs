using NesCore.Media;

namespace SaturnCore;

/// <summary>
/// The console's area for a disc: the Saturn settings' region, or with "auto" the disc's own. A disc's IP lists the areas it is
/// for as symbols at 40h (J Japan, U North America, E Europe among them: Sega's disc format standards); the apps and the boot
/// test run a disc listing U as North American, else one listing J as Japanese, else one listing E as European, and pick the
/// BIOS of that region. The area code is what the SMPC's INTBACK answers (1 Japan, 4 North America, 0Ch Europe: SMPC manual).
/// </summary>
public static class SaturnRegion
{
    /// <summary>The setting's values, in the order the apps list them, with their labels.</summary>
    public static readonly (string Value, string Label)[] Choices =
        [("auto", "Automatic (the disc's)"), ("jp", "Japan"), ("us", "North America"), ("eu", "Europe (50 Hz)")];

    /// <summary>The region letter of a setting value ('J', 'U', 'E'), or '?' for automatic / unknown.</summary>
    public static char Of(string? setting) => setting switch { "jp" => 'J', "us" => 'U', "eu" => 'E', _ => '?' };

    /// <summary>The region a disc's IP asks for ('U', 'J' or 'E'; 'U' when it lists none of them or cannot be read).</summary>
    public static char OfDisc(CdImage disc)
    {
        ArgumentNullException.ThrowIfNull(disc);
        Span<byte> ip = stackalloc byte[CdImage.UserDataSize];
        if (disc.FirstDataTrack is not { } t || !disc.ReadUser(t.Start, ip)) return 'U';
        var areas = ip.Slice(0x40, 10);
        return areas.Contains((byte)'U') ? 'U' : areas.Contains((byte)'J') ? 'J' : areas.Contains((byte)'E') ? 'E' : 'U';
    }

    /// <summary>The region to run <paramref name="disc"/> in: the setting's, or the disc's with "auto" (or no setting).</summary>
    public static char For(string? setting, CdImage? disc) => Of(setting) is var r and not '?' ? r : disc != null ? OfDisc(disc) : 'U';

    /// <summary>The SMPC area code of a region letter: 1 Japan, 0Ch Europe, 4 North America (and anything else).</summary>
    public static byte AreaCode(char region) => region switch { 'J' => 1, 'E' => 0x0C, _ => 4 };
}
