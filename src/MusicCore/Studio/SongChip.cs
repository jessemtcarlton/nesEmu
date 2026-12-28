using NesCore.ChipStudio;

namespace MusicCore.Studio;

/// <summary>A chip of a song with its place in the mixer: volume, pan, mute, and a mute and volume per track.</summary>
public sealed class SongChip
{
    /// <summary>A chip of <paramref name="kind"/> with options <paramref name="variant"/>.</summary>
    public SongChip(ChipKind kind, int variant)
    {
        Kind = kind;
        Variant = variant;
        Tracks = ChipDriver.Layout(kind, variant).Count;
        TrackMuted = new bool[Tracks];
        TrackVolume = new float[Tracks];
        Array.Fill(TrackVolume, 1f);
    }

    /// <summary>Which chip.</summary>
    public ChipKind Kind { get; }
    /// <summary>The chip's options (for the 2A03 the expansion chips; for the SID 1 = 8580; for POKEY 2 = two 16-bit channels).</summary>
    public int Variant { get; }
    /// <summary>The chip's clock in Hz; 0 for the usual one.</summary>
    public double ClockHz { get; set; }
    /// <summary>The song tracks this chip has.</summary>
    public int Tracks { get; }
    /// <summary>The chip's level in the mix (0-2).</summary>
    public float Volume { get; set; } = 1f;
    /// <summary>Left -1 to right 1.</summary>
    public float Pan { get; set; }
    /// <summary>The whole chip left out of the mix.</summary>
    public bool Muted { get; set; }
    /// <summary>Per track: left out of the mix (the chip's channel is muted).</summary>
    public bool[] TrackMuted { get; }
    /// <summary>Per track: a factor on every volume the track plays (0-1).</summary>
    public float[] TrackVolume { get; }

    /// <summary>"2A03 + VRC6", "YM2612".</summary>
    public string Name => SoundChips.Name(Kind, Variant);
}
