using MusicCore.Studio.Drivers;
using NesCore.ChipStudio;

namespace MusicCore.Studio;

/// <summary>What a track of a chip plays: tones, noise, a wave of its own, FM operators or samples.</summary>
public enum TrackKind
{
    /// <summary>A pitched tone (square, triangle, saw).</summary>
    Tone,
    /// <summary>Noise; the note picks the noise's rate.</summary>
    Noise,
    /// <summary>A pitched wave the instrument draws.</summary>
    Wave,
    /// <summary>A pitched FM voice.</summary>
    Fm,
    /// <summary>A pitched sample (the S-DSP).</summary>
    Sample,
}

/// <summary>One track a chip offers the studio: name, kind, the chip channel it plays on (for mute and scope), the pitch range it
/// can play and how many volume steps it has.</summary>
public readonly record struct TrackInfo(string Name, TrackKind Kind, int ChipChannel, double MinHz, double MaxHz, int VolumeSteps, bool CanNoise = false);

/// <summary>What the sequencer asks of one track for one tick.</summary>
public struct Voice
{
    /// <summary>A note is sounding (started and not released).</summary>
    public bool On;
    /// <summary>The note started on this tick.</summary>
    public bool Trigger;
    /// <summary>The note (1 = C-0, fractional after slides and vibrato), arpeggio included.</summary>
    public double Note;
    /// <summary>The level, 0-1 (cell volume x envelope x track volume).</summary>
    public double Volume;
    /// <summary>The instrument (never null while <see cref="On"/>).</summary>
    public Instrument? Instrument;
    /// <summary>The note's pitch in Hz.</summary>
    public readonly double Hz => Cell.Hz(Note);
}

/// <summary>
/// Turns notes into one chip's register writes: a track per channel the studio offers (<see cref="Layout"/>), and per tick the
/// writes that play what <see cref="Voice"/> says, as the chip's documented registers work (period = clock / (k x f), volume
/// steps, key-on and gate bits). Writes that would repeat the register's value are left out.
/// </summary>
public abstract class ChipDriver
{
    readonly Dictionary<int, int> _last = [];

    /// <summary>A driver for <paramref name="chip"/>.</summary>
    protected ChipDriver(SoundChip chip, int variant, IReadOnlyList<Instrument> instruments)
    {
        Chip = chip;
        Variant = variant;
        Instruments = instruments;
        Tracks = Layout(chip.Kind, variant, chip.ClockHz);
    }

    /// <summary>The chip driven.</summary>
    protected SoundChip Chip { get; }
    /// <summary>The song chip's options.</summary>
    protected int Variant { get; }
    /// <summary>The song's instruments (the S-DSP loads their waves as samples at the start).</summary>
    protected IReadOnlyList<Instrument> Instruments { get; }
    /// <summary>The tracks.</summary>
    public IReadOnlyList<TrackInfo> Tracks { get; }
    /// <summary>Told every write the driver makes (export).</summary>
    public Action<int, byte>? Tap { get; set; }

    /// <summary>The driver for a chip.</summary>
    public static ChipDriver Create(SoundChip chip, int variant, IReadOnlyList<Instrument> instruments)
    {
        ArgumentNullException.ThrowIfNull(chip);
        return chip.Kind switch
        {
            ChipKind.Apu2A03 => new Apu2A03Driver(chip, variant, instruments),
            ChipKind.GbApu => new GbApuDriver(chip, variant, instruments),
            ChipKind.Sn76489 => new Sn76489Driver(chip, variant, instruments),
            ChipKind.Ym2612 => new Ym2612Driver(chip, variant, instruments),
            ChipKind.HuC6280 => new HuC6280Driver(chip, variant, instruments),
            ChipKind.SDsp => new SDspDriver(chip, variant, instruments),
            ChipKind.Ay8910 => new Ay8910Driver(chip, variant, instruments),
            ChipKind.Sid => new SidDriver(chip, variant, instruments),
            ChipKind.Pokey => new PokeyDriver(chip, variant, instruments),
            _ => throw new ArgumentOutOfRangeException(nameof(chip)),
        };
    }

    /// <summary>The tracks a chip of <paramref name="kind"/> with options <paramref name="variant"/> offers.</summary>
    public static IReadOnlyList<TrackInfo> Layout(ChipKind kind, int variant, double clockHz = 0)
    {
        double clk = clockHz > 0 ? clockHz : SoundChips.DefaultClock(kind);
        static TrackInfo T(string n, TrackKind k, int ch, double lo, double hi, int steps, bool noise = false) => new(n, k, ch, lo, Math.Min(hi, 8000), steps, noise);
        switch (kind)
        {
            case ChipKind.Apu2A03:
            {
                var t = new List<TrackInfo>
                {
                    T("Pulse 1", TrackKind.Tone, 0, clk / (16.0 * 0x800), clk / (16.0 * 9), 15),
                    T("Pulse 2", TrackKind.Tone, 1, clk / (16.0 * 0x800), clk / (16.0 * 9), 15),
                    T("Triangle", TrackKind.Tone, 2, clk / (32.0 * 0x800), clk / (32.0 * 3), 1),
                    T("Noise", TrackKind.Noise, 3, 0, 0, 15),
                };
                var chip = new Chips.Apu2A03Chip(variant);
                if (chip.Vrc6Channel >= 0)
                {
                    t.Add(T("VRC6 pulse 1", TrackKind.Tone, chip.Vrc6Channel, clk / (16.0 * 0x1000), clk / 16.0, 15));
                    t.Add(T("VRC6 pulse 2", TrackKind.Tone, chip.Vrc6Channel + 1, clk / (16.0 * 0x1000), clk / 16.0, 15));
                    t.Add(T("VRC6 saw", TrackKind.Tone, chip.Vrc6Channel + 2, clk / (14.0 * 0x1000), clk / 14.0, 42));
                }
                if (chip.Mmc5Channel >= 0)
                {
                    t.Add(T("MMC5 pulse 1", TrackKind.Tone, chip.Mmc5Channel, clk / (16.0 * 0x800), clk / (16.0 * 9), 15));
                    t.Add(T("MMC5 pulse 2", TrackKind.Tone, chip.Mmc5Channel + 1, clk / (16.0 * 0x800), clk / (16.0 * 9), 15));
                }
                if (chip.N163Channel >= 0)
                    for (int k = 0; k < Apu2A03Driver.N163Channels; k++)
                        t.Add(T("N163 " + (k + 1), TrackKind.Wave, chip.N163Channel + k, Apu2A03Driver.N163Hz(clk, 1), Apu2A03Driver.N163Hz(clk, 0x3FFFF), 15));
                if (chip.S5bChannel >= 0)
                    for (int c = 0; c < 3; c++) t.Add(T("5B " + (char)('A' + c), TrackKind.Tone, chip.S5bChannel + c, clk / (32.0 * 0xFFF), clk / 32.0, 15));
                if (chip.FdsChannel >= 0)
                    t.Add(T("FDS", TrackKind.Wave, chip.FdsChannel, Apu2A03Driver.FdsHz(clk, 1), Apu2A03Driver.FdsHz(clk, 0xFFF), 32));
                return t;
            }
            case ChipKind.GbApu:
                return
                [
                    T("Pulse 1", TrackKind.Tone, 0, 131072.0 / 2048, 131072.0, 15),
                    T("Pulse 2", TrackKind.Tone, 1, 131072.0 / 2048, 131072.0, 15),
                    T("Wave", TrackKind.Wave, 2, 65536.0 / 2048, 65536.0, 3),
                    T("Noise", TrackKind.Noise, 3, 0, 0, 15),
                ];
            case ChipKind.Sn76489:
                return
                [
                    T("Tone 1", TrackKind.Tone, 0, clk / (32.0 * 1023), clk / 32.0, 15),
                    T("Tone 2", TrackKind.Tone, 1, clk / (32.0 * 1023), clk / 32.0, 15),
                    T("Tone 3", TrackKind.Tone, 2, clk / (32.0 * 1023), clk / 32.0, 15),
                    T("Noise", TrackKind.Noise, 3, 0, 0, 15),
                ];
            case ChipKind.Ym2612:
                return [.. Enumerable.Range(0, 6).Select(c => T("FM " + (c + 1), TrackKind.Fm, c, 8, 8000, 127))];
            case ChipKind.HuC6280:
                return [.. Enumerable.Range(0, 6).Select(c => T("Wave " + (c + 1), TrackKind.Wave, c, clk / (32.0 * 0xFFF), clk / 32.0, 31, c >= 4))];
            case ChipKind.SDsp:
                return [.. Enumerable.Range(0, 8).Select(c => T("Voice " + (c + 1), TrackKind.Sample, c, SDspDriver.BaseHz / 4096, SDspDriver.BaseHz * 0x3FFF / 4096, 127))];
            case ChipKind.Ay8910:
                return [.. Enumerable.Range(0, 3).Select(c => T("Tone " + (char)('A' + c), TrackKind.Tone, c, clk / (16.0 * 0xFFF), clk / 16.0, 15, true))];
            case ChipKind.Sid:
                return [.. Enumerable.Range(0, 3).Select(c => T("Voice " + (c + 1), TrackKind.Tone, c, clk / 16777216.0, clk * 65535 / 16777216.0, 15, true))];
            case ChipKind.Pokey:
                return (variant & PokeyDriver.Joined) != 0
                    ? [T("Channels 1+2", TrackKind.Tone, 1, clk / (2.0 * (0xFFFF + 7)), clk / (2.0 * 7), 15, true), T("Channels 3+4", TrackKind.Tone, 3, clk / (2.0 * (0xFFFF + 7)), clk / (2.0 * 7), 15, true)]
                    : [.. Enumerable.Range(0, 4).Select(c => T("Channel " + (c + 1), TrackKind.Tone, c, PokeyDriver.Base64k / 512, PokeyDriver.Base64k / 2, 15, true))];
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    /// <summary>The writes that set the chip up before the first note.</summary>
    public virtual void Start() { }

    /// <summary>The writes that play <paramref name="v"/> on <paramref name="track"/> for this tick.</summary>
    public abstract void Update(int track, in Voice v);

    /// <summary>After every track's <see cref="Update"/>: writes shared by the tracks (key-on masks, the mixer).</summary>
    public virtual void EndTick() { }

    /// <summary>The pitch track <paramref name="track"/> plays for <paramref name="hz"/> (the nearest its period register reaches; the
    /// input when the track has no period).</summary>
    public abstract double Pitch(int track, double hz);

    /// <summary>Writes a register unless it already holds the value (<paramref name="force"/>: write anyway).</summary>
    protected void W(int register, int value, bool force = false)
    {
        if (!force && _last.TryGetValue(register, out int old) && old == value) return;
        _last[register] = value;
        Chip.Write(register, (byte)value);
        Tap?.Invoke(register, (byte)value);
    }

    /// <summary>True when <paramref name="key"/> already holds <paramref name="value"/>; else stores it (for registers behind a latch).</summary>
    protected bool Same(int key, int value)
    {
        if (_last.TryGetValue(key, out int old) && old == value) return true;
        _last[key] = value;
        return false;
    }

    /// <summary>A level 0..<paramref name="steps"/> for volume <paramref name="volume"/> (0-1); at least 1 for a sounding note.</summary>
    protected static int Level(double volume, int steps) => volume <= 0 ? 0 : Math.Clamp((int)Math.Round(volume * steps), 1, steps);

    /// <summary>A noise rate 0 (lowest) .. <paramref name="levels"/> - 1 (highest) for a note: C-2 to D#7 spread over the levels.</summary>
    public static int NoiseLevel(double note, int levels) => Math.Clamp((int)((note - 25) * levels / 64), 0, levels - 1);

    /// <summary>A period register for <paramref name="hz"/> where pitch = <paramref name="k"/> / (period + <paramref name="add"/>),
    /// clamped to <paramref name="min"/>..<paramref name="max"/>.</summary>
    protected static int Period(double k, double hz, int add, int min, int max) =>
        hz <= 0 ? max : (int)Math.Clamp(Math.Round(k / hz - add), min, max);
}
