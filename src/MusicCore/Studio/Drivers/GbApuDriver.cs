namespace MusicCore.Studio.Drivers;

/// <summary>
/// Notes on the Game Boy's APU (Pan Docs, "Audio registers"): pulse period x = 2048 - 131072 / f, wave 2048 - 65536 / f; the
/// volume is the envelope's start value, so a change of volume retriggers the channel; the wave channel's four levels (mute,
/// 25%, 50%, 100%); noise from the clock shift (the note) and the 7-bit width setting.
/// </summary>
sealed class GbApuDriver(SoundChip chip, int variant, IReadOnlyList<Instrument> instruments) : ChipDriver(chip, variant, instruments)
{
    readonly int[] _vol = [-1, -1, -1, -1];
    Instrument? _wave;

    public override void Start()
    {
        W(0xFF26, 0x80, true);
        W(0xFF24, 0x77);
        W(0xFF25, 0xFF);
        W(0xFF10, 0x00);
    }

    public override double Pitch(int track, double hz) => track switch
    {
        0 or 1 => 131072.0 / (2048 - Reg(131072, hz)),
        2 => 65536.0 / (2048 - Reg(65536, hz)),
        _ => hz,
    };

    public override void Update(int track, in Voice v)
    {
        bool on = v.On && v.Volume > 0 && v.Instrument != null;
        switch (track)
        {
            case 0:
            case 1:
            {
                int b = track == 0 ? 0xFF10 : 0xFF15;
                int vol = on ? Level(v.Volume, 15) : 0;
                W(b + 1, Math.Clamp(v.Instrument?.Get("duty", 2) ?? 2, 0, 3) << 6);
                int x = Reg(131072, v.Hz);
                bool retrigger = on && (v.Trigger || vol != _vol[track]);
                if (vol != _vol[track] || v.Trigger) W(b + 2, vol << 4, true); // envelope period 0: the level holds; 0 turns the DAC off
                _vol[track] = vol;
                if (!on) break;
                W(b + 3, x & 0xFF);
                W(b + 4, x >> 8 | (retrigger ? 0x80 : 0), retrigger);
                break;
            }
            case 2:
            {
                int level = !on ? 0 : v.Volume > 0.75 ? 1 : v.Volume > 0.4 ? 2 : 3; // NR32: 1 = 100%, 2 = 50%, 3 = 25%
                bool load = on && (v.Trigger || !ReferenceEquals(_wave, v.Instrument));
                if (load)
                {
                    _wave = v.Instrument;
                    W(0xFF1A, 0x00, true); // DAC off while wave RAM is written
                    for (int k = 0; k < 16; k++) W(0xFF30 + k, (v.Instrument!.Wave[2 * k] >> 2) << 4 | v.Instrument.Wave[2 * k + 1] >> 2, true);
                }
                W(0xFF1A, on ? 0x80 : 0x00, load);
                W(0xFF1C, level << 5);
                if (!on) break;
                int x = Reg(65536, v.Hz);
                W(0xFF1D, x & 0xFF);
                W(0xFF1E, x >> 8 | (load || v.Trigger ? 0x80 : 0), load || v.Trigger);
                break;
            }
            case 3:
            {
                int vol = on ? Level(v.Volume, 15) : 0;
                bool retrigger = on && (v.Trigger || vol != _vol[3]);
                if (vol != _vol[3] || v.Trigger) W(0xFF21, vol << 4, true);
                _vol[3] = vol;
                if (!on) break;
                int shift = 13 - NoiseLevel(v.Note, 14);
                W(0xFF22, shift << 4 | ((v.Instrument!.Get("width", 0) != 0 ? 1 : 0) << 3));
                if (retrigger) W(0xFF23, 0x80, true);
                break;
            }
        }
    }

    /// <summary>x for pitch = k / (2048 - x), 0-2047.</summary>
    static int Reg(double k, double hz) => hz <= 0 ? 0 : (int)Math.Clamp(Math.Round(2048 - k / hz), 0, 2047);
}
