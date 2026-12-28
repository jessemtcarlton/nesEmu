namespace SmsCore;

/// <summary>
/// The SN76489 sound chip as Sega built it into the consoles (SMS Power's SN76489 document): three square-wave tone channels
/// with 10-bit periods, a noise channel (white or periodic, from a 16-bit shift register with taps at bits 0 and 3), 4-bit
/// attenuation in 2 dB steps; counters clocked at the CPU clock / 16. Tone periods of 0 and 1 hold the output high (used for
/// sample playback). On the Game Gear each channel can be routed left and right (port 06h).
/// </summary>
public sealed partial class SmsPsg
{
    readonly int[] _period = new int[4];
    readonly int[] _counter = new int[4];
    readonly int[] _volume = new int[4];
    readonly int[] _output = new int[4];
    int _latched;
    bool _latchedVolume;
    int _noise;
    int _lfsr = 0x8000;
    /// <summary>Game Gear stereo routing: bit n = channel n to the right, bit n+4 = channel n to the left.</summary>
    public byte Stereo = 0xFF;

    /// <summary>Attenuation levels as linear amplitudes per channel (0 dB = 0.25 so four channels sum to 1; 15 = silence).</summary>
    static readonly float[] Levels = BuildLevels();

    static float[] BuildLevels()
    {
        var t = new float[16];
        for (int i = 0; i < 15; i++) t[i] = (float)(0.25 * Math.Pow(10, -0.1 * i));
        return t;
    }

    public SmsPsg() => Reset();

    /// <summary>Power on: tone registers cleared, every channel silent, the noise register seeded.</summary>
    public void Reset()
    {
        Array.Clear(_period); Array.Clear(_counter); Array.Fill(_volume, 15); Array.Fill(_output, 1);
        _latched = 0; _latchedVolume = false; _noise = 0; _lfsr = 0x8000; Stereo = 0xFF;
    }

    /// <summary>True when the latch names one of the four channels and each volume is a 4-bit level (the mixer indexes its level
    /// table with them, and a state file can hold any value in either).</summary>
    public bool IsConsistent() => _latched is >= 0 and < 4 && Array.TrueForAll(_volume, v => v is >= 0 and <= 15);

    /// <summary>The chip debugger's listener (NesCore.ChipStudio): told every register write while attached. Not state.</summary>
    [NesCore.NonState] public NesCore.ChipStudio.IChipWriteSink? WriteSink;

    /// <summary>A byte from the CPU: a latch byte (bit 7 set: channel, register type, low 4 bits of data) or a data byte (for a
    /// tone period the high 6 bits, otherwise the low 4 bits of the latched register).</summary>
    public void Write(byte v)
    {
        WriteSink?.ChipWrite(0, v);
        if ((v & 0x80) != 0)
        {
            _latched = (v >> 5) & 3;
            _latchedVolume = (v & 0x10) != 0;
            if (_latchedVolume) _volume[_latched] = v & 0x0F;
            else if (_latched < 3) _period[_latched] = (_period[_latched] & 0x3F0) | (v & 0x0F);
            else SetNoise(v & 0x07);
            return;
        }
        if (_latchedVolume) _volume[_latched] = v & 0x0F;
        else if (_latched < 3) _period[_latched] = (_period[_latched] & 0x0F) | (v & 0x3F) << 4;
        else SetNoise(v & 0x07);
    }

    void SetNoise(int v)
    {
        _noise = v;
        _lfsr = 0x8000;
    }

    /// <summary>One tick at CPU clock / 16.</summary>
    public void Tick()
    {
        for (int c = 0; c < 3; c++)
        {
            if (--_counter[c] > 0) continue;
            _counter[c] = _period[c];
            _output[c] = _period[c] <= 1 ? 1 : _output[c] ^ 1;
        }
        if (--_counter[3] <= 0)
        {
            int rate = _noise & 3;
            _counter[3] = rate == 3 ? _period[2] : 0x10 << rate;
            if (_counter[3] == 0) _counter[3] = 1;
            _output[3] ^= 1;
            // the shift register moves on the rising edge of the noise counter's output
            if (_output[3] != 0)
            {
                int feedback = (_noise & 4) != 0 ? ((_lfsr & 1) ^ (_lfsr >> 3 & 1)) : _lfsr & 1;
                _lfsr = (_lfsr >> 1) | (feedback << 15);
            }
        }
    }

    /// <summary>The current mono output (sum of the four channels, about -1..1).</summary>
    public float Mono()
    {
        float s = 0;
        if (MuteMask != 0) return MonoMuted(); // a debug mute (SmsPsg.Inspect.cs)
        for (int c = 0; c < 3; c++) s += _output[c] != 0 ? Levels[_volume[c]] : -Levels[_volume[c]];
        s += (_lfsr & 1) != 0 ? Levels[_volume[3]] : -Levels[_volume[3]];
        return s;
    }

    /// <summary>The current left and right output with the Game Gear routing.</summary>
    public void StereoOut(out float left, out float right)
    {
        left = right = 0;
        for (int c = 0; c < 4; c++)
        {
            bool high = c < 3 ? _output[c] != 0 : (_lfsr & 1) != 0;
            if ((MuteMask >> c & 1) != 0) continue; // a debug mute
            float v = high ? Levels[_volume[c]] : -Levels[_volume[c]];
            if ((Stereo >> c & 1) != 0) right += v;
            if ((Stereo >> (c + 4) & 1) != 0) left += v;
        }
    }
}
