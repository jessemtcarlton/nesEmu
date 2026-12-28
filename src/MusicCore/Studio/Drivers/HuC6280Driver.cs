namespace MusicCore.Studio.Drivers;

/// <summary>
/// Notes on the HuC6280's PSG (the PSG notes in the MagicKit documentation and pcetech.txt): select the channel (register 0),
/// write its 32-step wave with the channel off, period = clock / (32 f), 12 bits; volume 0-31 with the channel on (register 4
/// bit 7); channels 5 and 6 can play noise instead (register 7).
/// </summary>
sealed class HuC6280Driver(SoundChip chip, int variant, IReadOnlyList<Instrument> instruments) : ChipDriver(chip, variant, instruments)
{
    readonly double _clk = chip.ClockHz;
    readonly Instrument?[] _wave = new Instrument?[6];
    int _selected = -1;

    public override void Start()
    {
        W(1, 0xFF);
        for (int c = 0; c < 6; c++) { Select(c); Reg(c, 5, 0xFF); Reg(c, 4, 0); }
    }

    public override double Pitch(int track, double hz) => _clk / (32.0 * Period(_clk / 32, hz, 0, 1, 0xFFF));

    void Select(int c)
    {
        if (_selected == c) return;
        _selected = c;
        W(0, c, true);
    }

    void Reg(int c, int reg, int value, bool force = false)
    {
        if (!force && Same(0x100 + c * 16 + reg, value)) return;
        if (force) Same(0x100 + c * 16 + reg, value);
        Select(c);
        W(reg, value, true);
    }

    public override void Update(int track, in Voice v)
    {
        int c = track;
        bool on = v.On && v.Volume > 0 && v.Instrument != null;
        bool noise = c >= 4 && on && v.Instrument!.Get("noise", 0) != 0;
        if (on && !noise && (v.Trigger || !ReferenceEquals(_wave[c], v.Instrument)))
        {
            _wave[c] = v.Instrument;
            Reg(c, 4, 0x40, true); // DDA on with the channel off: the wave's write position back to 0
            Reg(c, 4, 0x00, true);
            for (int k = 0; k < 32; k++) Reg(c, 6, v.Instrument!.Wave[k] >> 1, true);
        }
        if (c >= 4) Reg(c, 7, noise ? 0x80 | (0x1F - NoiseLevel(v.Note, 32)) : 0);
        if (on)
        {
            int t = Period(_clk / 32, v.Hz, 0, 1, 0xFFF);
            Reg(c, 2, t & 0xFF);
            Reg(c, 3, t >> 8);
        }
        Reg(c, 4, on ? 0x80 | Level(v.Volume, 31) : 0);
    }
}
