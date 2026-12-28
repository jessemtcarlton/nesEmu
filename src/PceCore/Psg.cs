namespace PceCore;

/// <summary>
/// The HuC6280's sound generator: six channels of 32-step 5-bit waveforms at a 12-bit period of the 3.58 MHz sound clock, direct
/// D/A mode on each, noise on channels 4 and 5, channel 1 as a frequency modulator (LFO) of channel 0, a 5-bit volume per channel
/// (1.5 dB steps), left / right balance per channel and for the whole (3 dB steps). <see cref="Run"/> advances it by sound
/// clocks and leaves one averaged stereo sample per 16 clocks in the console's mixer. Written from Paul Clifford's PSG notes
/// (MagicKit documentation) and pcetech.txt (docs/cleanroom/PCENGINE.md).
/// </summary>
public sealed partial class Psg
{
    /// <summary>One channel's registers and counters.</summary>
    public sealed class Channel
    {
        public readonly byte[] Wave = new byte[32];
        public ushort Frequency;
        public byte Control, Balance, Noise, Dda;
        public int WriteIndex, ReadIndex;
        public int Counter;
        public int NoiseCounter;
        public bool NoiseLevel;
    }

    public readonly Channel[] Channels = [new(), new(), new(), new(), new(), new()];
    public byte Select, MainBalance, LfoFrequency, LfoControl;
    /// <summary>The noise generator's shift register.</summary>
    public uint NoiseLfsr = 1;
    int _lfoCounter;

    /// <summary>Amplitude of an attenuation in 1.5 dB steps.</summary>
    static readonly float[] Gain = MakeGain();

    static float[] MakeGain()
    {
        var g = new float[128];
        for (int i = 0; i < g.Length; i++) g[i] = i >= 90 ? 0f : MathF.Pow(10f, -1.5f * i / 20f);
        return g;
    }

    /// <summary>Power on.</summary>
    public void Reset()
    {
        foreach (var c in Channels)
        {
            Array.Clear(c.Wave);
            c.Frequency = 0; c.Control = 0; c.Balance = 0; c.Noise = 0; c.Dda = 0;
            c.WriteIndex = 0; c.ReadIndex = 0; c.Counter = 0; c.NoiseCounter = 0; c.NoiseLevel = false;
        }
        Select = 0; MainBalance = 0; LfoFrequency = 0; LfoControl = 0; NoiseLfsr = 1; _lfoCounter = 0;
    }

    /// <summary>The chip debugger's listener (NesCore.ChipStudio): told every register write while attached. Not state.</summary>
    [NesCore.NonState] public NesCore.ChipStudio.IChipWriteSink? WriteSink;

    /// <summary>Writes register 0800h + <paramref name="reg"/>.</summary>
    public void Write(int reg, byte v)
    {
        WriteSink?.ChipWrite(reg & 0xF, v);
        var c = Channels[Select < 6 ? Select : 0];
        bool valid = Select < 6;
        switch (reg & 0xF)
        {
            case 0: Select = (byte)(v & 7); break;
            case 1: MainBalance = v; break;
            case 2: if (valid) c.Frequency = (ushort)((c.Frequency & 0xF00) | v); break;
            case 3: if (valid) c.Frequency = (ushort)((c.Frequency & 0x0FF) | (v & 0xF) << 8); break;
            case 4:
                if (!valid) break;
                // DDA going from on to off (or set while the channel is off) resets the write index (MagicKit, pcetech.txt)
                if (((c.Control & 0x40) != 0 && (v & 0x40) == 0) || (v & 0xC0) == 0x40) c.WriteIndex = 0;
                c.Control = v;
                break;
            case 5: if (valid) c.Balance = v; break;
            case 6:
                if (!valid) break;
                if ((c.Control & 0x40) != 0) c.Dda = (byte)(v & 0x1F);
                else if ((c.Control & 0x80) == 0)
                {
                    c.Wave[c.WriteIndex] = (byte)(v & 0x1F);
                    c.WriteIndex = (c.WriteIndex + 1) & 31;
                }
                break;
            case 7: if (valid && Select >= 4) c.Noise = v; break;
            case 8: LfoFrequency = v; break;
            case 9:
                LfoControl = v;
                if ((v & 0x80) != 0) { Channels[1].ReadIndex = 0; _lfoCounter = 0; }
                break;
        }
    }

    static int Period(int f) => f == 0 ? 0x1000 : f;

    /// <summary>Runs <paramref name="clocks"/> sound clocks (3.58 MHz) and returns the mean left / right output over them.</summary>
    public void Run(int clocks, out float left, out float right)
    {
        float l = 0, r = 0;
        int mainL = MainBalance >> 4, mainR = MainBalance & 0xF;
        bool lfo = (LfoControl & 0x80) == 0 && (LfoControl & 3) != 0;
        for (int i = 0; i < 6; i++)
        {
            var c = Channels[i];
            int on = c.Control & 0x80;
            int vol = c.Control & 0x1F;
            int balL = c.Balance >> 4, balR = c.Balance & 0xF;
            int sample;
            if (on == 0) { sample = -1; }
            else if ((c.Control & 0x40) != 0) sample = c.Dda;
            else if (i >= 4 && (c.Noise & 0x80) != 0)
            {
                int np = Math.Max(1, (c.Noise & 0x1F) ^ 0x1F) * 32;
                c.NoiseCounter -= clocks;
                while (c.NoiseCounter <= 0)
                {
                    c.NoiseCounter += np;
                    // 15-bit maximal-length shift register (taps 15 and 14)
                    uint bit = ((NoiseLfsr >> 14) ^ (NoiseLfsr >> 13)) & 1;
                    NoiseLfsr = ((NoiseLfsr << 1) | bit) & 0x7FFF;
                    c.NoiseLevel = (NoiseLfsr & 1) != 0;
                }
                sample = c.NoiseLevel ? 31 : 0;
            }
            else
            {
                if (i == 1 && lfo) { sample = -1; } // the modulator is silent
                else
                {
                    int period = Period(c.Frequency);
                    if (i == 0 && lfo)
                    {
                        var m = Channels[1];
                        int d = m.Wave[m.ReadIndex];
                        if (d >= 16) d -= 32;
                        int shift = (LfoControl & 3) switch { 1 => 0, 2 => 4, _ => 8 };
                        period = Period((c.Frequency + (d << shift)) & 0xFFF);
                    }
                    sample = c.Wave[c.ReadIndex];
                    c.Counter -= clocks;
                    while (c.Counter <= 0)
                    {
                        c.Counter += period;
                        c.ReadIndex = (c.ReadIndex + 1) & 31;
                    }
                }
            }
            if (sample < 0 || vol == 0) { LastOutput[i] = 0; continue; }
            float s = (sample - 15.5f) / 15.5f;
            LastOutput[i] = s * vol / 31f; // Psg.Inspect.cs: the viewers' waveform
            if ((MuteMask >> i & 1) != 0) continue; // a debug mute: the channel runs, unheard
            if (balL != 0 && mainL != 0) l += s * Gain[(0x1F - vol) + 2 * (0xF - balL) + 2 * (0xF - mainL)];
            if (balR != 0 && mainR != 0) r += s * Gain[(0x1F - vol) + 2 * (0xF - balR) + 2 * (0xF - mainR)];
        }
        if (lfo)
        {
            // the modulator steps at channel 1's period times the LFO frequency
            var m = Channels[1];
            int lp = Period(m.Frequency) * Math.Max(1, (int)LfoFrequency);
            _lfoCounter -= clocks;
            while (_lfoCounter <= 0)
            {
                _lfoCounter += lp;
                m.ReadIndex = (m.ReadIndex + 1) & 31;
            }
        }
        left = l * 0.25f;
        right = r * 0.25f;
    }

    /// <summary>Values a loaded state could carry that the PSG would index with.</summary>
    public bool IsConsistent()
    {
        if (Channels.Length != 6) return false;
        foreach (var c in Channels)
            if (c.Wave.Length != 32 || (uint)c.WriteIndex > 31 || (uint)c.ReadIndex > 31 || c.Counter > 0x10000 || c.NoiseCounter > 0x10000)
                return false;
        return _lfoCounter <= 0x1000 * 256;
    }
}
