namespace NesCore.Audio;

/// <summary>
/// Sunsoft 5B (YM2149-compatible PSG inside the FME-7 package): 3 square tone channels, a 17-bit LFSR noise
/// generator and one 32-step envelope generator. $C000 selects a register, $E000 writes it.
/// Timing: the tone/noise/envelope counters advance once per 16 CPU cycles; a tone toggles every P of those units, so
/// f = CPU / (32 * P). Noise shifts every 2*N units, the envelope steps every EP units.
/// Volume: 32-entry logarithmic table (1.5 dB steps; channel volume v uses entry 2v+1, i.e. 3 dB steps).
/// Mix level: 0.17 * table[vol] per channel (max sum 0.51 of 2A03 full scale, similar to the VRC6 maximum).
/// </summary>
public sealed class Sunsoft5BAudio
{
    static readonly float[] VolTable = BuildVolTable();
    static float[] BuildVolTable()
    {
        var t = new float[32];
        for (int i = 1; i < 32; i++) t[i] = (float)Math.Pow(10.0, -(31 - i) * 1.5 / 20.0);
        return t;
    }

    readonly byte[] _reg = new byte[16];
    int _latch;
    int _div;
    readonly int[] _cnt = new int[3];
    readonly bool[] _tone = new bool[3];
    int _noiseCnt, _lfsr = 1;
    bool _noiseOut;
    int _envCnt, _envLevel, _envDir;
    bool _envHold;
    public float Output;

    public void Reset()
    {
        Array.Clear(_reg); Array.Clear(_cnt); Array.Clear(_tone);
        _latch = _div = _noiseCnt = _envCnt = 0; _lfsr = 1; _noiseOut = false;
        _envLevel = 0; _envDir = 1; _envHold = true; Output = 0;
    }

    public void WriteSelect(byte v) => _latch = v;

    public void WriteData(byte v)
    {
        if ((_latch & 0xF0) != 0) return;
        int r = _latch & 0xF;
        _reg[r] = v;
        if (r == 13) StartEnvelope();
    }

    void StartEnvelope()
    {
        int shape = _reg[13] & 0xF;
        _envDir = (shape & 4) != 0 ? 1 : -1;
        _envLevel = _envDir > 0 ? 0 : 31;
        _envHold = false; _envCnt = 0;
    }

    void EnvStep()
    {
        if (_envHold) return;
        int shape = _reg[13] & 0xF;
        _envLevel += _envDir;
        if (_envLevel >= 0 && _envLevel <= 31) return;
        bool alt = (shape & 2) != 0;
        if ((shape & 8) == 0) { _envLevel = 0; _envHold = true; }
        else if ((shape & 1) != 0)
        {
            _envHold = true;
            bool high = (_envDir > 0) ^ alt; // a rising ramp ends high unless it alternates
            _envLevel = high ? 31 : 0;
        }
        else
        {
            if (alt) _envDir = -_envDir;
            _envLevel = _envDir > 0 ? 0 : 31;
        }
    }

    public void Clock()
    {
        if (++_div < 16) return;
        _div = 0;

        for (int c = 0; c < 3; c++)
        {
            int p = ((_reg[c * 2 + 1] & 0xF) << 8) | _reg[c * 2];
            if (p == 0) p = 1;
            if (++_cnt[c] >= p) { _cnt[c] = 0; _tone[c] = !_tone[c]; }
        }
        int np = (_reg[6] & 0x1F) * 2; if (np == 0) np = 2;
        if (++_noiseCnt >= np)
        {
            _noiseCnt = 0;
            int bit = (_lfsr ^ (_lfsr >> 3)) & 1;
            _lfsr = (_lfsr >> 1) | (bit << 16);
            _noiseOut = (_lfsr & 1) != 0;
        }
        int ep = _reg[11] | (_reg[12] << 8); if (ep == 0) ep = 1;
        if (++_envCnt >= ep) { _envCnt = 0; EnvStep(); }

        int mixer = _reg[7];
        float sum = 0;
        for (int c = 0; c < 3; c++)
        {
            bool on = (_tone[c] || (mixer & (1 << c)) != 0) && (_noiseOut || (mixer & (8 << c)) != 0);
            if (!on) continue;
            int v = _reg[8 + c];
            if ((v & 0x10) != 0) sum += VolTable[_envLevel];
            else if ((v & 0xF) != 0) sum += VolTable[((v & 0xF) << 1) | 1];
        }
        Output = sum * 0.17f;
    }
}
