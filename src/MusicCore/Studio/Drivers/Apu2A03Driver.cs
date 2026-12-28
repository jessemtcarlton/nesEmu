using MusicCore.Studio.Chips;

namespace MusicCore.Studio.Drivers;

/// <summary>
/// Notes on the 2A03 and its expansion chips, from their register descriptions (NESdev wiki: APU, VRC6 audio, MMC5 audio, Namco
/// 163 audio, Sunsoft 5B audio, FDS audio). Pulse: period = clock / (16 f) - 1, constant volume; triangle: clock / (32 f) - 1,
/// silenced through its linear counter; noise: the note picks one of the 16 periods; VRC6 saw: clock / (14 f) - 1, the rate as
/// volume; Namco 163: four channels of 32-step waves, frequency = f x 15 x 65536 x channels x 32 / clock; 5B: clock / (32 f);
/// FDS: a 64-step wave, frequency = f x 65536 x 64 / clock, the gain as volume.
/// </summary>
sealed class Apu2A03Driver : ChipDriver
{
    /// <summary>Namco 163 channels the studio uses (their waves fill the 64 bytes below the channel registers).</summary>
    public const int N163Channels = 4;
    const int N163Length = 32;
    readonly Apu2A03Chip _chip;
    readonly double _clk;
    readonly Instrument?[] _wave;
    readonly bool[] _sounding;

    public Apu2A03Driver(SoundChip chip, int variant, IReadOnlyList<Instrument> instruments) : base(chip, variant, instruments)
    {
        _chip = (Apu2A03Chip)chip;
        _clk = chip.ClockHz;
        _wave = new Instrument?[Tracks.Count];
        _sounding = new bool[Tracks.Count];
    }

    /// <summary>The pitch of Namco 163 frequency <paramref name="freq"/> with the studio's four channels of 32 steps.</summary>
    public static double N163Hz(double clk, int freq) => freq * clk / (15.0 * 65536 * N163Channels * N163Length);
    /// <summary>The pitch of FDS frequency <paramref name="freq"/>.</summary>
    public static double FdsHz(double clk, int freq) => freq * clk / (65536.0 * 64);

    enum Part { Pulse, Triangle, Noise, VrcPulse, VrcSaw, Mmc5, N163, S5b, Fds }

    (Part Part, int Index) What(int track)
    {
        int ch = Tracks[track].ChipChannel;
        if (ch < 2) return (Part.Pulse, ch);
        if (ch == 2) return (Part.Triangle, 0);
        if (ch == 3) return (Part.Noise, 0);
        if (_chip.Vrc6Channel >= 0 && ch >= _chip.Vrc6Channel && ch < _chip.Vrc6Channel + 3) return ch - _chip.Vrc6Channel == 2 ? (Part.VrcSaw, 2) : (Part.VrcPulse, ch - _chip.Vrc6Channel);
        if (_chip.Mmc5Channel >= 0 && ch >= _chip.Mmc5Channel && ch < _chip.Mmc5Channel + 2) return (Part.Mmc5, ch - _chip.Mmc5Channel);
        if (_chip.N163Channel >= 0 && ch >= _chip.N163Channel && ch < _chip.N163Channel + 8) return (Part.N163, ch - _chip.N163Channel);
        if (_chip.S5bChannel >= 0 && ch >= _chip.S5bChannel && ch < _chip.S5bChannel + 3) return (Part.S5b, ch - _chip.S5bChannel);
        return (Part.Fds, 0);
    }

    public override void Start()
    {
        W(0x4015, 0x0F, true);
        W(0x4017, 0x40, true);
        W(0x4001, 0x08); W(0x4005, 0x08); // sweep off, negated: a high period is never muted by the sweep's target
        W(0x4008, 0x80);
        if (_chip.Vrc6Channel >= 0) W(0x9003, 0);
        if (_chip.Mmc5Channel >= 0) W(0x5015, 0x03, true);
        if (_chip.N163Channel >= 0) NRam(0x7F, (N163Channels - 1) << 4);
        if (_chip.S5bChannel >= 0) SReg(7, 0x38); // tones on, noise off
        if (_chip.FdsChannel >= 0) { W(0x4080, 0x80); W(0x4087, 0x80); W(0x408A, 0xFF); }
    }

    public override double Pitch(int track, double hz)
    {
        var (part, _) = What(track);
        return part switch
        {
            Part.Pulse or Part.Mmc5 => _clk / (16.0 * (Period(_clk / 16, hz, 1, 8, 0x7FF) + 1)),
            Part.Triangle => _clk / (32.0 * (Period(_clk / 32, hz, 1, 2, 0x7FF) + 1)),
            Part.VrcPulse => _clk / (16.0 * (Period(_clk / 16, hz, 1, 0, 0xFFF) + 1)),
            Part.VrcSaw => _clk / (14.0 * (Period(_clk / 14, hz, 1, 0, 0xFFF) + 1)),
            Part.S5b => _clk / (32.0 * Period(_clk / 32, hz, 0, 1, 0xFFF)),
            Part.N163 => N163Hz(_clk, N163Freq(hz)),
            Part.Fds => FdsHz(_clk, FdsFreq(hz)),
            _ => hz,
        };
    }

    int N163Freq(double hz) => (int)Math.Clamp(Math.Round(hz * 15.0 * 65536 * N163Channels * N163Length / _clk), 0, 0x3FFFF);
    int FdsFreq(double hz) => (int)Math.Clamp(Math.Round(hz * 65536.0 * 64 / _clk), 0, 0xFFF);

    public override void Update(int track, in Voice v)
    {
        var (part, i) = What(track);
        var inst = v.Instrument;
        bool on = v.On && v.Volume > 0 && inst != null;
        double hz = v.Hz;
        switch (part)
        {
            case Part.Pulse:
            case Part.Mmc5:
            {
                int b = part == Part.Pulse ? 0x4000 + i * 4 : 0x5000 + i * 4;
                int duty = Math.Clamp(inst?.Get("duty", 2) ?? 2, 0, 3);
                int t = Period(_clk / 16, hz, 1, 8, 0x7FF);
                W(b, duty << 6 | 0x30 | (on ? Level(v.Volume, 15) : 0));
                if (!on) break;
                W(b + 2, t & 0xFF);
                W(b + 3, t >> 8 | 0xF8, v.Trigger);
                break;
            }
            case Part.Triangle:
            {
                W(0x4008, on ? 0xFF : 0x80);
                if (!on) break;
                int t = Period(_clk / 32, hz, 1, 2, 0x7FF);
                W(0x400A, t & 0xFF);
                W(0x400B, t >> 8 | 0xF8, v.Trigger);
                break;
            }
            case Part.Noise:
                W(0x400C, 0x30 | (on ? Level(v.Volume, 15) : 0));
                if (!on) break;
                W(0x400E, (inst!.Get("mode", 0) != 0 ? 0x80 : 0) | (15 - NoiseLevel(v.Note, 16)));
                if (v.Trigger) W(0x400F, 0xF8, true);
                break;
            case Part.VrcPulse:
            {
                int b = 0x9000 + i * 0x1000;
                int duty = inst?.Params.TryGetValue("vduty", out int vd) == true ? vd : new[] { 1, 3, 7, 3 }[Math.Clamp(inst?.Get("duty", 2) ?? 2, 0, 3)];
                W(b, (duty & 7) << 4 | (on ? Level(v.Volume, 15) : 0));
                if (!on) break;
                int t = Period(_clk / 16, hz, 1, 0, 0xFFF);
                W(b + 1, t & 0xFF);
                W(b + 2, 0x80 | t >> 8);
                break;
            }
            case Part.VrcSaw:
            {
                W(0xB000, on ? Level(v.Volume, 42) : 0);
                if (!on) break;
                int t = Period(_clk / 14, hz, 1, 0, 0xFFF);
                W(0xB001, t & 0xFF);
                W(0xB002, 0x80 | t >> 8);
                break;
            }
            case Part.N163:
            {
                int b = 0x78 - 8 * i;
                int count = i == 0 ? (N163Channels - 1) << 4 : 0;
                if (i >= N163Channels) break;
                if (on && (v.Trigger || !ReferenceEquals(_wave[track], inst)))
                {
                    _wave[track] = inst;
                    for (int k = 0; k < N163Length / 2; k++)
                        NRam(i * 16 + k, inst!.Wave[2 * k] >> 2 | (inst.Wave[2 * k + 1] >> 2) << 4);
                }
                NRam(b + 7, count | (on ? Level(v.Volume, 15) : 0));
                if (!on) break;
                int f = N163Freq(hz);
                NRam(b, f & 0xFF);
                NRam(b + 2, f >> 8 & 0xFF);
                NRam(b + 4, (256 - N163Length) & 0xFC | f >> 16 & 3);
                NRam(b + 6, i * N163Length);
                break;
            }
            case Part.S5b:
            {
                SReg(8 + i, on ? Level(v.Volume, 15) : 0);
                if (!on) break;
                int t = Period(_clk / 32, hz, 0, 1, 0xFFF);
                SReg(2 * i, t & 0xFF);
                SReg(2 * i + 1, t >> 8);
                break;
            }
            case Part.Fds:
            {
                if (on && (v.Trigger || !ReferenceEquals(_wave[track], inst)))
                {
                    _wave[track] = inst;
                    W(0x4089, 0x80, true); // wave RAM writable while bit 7 is set
                    for (int k = 0; k < 64; k++) W(0x4040 + k, inst!.Wave[k / 2], true);
                    W(0x4089, 0x00, true);
                }
                W(0x4080, 0x80 | (on ? Level(v.Volume, 32) : 0));
                if (!on) break;
                int f = FdsFreq(hz);
                W(0x4082, f & 0xFF);
                W(0x4083, f >> 8);
                break;
            }
        }
        _sounding[track] = on;
    }

    /// <summary>A byte of the Namco 163's RAM, through its address port ($F800) and data port ($4800).</summary>
    void NRam(int addr, int value)
    {
        if (Same(Apu2A03Chip.N163Base + addr, value)) return;
        W(0xF800, addr & 0x7F, true);
        W(0x4800, value, true);
    }

    /// <summary>A Sunsoft 5B register, through its address ($C000) and data ($E000) ports. With a Namco 163 too, the 5B's data
    /// port ($E000-$FFFF) also takes the 163's address writes ($F800): the 5B is left pointing at its I/O port (register 14),
    /// where they do no harm.</summary>
    void SReg(int reg, int value)
    {
        if (Same(Apu2A03Chip.S5bBase + reg, value)) return;
        W(0xC000, reg, true);
        W(0xE000, value, true);
        if (_chip.N163Channel >= 0) W(0xC000, 14, true);
    }
}
