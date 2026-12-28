namespace MusicCore.Studio.Drivers;

/// <summary>
/// Notes on the AY-3-8910 (General Instrument's data sheet): tone period = clock / (16 f), 12 bits; level 0-15; the mixer (R7)
/// turns each channel's tone and noise on (bits clear), set once a tick from every track's instrument; the noise period from the
/// note.
/// </summary>
sealed class Ay8910Driver(SoundChip chip, int variant, IReadOnlyList<Instrument> instruments) : ChipDriver(chip, variant, instruments)
{
    readonly double _clk = chip.ClockHz;
    int _mixer = 0x3F;

    public override void Start() => W(7, 0x38);

    public override double Pitch(int track, double hz) => _clk / (16.0 * Period(_clk / 16, hz, 0, 1, 0xFFF));

    public override void Update(int track, in Voice v)
    {
        bool on = v.On && v.Volume > 0 && v.Instrument != null;
        int c = track;
        bool tone = on && v.Instrument!.Get("tone", 1) != 0, noise = on && v.Instrument!.Get("noise", 0) != 0;
        if (!tone) _mixer |= 1 << c; else _mixer &= ~(1 << c);
        if (!noise) _mixer |= 8 << c; else _mixer &= ~(8 << c);
        W(8 + c, on ? Level(v.Volume, 15) : 0);
        if (!on) return;
        int t = Period(_clk / 16, v.Hz, 0, 1, 0xFFF);
        W(2 * c, t & 0xFF);
        W(2 * c + 1, t >> 8);
        if (noise) W(6, 31 - NoiseLevel(v.Note, 32));
    }

    public override void EndTick() => W(7, _mixer & 0x3F | 0xC0);
}
