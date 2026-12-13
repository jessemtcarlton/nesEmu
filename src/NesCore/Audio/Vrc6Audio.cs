namespace NesCore.Audio;

/// <summary>
/// Konami VRC6 expansion audio: two 16-step pulse channels and a sawtooth. Clocked once per CPU cycle.
/// Pulse f = CPU / (16 * (P + 1)); saw f = CPU / (14 * (P + 1)). $9003 halts the channels and scales the period
/// right by 4 or 8 bits.
/// Mix level: 0.00845 * (pulse1 + pulse2 + saw) in units of the 2A03 mixer's full scale (NESdev wiki "Audio mixer" /
/// Mesen); the maximum of 61 steps is therefore about 0.52.
/// </summary>
public sealed class Vrc6Audio
{
    const float Scale = 0.00845f;

    // pulse channels 0/1
    readonly int[] _period = new int[2], _timer = new int[2], _step = new int[2], _duty = new int[2], _vol = new int[2];
    readonly bool[] _mode = new bool[2], _enabled = new bool[2];
    readonly int[] _pOut = new int[2];
    // sawtooth
    int _sawRate, _sawPeriod, _sawTimer, _sawStep, _sawAcc, _sawOut;
    bool _sawEnabled;
    // $9003
    bool _halt;
    int _shift;

    /// <summary>Current output in 2A03-mixer units.</summary>
    public float Output;

    public void Reset()
    {
        Array.Clear(_period); Array.Clear(_timer); Array.Clear(_step); Array.Clear(_duty); Array.Clear(_vol);
        Array.Clear(_mode); Array.Clear(_enabled); Array.Clear(_pOut);
        _sawRate = _sawPeriod = _sawTimer = _sawStep = _sawAcc = _sawOut = 0;
        _sawEnabled = _halt = false; _shift = 0; Output = 0;
    }

    /// <summary>reg = 0..3 after A0/A1 swapping; group = 0 ($9xxx), 1 ($Axxx), 2 ($Bxxx).</summary>
    public void Write(int group, int reg, byte v)
    {
        if (group < 2)
        {
            int c = group;
            switch (reg)
            {
                case 0: _mode[c] = (v & 0x80) != 0; _duty[c] = (v >> 4) & 7; _vol[c] = v & 0xF; break;
                case 1: _period[c] = (_period[c] & 0xF00) | v; break;
                case 2:
                    _period[c] = (_period[c] & 0xFF) | ((v & 0xF) << 8);
                    _enabled[c] = (v & 0x80) != 0;
                    if (!_enabled[c]) _step[c] = 0;
                    break;
                case 3: if (group == 0) { _halt = (v & 1) != 0; _shift = (v & 4) != 0 ? 8 : (v & 2) != 0 ? 4 : 0; } break;
            }
        }
        else
        {
            switch (reg)
            {
                case 0: _sawRate = v & 0x3F; break;
                case 1: _sawPeriod = (_sawPeriod & 0xF00) | v; break;
                case 2:
                    _sawPeriod = (_sawPeriod & 0xFF) | ((v & 0xF) << 8);
                    _sawEnabled = (v & 0x80) != 0;
                    if (!_sawEnabled) { _sawAcc = 0; _sawStep = 0; }
                    break;
            }
        }
    }

    public void Clock()
    {
        if (_halt) return;
        for (int c = 0; c < 2; c++)
        {
            if (!_enabled[c]) { _pOut[c] = 0; continue; }
            if (_timer[c] == 0) { _timer[c] = _period[c] >> _shift; _step[c] = (_step[c] + 1) & 15; }
            else _timer[c]--;
            _pOut[c] = (_mode[c] || _step[c] <= _duty[c]) ? _vol[c] : 0;
        }
        if (_sawEnabled)
        {
            if (_sawTimer == 0)
            {
                _sawTimer = _sawPeriod >> _shift;
                if (++_sawStep == 14) { _sawStep = 0; _sawAcc = 0; }
                else if ((_sawStep & 1) == 0) _sawAcc = (_sawAcc + _sawRate) & 0xFF;
            }
            else _sawTimer--;
            _sawOut = _sawAcc >> 3;
        }
        else _sawOut = 0;
        Output = Scale * (_pOut[0] + _pOut[1] + _sawOut);
    }
}
