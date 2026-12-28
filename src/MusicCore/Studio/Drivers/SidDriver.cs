namespace MusicCore.Studio.Drivers;

/// <summary>
/// Notes on the SID (the MOS 6581 data sheet): frequency register = f x 2^24 / clock, 16 bits; the instrument's waveform, pulse
/// width and ADSR; the SID has no volume per voice, so the note's volume scales the sustain level; a note gates the voice on, a
/// release gates it off, a new note gates it off and on again.
/// </summary>
sealed class SidDriver(SoundChip chip, int variant, IReadOnlyList<Instrument> instruments) : ChipDriver(chip, variant, instruments)
{
    readonly double _clk = chip.ClockHz;
    readonly bool[] _gate = new bool[3];

    public override void Start() => W(24, 0x0F);

    static int Freq(double clk, double hz) => (int)Math.Clamp(Math.Round(hz * 16777216.0 / clk), 0, 0xFFFF);

    public override double Pitch(int track, double hz) => Freq(_clk, hz) * _clk / 16777216.0;

    public override void Update(int track, in Voice v)
    {
        int b = track * 7;
        bool on = v.On && v.Volume > 0 && v.Instrument != null;
        var inst = v.Instrument;
        int wave = (inst?.Get("wave", 4) ?? 4) & 0xF;
        if (on)
        {
            int f = Freq(_clk, v.Hz);
            W(b, f & 0xFF); W(b + 1, f >> 8);
            int pw = Math.Clamp(inst!.Get("pw", 2048), 0, 4095);
            W(b + 2, pw & 0xFF); W(b + 3, pw >> 8);
            W(b + 5, (inst.Get("ar", 0) & 15) << 4 | (inst.Get("dr", 9) & 15));
            int sl = (int)Math.Round(Math.Clamp(inst.Get("sl", 12), 0, 15) * Math.Clamp(v.Volume, 0, 1));
            W(b + 6, sl << 4 | (inst.Get("rr", 6) & 15));
            if (v.Trigger && _gate[track]) W(b + 4, wave << 4, true);
            W(b + 4, wave << 4 | 1, v.Trigger);
            _gate[track] = true;
        }
        else if (_gate[track])
        {
            W(b + 4, wave << 4, true);
            _gate[track] = false;
        }
    }
}
