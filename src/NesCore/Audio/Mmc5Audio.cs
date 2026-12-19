namespace NesCore.Audio;

/// <summary>
/// MMC5 expansion audio: two 2A03-style pulse channels without sweep (length counter and envelope clocked by a
/// private ~240 Hz divider instead of the APU frame counter) and an 8-bit PCM channel ($5010/$5011, read or write
/// mode, optional IRQ). Registers $5000-$5015.
/// Mix level: 0.00752 * (pulse1 + pulse2) + 0.002 * pcm in 2A03-mixer units (NESdev wiki / Mesen).
/// </summary>
public sealed class Mmc5Audio
{
    static readonly byte[] LengthTable =
    {
        10, 254, 20, 2, 40, 4, 80, 6, 160, 8, 60, 10, 14, 12, 26, 14,
        12, 16, 24, 18, 48, 20, 96, 22, 192, 24, 72, 26, 16, 28, 32, 30
    };
    static readonly byte[] Duties = { 0x02, 0x06, 0x1E, 0xF9 }; // bit n = output at sequencer step n

    readonly int[] _duty = new int[2], _vol = new int[2], _period = new int[2], _timer = new int[2], _step = new int[2];
    readonly int[] _len = new int[2], _envDiv = new int[2], _envCount = new int[2];
    readonly bool[] _halt = new bool[2], _const = new bool[2], _enabled = new bool[2], _envStart = new bool[2];
    readonly int[] _pOut = new int[2];

    bool _odd;
    int _frameAcc;
    byte _pcm;
    bool _pcmRead, _pcmIrqEnable, _pcmIrqFlag;

    public bool Irq => _pcmIrqEnable && _pcmIrqFlag;
    public float Output;
    /// <summary>Something <see cref="Output"/> depends on may have changed since <see cref="Clock"/> last computed it (a register
    /// write, a PCM read, a frame clock, a sequencer step of a sounding pulse). Not state: set again after a state load
    /// (<see cref="AfterStateLoad"/>).</summary>
    [NonState] bool _outputStale = true;

    /// <summary>After a state load: recompute the output on the next clock.</summary>
    public void AfterStateLoad() => _outputStale = true;

    public void Reset()
    {
        Array.Clear(_duty); Array.Clear(_vol); Array.Clear(_period); Array.Clear(_timer); Array.Clear(_step);
        Array.Clear(_len); Array.Clear(_envDiv); Array.Clear(_envCount);
        Array.Clear(_halt); Array.Clear(_const); Array.Clear(_enabled); Array.Clear(_envStart); Array.Clear(_pOut);
        _odd = false; _frameAcc = 0; _pcm = 0; _pcmRead = _pcmIrqEnable = _pcmIrqFlag = false; Output = 0;
        _outputStale = true;
    }

    public void Write(ushort addr, byte v)
    {
        _outputStale = true;
        if (addr == 0x5010) { _pcmRead = (v & 1) != 0; _pcmIrqEnable = (v & 0x80) != 0; return; }
        if (addr == 0x5011) { if (!_pcmRead) _pcm = v; return; }
        if (addr == 0x5015)
        {
            for (int i = 0; i < 2; i++) { _enabled[i] = ((v >> i) & 1) != 0; if (!_enabled[i]) _len[i] = 0; }
            return;
        }
        if (addr > 0x5007) return;
        int c = (addr - 0x5000) >> 2;
        switch (addr & 3)
        {
            case 0: _duty[c] = v >> 6; _halt[c] = (v & 0x20) != 0; _const[c] = (v & 0x10) != 0; _vol[c] = v & 0xF; break;
            case 2: _period[c] = (_period[c] & 0x700) | v; break;
            case 3:
                _period[c] = (_period[c] & 0xFF) | ((v & 7) << 8);
                if (_enabled[c]) _len[c] = LengthTable[v >> 3];
                _step[c] = 0; _envStart[c] = true;
                break;
        }
    }

    /// <summary>Register read. $5010 clears the PCM IRQ flag unless peeking. Returns -1 for open bus.</summary>
    public int Read(ushort addr, bool peek)
    {
        if (addr == 0x5010)
        {
            int v = _pcmIrqFlag && _pcmIrqEnable ? 0x80 : 0;
            if (!peek) _pcmIrqFlag = false;
            return v;
        }
        if (addr == 0x5015) return (_len[0] > 0 ? 1 : 0) | (_len[1] > 0 ? 2 : 0);
        return -1;
    }

    /// <summary>A CPU read of $8000-$BFFF: in PCM read mode the value read becomes the PCM output (0 raises the IRQ).</summary>
    public void CpuReadPcm(byte value)
    {
        if (!_pcmRead) return;
        if (value == 0) _pcmIrqFlag = true; else { _pcm = value; _outputStale = true; }
    }

    public void Clock()
    {
        _frameAcc += 240;
        if (_frameAcc >= 1789773)
        {
            _frameAcc -= 1789773;
            ClockFrame();
        }
        _odd = !_odd;
        if (_odd)
        {
            for (int c = 0; c < 2; c++)
            {
                if (_timer[c] == 0)
                {
                    _timer[c] = _period[c]; _step[c] = (_step[c] + 1) & 7;
                    if (_len[c] > 0) _outputStale = true; // a silenced channel outputs 0 at every step
                }
                else _timer[c]--;
            }
        }
        if (!_outputStale) return;
        _outputStale = false;
        for (int c = 0; c < 2; c++)
            _pOut[c] = (_len[c] > 0 && ((Duties[_duty[c]] >> _step[c]) & 1) != 0) ? (_const[c] ? _vol[c] : _envCount[c]) : 0;
        Output = 0.00752f * (_pOut[0] + _pOut[1]) + 0.002f * _pcm;
    }

    void ClockFrame()
    {
        _outputStale = true;
        for (int c = 0; c < 2; c++)
        {
            if (_envStart[c]) { _envStart[c] = false; _envCount[c] = 15; _envDiv[c] = _vol[c]; }
            else if (_envDiv[c] == 0)
            {
                _envDiv[c] = _vol[c];
                if (_envCount[c] > 0) _envCount[c]--; else if (_halt[c]) _envCount[c] = 15;
            }
            else _envDiv[c]--;
            if (_len[c] > 0 && !_halt[c]) _len[c]--;
        }
    }
}
