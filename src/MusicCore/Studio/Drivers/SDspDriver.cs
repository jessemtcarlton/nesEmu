using MusicCore.Studio.Chips;

namespace MusicCore.Studio.Drivers;

/// <summary>
/// Notes on the S-DSP (fullsnes, "SNES APU DSP"): each instrument's wave becomes a looping BRR sample of 32 steps (two blocks,
/// shift 12, filter 0) in sound RAM with a directory entry at 0200h + 4 x instrument; at pitch 1000h a sample plays 32000 steps
/// a second, so one cycle sounds at 1000 Hz and P = f / 1000 x 4096; ADSR from the instrument; key on and off through KON / KOFF
/// once a tick for every voice together.
/// </summary>
sealed class SDspDriver(SoundChip chip, int variant, IReadOnlyList<Instrument> instruments) : ChipDriver(chip, variant, instruments)
{
    /// <summary>The pitch of a 32-step sample at P = 1000h.</summary>
    public const double BaseHz = 32000.0 / 32;
    /// <summary>The most instruments loaded as samples.</summary>
    public const int MaxSamples = 64;
    const int Directory = 0x0200, Samples = 0x1000, BlockBytes = 9;
    readonly bool[] _keyed = new bool[8];
    int _kon, _koff;


    public override void Start()
    {
        W(0x6C, 0x20, true); // FLG: echo writes off, not muted, not reset
        W(0x0C, 0x7F); W(0x1C, 0x7F); W(0x2C, 0); W(0x3C, 0);
        W(0x2D, 0); W(0x3D, 0); W(0x4D, 0); W(0x5C, 0, true); W(0x7D, 0);
        W(0x5D, Directory >> 8);
        for (int i = 0; i < Math.Min(MaxSamples, Instruments.Count); i++) LoadSample(i, Instruments[i]);
    }

    void LoadSample(int slot, Instrument inst)
    {
        int at = Samples + slot * 2 * BlockBytes;
        void R(int a, int v) => W(SDspChip.RamBase + a, v);
        R(Directory + slot * 4, at & 0xFF); R(Directory + slot * 4 + 1, at >> 8);
        R(Directory + slot * 4 + 2, at & 0xFF); R(Directory + slot * 4 + 3, at >> 8); // loop to the start
        foreach (var (block, header) in new[] { (0, 0xC0), (1, 0xC3) }) // shift 12, filter 0; the second block ends and loops
        {
            int b = at + block * BlockBytes;
            R(b, header);
            for (int k = 0; k < 8; k++)
            {
                int s0 = Nibble(inst.Wave[block * 16 + 2 * k]), s1 = Nibble(inst.Wave[block * 16 + 2 * k + 1]);
                R(b + 1 + k, (s0 & 0xF) << 4 | (s1 & 0xF));
            }
        }
    }

    /// <summary>A wave step 0-63 as a 4-bit signed BRR nibble.</summary>
    static int Nibble(int w) => Math.Clamp((int)Math.Round((w - 31.5) / 4.2), -8, 7);

    public override double Pitch(int track, double hz) => BaseHz * P(hz) / 4096.0;

    static int P(double hz) => (int)Math.Clamp(Math.Round(hz / BaseHz * 4096), 1, 0x3FFF);

    public override void Update(int track, in Voice v)
    {
        int b = track << 4;
        bool on = v.On && v.Volume > 0 && v.Instrument != null;
        if (on)
        {
            int slot = -1;
            for (int i = 0; i < Math.Min(MaxSamples, Instruments.Count); i++) if (ReferenceEquals(Instruments[i], v.Instrument)) { slot = i; break; }
            if (slot < 0) slot = 0;
            int vol = (int)Math.Round(Math.Clamp(v.Volume, 0, 1) * 0x7F);
            W(b, vol); W(b + 1, vol);
            int p = P(v.Hz);
            W(b + 2, p & 0xFF); W(b + 3, p >> 8);
            W(b + 4, slot);
            var inst = v.Instrument!;
            W(b + 5, 0x80 | (inst.Get("dr", 7) & 7) << 4 | (inst.Get("ar", 15) & 15));
            W(b + 6, (inst.Get("sl", 7) & 7) << 5 | (inst.Get("sr", 0) & 31));
            if (v.Trigger || !_keyed[track]) { _kon |= 1 << track; _keyed[track] = true; }
        }
        else if (_keyed[track]) { _koff |= 1 << track; _keyed[track] = false; }
    }

    public override void EndTick()
    {
        W(0x5C, _koff);
        if (_kon != 0) W(0x4C, _kon, true);
        _kon = _koff = 0;
    }
}
