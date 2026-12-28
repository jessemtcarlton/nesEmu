using MusicCore.Studio.Chips;
using NesCore.ChipStudio;

namespace MusicCore.Studio;

/// <summary>Makes the <see cref="SoundChip"/> of a kind, and names the kinds.</summary>
public static class SoundChips
{
    /// <summary>Every kind, in menu order.</summary>
    public static IReadOnlyList<ChipKind> All { get; } = Enum.GetValues<ChipKind>();

    /// <summary>A chip of <paramref name="kind"/> with options <paramref name="variant"/>; <paramref name="clockHz"/> 0 takes the
    /// kind's usual clock.</summary>
    public static SoundChip Create(ChipKind kind, int variant = 0, double clockHz = 0)
    {
        double c = clockHz > 0 ? clockHz : DefaultClock(kind);
        return kind switch
        {
            ChipKind.Apu2A03 => new Apu2A03Chip(variant, c),
            ChipKind.GbApu => new GbApuChip(c),
            ChipKind.Sn76489 => new Sn76489Chip(c),
            ChipKind.Ym2612 => new Ym2612Chip(c),
            ChipKind.HuC6280 => new HuC6280Chip(c),
            ChipKind.SDsp => new SDspChip(c),
            ChipKind.Ay8910 => new Ay8910Chip(c),
            ChipKind.Sid => new SidChip(variant, c),
            ChipKind.Pokey => new PokeyChip(c),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    /// <summary>A chip set up for a log: its kind, options and clock.</summary>
    public static SoundChip For(RegisterLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        return Create(log.Chip, log.Variant, log.ClockHz);
    }

    /// <summary>The clock the kind usually runs at (Hz): NTSC consoles, the PAL C64.</summary>
    public static double DefaultClock(ChipKind kind) => kind switch
    {
        ChipKind.Apu2A03 => Apu2A03Chip.NtscClock,
        ChipKind.GbApu => GbApuChip.DotClock,
        ChipKind.Sn76489 => Sn76489Chip.NtscClock,
        ChipKind.Ym2612 => Ym2612Chip.NtscClock,
        ChipKind.HuC6280 => HuC6280Chip.PsgClock,
        ChipKind.SDsp => SDspChip.SmpClock,
        ChipKind.Ay8910 => Ay8910Chip.MsxClock,
        ChipKind.Sid => SidChip.PalClock,
        ChipKind.Pokey => PokeyChip.NtscClock,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The kind's name for menus and files.</summary>
    public static string Name(ChipKind kind, int variant = 0) => kind switch
    {
        ChipKind.Apu2A03 => Apu2A03Chip.NameOf(variant),
        ChipKind.GbApu => "Game Boy APU",
        ChipKind.Sn76489 => "SN76489",
        ChipKind.Ym2612 => "YM2612",
        ChipKind.HuC6280 => "HuC6280 PSG",
        ChipKind.SDsp => "S-DSP",
        ChipKind.Ay8910 => "AY-3-8910",
        ChipKind.Sid => (variant & 1) != 0 ? "SID 8580" : "SID 6581",
        ChipKind.Pokey => (variant & Drivers.PokeyDriver.Joined) != 0 ? "POKEY (16-bit pairs)" : "POKEY",
        _ => kind.ToString(),
    };

    /// <summary>The short code used in song files ("2a03", "ym2612").</summary>
    public static string Code(ChipKind kind) => kind switch
    {
        ChipKind.Apu2A03 => "2a03", ChipKind.GbApu => "gb", ChipKind.Sn76489 => "sn76489", ChipKind.Ym2612 => "ym2612",
        ChipKind.HuC6280 => "huc6280", ChipKind.SDsp => "sdsp", ChipKind.Ay8910 => "ay8910", ChipKind.Sid => "sid", ChipKind.Pokey => "pokey",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The kind of a song file's code, or null.</summary>
    public static ChipKind? OfCode(string code) => All.Cast<ChipKind?>().FirstOrDefault(k => string.Equals(Code(k!.Value), code, StringComparison.OrdinalIgnoreCase));
}
