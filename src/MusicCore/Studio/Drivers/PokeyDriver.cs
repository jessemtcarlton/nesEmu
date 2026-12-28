namespace MusicCore.Studio.Drivers;

/// <summary>
/// Notes on POKEY (the Atari 400/800 hardware manual's POKEY chapter): four channels clocked at 64 kHz (the machine clock / 28),
/// f = 64 kHz / (2 (AUDF + 1)); or, variant <see cref="Joined"/>, channels 1+2 and 3+4 joined into two 16-bit channels on the
/// machine clock, f = clock / (2 (AUDF + 7)); AUDC: distortion (bits 7-5) and volume 0-15.
/// </summary>
sealed class PokeyDriver(SoundChip chip, int variant, IReadOnlyList<Instrument> instruments) : ChipDriver(chip, variant, instruments)
{
    /// <summary>Variant bit: two 16-bit channels instead of four 8-bit ones.</summary>
    public const int Joined = 2;
    /// <summary>The 64 kHz clock of an NTSC machine (Hz).</summary>
    public const double Base64k = 1789790.0 / 28;
    readonly double _clk = chip.ClockHz;
    bool Pairs => (Variant & Joined) != 0;

    public override void Start()
    {
        W(15, 3);
        W(8, Pairs ? 0x78 : 0x00); // joined: channels 1 and 3 on the machine clock, 1+2 and 3+4 as 16-bit pairs
    }

    public override double Pitch(int track, double hz) => Pairs
        ? _clk / (2.0 * (Period(_clk / 2, hz, 7, 0, 0xFFFF) + 7))
        : _clk / 28 / (2.0 * (Period(_clk / 28 / 2, hz, 1, 0, 0xFF) + 1));

    public override void Update(int track, in Voice v)
    {
        bool on = v.On && v.Volume > 0 && v.Instrument != null;
        int dist = Math.Clamp(v.Instrument?.Get("dist", 5) ?? 5, 0, 7) << 5;
        int vol = on ? Level(v.Volume, 15) : 0;
        if (Pairs)
        {
            int lo = track * 4, hi = lo + 2; // AUDF/AUDC of channels 1 and 2 (or 3 and 4)
            W(lo + 1, 0);
            W(hi + 1, dist | vol);
            if (!on) return;
            int n = Period(_clk / 2, v.Hz, 7, 0, 0xFFFF);
            W(lo, n & 0xFF);
            W(hi, n >> 8);
            return;
        }
        W(track * 2 + 1, dist | vol);
        if (!on) return;
        W(track * 2, Period(_clk / 28 / 2, v.Hz, 1, 0, 0xFF));
    }
}
