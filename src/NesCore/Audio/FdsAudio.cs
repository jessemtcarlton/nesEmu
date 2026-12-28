namespace NesCore.Audio;

/// <summary>
/// Famicom Disk System wavetable audio ($4040-$4097): 64-step 6-bit wave RAM, volume and modulation envelopes, a
/// 32-entry modulation table driving a 7-bit signed mod counter, master volume and a ~2 kHz output low-pass.
/// Clocked once per CPU cycle. Output pitch: f = CPU * freq / (2^16 * 64) (a 22-bit phase accumulator, top 6 bits
/// index the wave); the modulator steps the table when its own 16-bit accumulator carries: f_step = CPU * modFreq / 2^16.
/// Mix level: 0.00494 * (wave * gain * masterVol / 32), i.e. a full-scale wave at gain 32 is ~0.31 of the 2A03 mixer scale.
/// </summary>
public sealed class FdsAudio
{
    const float Scale = 0.00494f;
    // CPU 1.789773 MHz, 2 kHz one-pole low-pass
    const float LpfK = 0.00701f;
    static readonly int[] ModDelta = { 0, 1, 2, 4, 0, -4, -2, -1 };
    static readonly int[] MasterNum = { 36, 24, 18, 14 }; // 2/2, 2/3, 2/4, 2/5 of 36

    readonly byte[] _wave = new byte[64];
    bool _waveWrite;
    int _master;

    // volume envelope
    bool _volEnvOff = true, _volUp; int _volSpeed, _volGain, _volTimer;
    // mod envelope
    bool _modEnvOff = true, _modUp; int _modSpeed, _modGain, _modTimer;
    int _envMaster = 0xE8;
    bool _envHalt;

    int _freq; bool _waveHalt = true;
    int _phase;
    // modulation
    readonly byte[] _modTable = new byte[32];
    int _modPos, _modCounter, _modFreq, _modAcc; bool _modHalt = true;
    int _effFreq;

    float _lp;
    /// <summary>Current output in 2A03-mixer units.</summary>
    public float Output;

    public void Reset()
    {
        Array.Clear(_wave); Array.Clear(_modTable);
        _waveWrite = false; _master = 0;
        _volEnvOff = _modEnvOff = true; _volUp = _modUp = false;
        _volSpeed = _volGain = _volTimer = _modSpeed = _modGain = _modTimer = 0;
        _envMaster = 0xE8; _envHalt = false;
        _freq = 0; _waveHalt = true; _phase = 0;
        _modPos = _modCounter = _modFreq = _modAcc = 0; _modHalt = true; _effFreq = 0;
        _lp = 0; Output = 0;
    }

    public byte Read(ushort addr)
    {
        if (addr >= 0x4040 && addr < 0x4080) return (byte)(_wave[addr & 0x3F] | 0x40);
        if (addr == 0x4090) return (byte)(_volGain | 0x40);
        if (addr == 0x4092) return (byte)(_modGain | 0x40);
        return 0;
    }

    public bool Handles(ushort addr) => (addr >= 0x4040 && addr < 0x4080) || addr == 0x4090 || addr == 0x4092;

    public void Write(ushort addr, byte v)
    {
        if (addr < 0x4080)
        {
            if (_waveWrite) _wave[addr & 0x3F] = (byte)(v & 0x3F);
            return;
        }
        switch (addr)
        {
            case 0x4080:
                _volEnvOff = (v & 0x80) != 0; _volUp = (v & 0x40) != 0; _volSpeed = v & 0x3F; _volTimer = 0;
                if (_volEnvOff) _volGain = v & 0x3F;
                break;
            case 0x4082: _freq = (_freq & 0xF00) | v; UpdateFreq(); break;
            case 0x4083:
                _freq = (_freq & 0x0FF) | ((v & 0xF) << 8);
                _waveHalt = (v & 0x80) != 0;
                _envHalt = (v & 0x40) != 0;
                if (_waveHalt) _phase = 0;
                if (_envHalt) { _volTimer = 0; _modTimer = 0; }
                UpdateFreq();
                break;
            case 0x4084:
                _modEnvOff = (v & 0x80) != 0; _modUp = (v & 0x40) != 0; _modSpeed = v & 0x3F; _modTimer = 0;
                if (_modEnvOff) _modGain = v & 0x3F;
                UpdateFreq();
                break;
            case 0x4085:
                _modCounter = v & 0x7F; if ((_modCounter & 0x40) != 0) _modCounter -= 128;
                UpdateFreq();
                break;
            case 0x4086: _modFreq = (_modFreq & 0xF00) | v; break;
            case 0x4087:
                _modFreq = (_modFreq & 0x0FF) | ((v & 0xF) << 8);
                _modHalt = (v & 0x80) != 0;
                if (_modHalt) _modAcc = 0;
                break;
            case 0x4088:
                if (_modHalt) { _modTable[_modPos] = (byte)(v & 7); _modPos = (_modPos + 1) & 0x1F; }
                break;
            case 0x4089: _master = v & 3; _waveWrite = (v & 0x80) != 0; break;
            case 0x408A: _envMaster = v; break;
        }
    }

    void UpdateFreq()
    {
        int g = Math.Min(_modGain, 32);
        int temp = _modCounter * g;
        int rem = temp & 0xF;
        temp >>= 4;
        if (rem > 0 && (temp & 0x80) == 0) { if (_modCounter < 0) temp -= 1; else temp += 2; }
        if (temp >= 192) temp -= 256; else if (temp < -64) temp += 256;
        temp = _freq * temp;
        rem = temp & 0x3F;
        temp >>= 6;
        if (rem >= 32) temp += 1;
        _effFreq = _freq + temp;
    }

    /// <summary>A CPU cycle with $4023 bit 1 clear (NESdev wiki "FDS audio"): the volume envelope's gain is zeroed, the wave
    /// accumulator and the mod counter are held at 0 (a $4085 write changes the counter only until the next cycle), and the wave
    /// output is halted, so the output decays to silence. Register writes are still taken.</summary>
    public void ClockHeld()
    {
        _volGain = 0; _phase = 0;
        if (_modCounter != 0) { _modCounter = 0; UpdateFreq(); }
        _lp -= _lp * LpfK;
        Output = _lp;
    }

    public void Clock()
    {
        // envelopes
        if (!_envHalt && _envMaster > 0)
        {
            if (!_volEnvOff)
            {
                if (++_volTimer >= 8 * (_volSpeed + 1) * _envMaster)
                {
                    _volTimer = 0;
                    if (_volUp) { if (_volGain < 32) _volGain++; } else if (_volGain > 0) _volGain--;
                }
            }
            if (!_modEnvOff)
            {
                if (++_modTimer >= 8 * (_modSpeed + 1) * _envMaster)
                {
                    _modTimer = 0;
                    if (_modUp) { if (_modGain < 32) { _modGain++; UpdateFreq(); } } else if (_modGain > 0) { _modGain--; UpdateFreq(); }
                }
            }
        }
        // modulation unit
        if (!_modHalt)
        {
            _modAcc += _modFreq;
            if (_modAcc > 0xFFFF)
            {
                _modAcc &= 0xFFFF;
                int e = _modTable[_modPos];
                _modPos = (_modPos + 1) & 0x1F;
                if (e == 4) _modCounter = 0;
                else
                {
                    _modCounter = (_modCounter + ModDelta[e]) & 0x7F;
                    if (_modCounter >= 64) _modCounter -= 128;
                }
                UpdateFreq();
            }
        }
        // wave unit
        if (!_waveHalt) _phase = (_phase + _effFreq) & 0x3FFFFF;
        int level = _wave[_phase >> 16] * Math.Min(_volGain, 32);
        float x = Scale * (level * MasterNum[_master] / 36f) / 32f;
        _lp += (x - _lp) * LpfK;
        Output = _lp;
    }
}
