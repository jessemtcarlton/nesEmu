namespace MusicCore.Studio.Drivers;

/// <summary>
/// Notes on the SN76489 (TI's data sheet; SMS Power's "SN76489" notes for the Sega variant): tone period N = clock / (32 f),
/// 10 bits; attenuation 15 - volume in 2 dB steps; noise at one of three fixed rates (the note picks it), white or periodic.
/// </summary>
sealed class Sn76489Driver(SoundChip chip, int variant, IReadOnlyList<Instrument> instruments) : ChipDriver(chip, variant, instruments)
{
    readonly double _clk = chip.ClockHz;

    public override double Pitch(int track, double hz) => track < 3 ? _clk / (32.0 * Period(_clk / 32, hz, 0, 1, 1023)) : hz;

    public override void Update(int track, in Voice v)
    {
        bool on = v.On && v.Volume > 0 && v.Instrument != null;
        int att = 15 - (on ? Level(v.Volume, 15) : 0);
        if (track < 3 && on)
        {
            int n = Period(_clk / 32, v.Hz, 0, 1, 1023);
            if (!Same(0x100 + track, n))
            {
                W(0, 0x80 | track << 5 | (n & 0xF), true);
                W(0, n >> 4 & 0x3F, true);
            }
        }
        if (track == 3 && on)
        {
            int ctrl = (v.Instrument!.Get("white", 1) != 0 ? 4 : 0) | (2 - NoiseLevel(v.Note, 3));
            if (!Same(0x103, ctrl) || v.Trigger) W(0, 0xE0 | ctrl, true); // a write restarts the noise's shift register
        }
        if (!Same(0x104 + track, att)) W(0, 0x90 | track << 5 | att, true);
    }
}
