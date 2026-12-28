using MusicCore.Studio.Chips;

namespace MusicCore.Studio.Drivers;

/// <summary>
/// Notes on the YM2612 (Yamaha's YM2612 / YM2608 register descriptions as the Sega Genesis Technical Manual gives them): an
/// instrument's operators (DT/MUL 30h, TL 40h, RS/AR 50h, AM/D1R 60h, D2R 70h, SL/RR 80h, slots in the order 1, 3, 2, 4) and
/// FB/ALG B0h, written when the note starts with a new instrument; the volume lowers the carriers' total level (0.75 dB steps);
/// F-number and block from f = F x (clock / 144) x 2^(block - 1) / 2^20, A4h before A0h; key on and off through 28h.
/// </summary>
sealed class Ym2612Driver(SoundChip chip, int variant, IReadOnlyList<Instrument> instruments) : ChipDriver(chip, variant, instruments)
{
    readonly double _rate = chip.ClockHz / 144;
    readonly Instrument?[] _inst = new Instrument?[6];
    readonly bool[] _keyed = new bool[6];
    static readonly int[] SlotOffset = [0, 8, 4, 12]; // operators 1-4 in register order (S1, S3, S2, S4 at +0, +4, +8, +C)

    /// <summary>Which operators are carriers in each algorithm (bit per operator 1-4).</summary>
    static readonly int[] Carriers = [0b1000, 0b1000, 0b1000, 0b1000, 0b1010, 0b1110, 0b1110, 0b1111];

    public override void Start()
    {
        W(0x22, 0); W(0x27, 0); W(0x2B, 0);
        for (int ch = 0; ch < 6; ch++)
        {
            W(0x28, Ym2612Chip.KeyCode(ch), true);
            W((ch / 3) << 8 | (0xB4 + ch % 3), 0xC0); // both speakers
        }
    }

    (int Block, int F) Freq(double hz)
    {
        for (int b = 0; b < 8; b++)
        {
            double f = hz * (1 << 20) / _rate / Math.Pow(2, b - 1);
            if (f < 2048) return (b, (int)Math.Clamp(Math.Round(f), 0, 2047));
        }
        return (7, 2047);
    }

    public override double Pitch(int track, double hz)
    {
        var (b, f) = Freq(hz);
        return f * _rate * Math.Pow(2, b - 1) / (1 << 20);
    }

    public override void Update(int track, in Voice v)
    {
        int part = track / 3, c = track % 3, p = part << 8;
        int code = Ym2612Chip.KeyCode(track);
        bool on = v.On && v.Volume > 0 && v.Instrument != null;
        var inst = v.Instrument;
        if (on && v.Trigger)
        {
            if (_keyed[track]) W(0x28, code, true);
            if (!ReferenceEquals(_inst[track], inst)) Load(p, c, inst!);
            _inst[track] = inst;
        }
        if (on)
        {
            int alg = Math.Clamp(inst!.Get("alg", 4), 0, 7);
            int atten = (int)Math.Round(-20 * Math.Log10(Math.Max(v.Volume, 1e-4)) / 0.75);
            for (int op = 0; op < 4; op++)
            {
                int tl = Math.Clamp(inst.Get($"op{op + 1}.tl", 0), 0, 127);
                if ((Carriers[alg] >> op & 1) != 0) tl = Math.Clamp(tl + atten, 0, 127);
                W(p | (0x40 + SlotOffset[op] + c), tl);
            }
            var (b, f) = Freq(v.Hz);
            int hi = b << 3 | f >> 8;
            bool hiChanged = !Same(0x1000 + track, hi);
            if (hiChanged) W(p | (0xA4 + c), hi, true);
            W(p | (0xA0 + c), f & 0xFF, hiChanged); // A4h is latched and taken in by the A0h write
        }
        if (on && (v.Trigger || !_keyed[track])) { W(0x28, 0xF0 | code, true); _keyed[track] = true; }
        else if (!on && _keyed[track]) { W(0x28, code, true); _keyed[track] = false; }
    }

    void Load(int p, int c, Instrument inst)
    {
        for (int op = 0; op < 4; op++)
        {
            string k = $"op{op + 1}.";
            int a = SlotOffset[op] + c;
            W(p | (0x30 + a), (inst.Get(k + "dt", 0) & 7) << 4 | (inst.Get(k + "mul", 1) & 15));
            W(p | (0x50 + a), (inst.Get(k + "rs", 0) & 3) << 6 | (inst.Get(k + "ar", 31) & 31));
            W(p | (0x60 + a), (inst.Get(k + "am", 0) & 1) << 7 | (inst.Get(k + "d1r", 0) & 31));
            W(p | (0x70 + a), inst.Get(k + "d2r", 0) & 31);
            W(p | (0x80 + a), (inst.Get(k + "sl", 0) & 15) << 4 | (inst.Get(k + "rr", 15) & 15));
            W(p | (0x90 + a), 0);
        }
        W(p | (0xB0 + c), (inst.Get("fb", 0) & 7) << 3 | (inst.Get("alg", 4) & 7));
    }
}
