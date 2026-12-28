namespace CommodoreCore;

/// <summary>The two SID revisions: the 6581 of the first C64s (non-linear filter, a large DC offset in the mixer that makes
/// volume-register sample playback loud) and the 8580 of the C64C (linear filter, almost no DC, stronger combined waveforms).</summary>
public enum SidModel { Mos6581, Mos8580 }

/// <summary>
/// The MOS 6581 / 8580 Sound Interface Device, from the 6581 data sheet, the Commodore 64 Programmer's Reference Guide and
/// published observations of the chip (docs/cleanroom/COMMODORE-SID.md): three voices, each a 24-bit phase accumulator driving
/// triangle, sawtooth, pulse and noise waveform generators into a 12-bit DAC multiplied by an 8-bit ADSR envelope; hard sync and
/// ring modulation; a multimode filter with resonance; and the master volume.
/// <para>The machine calls <see cref="Clock"/> with whole Φ2 cycles, in batches of any size: everything runs per cycle inside,
/// so the result does not depend on the batch. Register writes and reads happen between batches. The audio is produced at the
/// chip's clock and band-limited down to <see cref="SampleRate"/> (Sid.Audio.cs); <see cref="DiscardOutput"/> skips that part
/// (run-ahead) while the oscillators, the noise generator and the envelopes, which the CPU can read back, still advance.</para>
/// </summary>
public sealed partial class Sid
{
    // envelope states
    const int Attack = 0, Decay = 1, Release = 2;

    /// <summary>The envelope rate counter's period for each 4-bit rate (cycles per envelope step). Attack takes 255 of these;
    /// decay and release take about three times as long through the exponential divider. These are the values observed on
    /// real chips, and they match the data sheet's table at 1 MHz (2 ms ... 8 s attack) to within a few percent.</summary>
    static readonly int[] RatePeriod = [9, 32, 63, 95, 149, 220, 267, 313, 392, 977, 1954, 3126, 3907, 11720, 19532, 31251];

    /// <summary>Registers 0-31 as last written (the write-only ones; <see cref="Peek"/> shows them).</summary>
    public byte[] Regs = new byte[32];
    /// <summary>Paddle positions the machine sets (POTX / POTY, $D419 / $D41A): the 6581 measures them itself every 512
    /// cycles; the machine supplies the result.</summary>
    public byte PotX = 0xFF, PotY = 0xFF;

    SidModel _model;
    // per voice: the decoded registers
    readonly int[] _freq = new int[3], _pw = new int[3], _ctrl = new int[3], _ad = new int[3], _sr = new int[3];
    // per voice: oscillator, noise shift register, the output a voice holds when no waveform is selected
    readonly int[] _acc = new int[3], _lfsr = [0x7FFFFF, 0x7FFFFF, 0x7FFFFF], _held = new int[3];
    // per voice: envelope counter, state, rate counter, exponential divider and its period
    readonly int[] _env = new int[3], _envState = [Release, Release, Release], _rateCnt = new int[3], _expCnt = new int[3];
    readonly int[] _expPeriod = [1, 1, 1];
    // the data bus as the chip last saw it: reading a write-only register returns it until the charge leaks away
    int _bus, _busTtl;

    /// <summary>Creates a SID of the given revision, in its reset state.</summary>
    public Sid(SidModel model)
    {
        _model = model;
        SetupAudio();
    }

    /// <summary>The revision. Switching takes effect at once (filter curve, DC offset, combined waveforms); nothing is reset.</summary>
    public SidModel Model
    {
        get => _model;
        set { _model = value; _coefKey = -1; }
    }

    /// <summary>The /RES line: every register is cleared and the voices fall silent.</summary>
    public void Reset()
    {
        Array.Clear(Regs);
        for (int v = 0; v < 3; v++)
        {
            _freq[v] = _pw[v] = _ctrl[v] = _ad[v] = _sr[v] = 0;
            _acc[v] = 0;
            _lfsr[v] = 0x7FFFFF;
            _held[v] = 0;
            _env[v] = 0;
            _envState[v] = Release;
            _rateCnt[v] = 0;
            _expCnt[v] = 0;
            _expPeriod[v] = 1;
        }
        _bus = 0;
        _busTtl = 0;
        ResetAudio();
    }

    /// <summary>How long (Φ2 cycles) the data bus keeps a written value for reads of write-only registers. The real chip's bus
    /// is a capacitance that leaks: a few milliseconds on the 6581, much longer on the 8580. A simple model: the value is held
    /// for this time, then reads return 0.</summary>
    int BusHold => _model == SidModel.Mos6581 ? 7000 : 600000;

    /// <summary>The chip debugger's listener (NesCore.ChipStudio): told every register write while attached. Not state.</summary>
    [NesCore.NonState] public NesCore.ChipStudio.IChipWriteSink? WriteSink;

    /// <summary>A CPU write ($D400 + reg, the machine passes the address and 31).</summary>
    public void Write(int reg, byte value)
    {
        reg &= 31;
        WriteSink?.ChipWrite(reg, value);
        _bus = value;
        _busTtl = BusHold;
        Regs[reg] = value;
        if (reg >= 0x15) return; // filter and volume: read from Regs where they are used
        int v = reg / 7;
        switch (reg % 7)
        {
            case 0: _freq[v] = (_freq[v] & 0xFF00) | value; break;
            case 1: _freq[v] = (_freq[v] & 0x00FF) | value << 8; break;
            case 2: _pw[v] = (_pw[v] & 0xF00) | value; break;
            case 3: _pw[v] = (_pw[v] & 0x0FF) | (value & 0x0F) << 8; break;
            case 4: WriteControl(v, value); break;
            case 5: _ad[v] = value; break;
            case 6: _sr[v] = value; break;
        }
    }

    void WriteControl(int v, int value)
    {
        int old = _ctrl[v];
        // a voice switched to no waveform keeps driving the DAC with its last output (the "floating" DAC input)
        if ((value & 0xF0) == 0 && (old & 0xF0) != 0) _held[v] = WaveOut(v);
        _ctrl[v] = value;
        if ((value & 0x08) != 0)
        {
            // the test bit holds the oscillator at zero and resets the noise shift register (it fills with ones)
            _acc[v] = 0;
            _lfsr[v] = 0x7FFFFF;
        }
        bool gate = (value & 1) != 0, wasGate = (old & 1) != 0;
        if (gate && !wasGate) _envState[v] = Attack;
        else if (!gate && wasGate) _envState[v] = Release;
    }

    /// <summary>A CPU read: POTX, POTY, OSC3 (the top 8 bits of voice 3's waveform), ENV3 (voice 3's envelope); the write-only
    /// registers return what is left on the data bus.</summary>
    public byte Read(int reg)
    {
        reg &= 31;
        if (reg is >= 0x19 and <= 0x1C)
        {
            byte r = Peek(reg);
            _bus = r;
            _busTtl = BusHold;
            return r;
        }
        return _busTtl > 0 ? (byte)_bus : (byte)0;
    }

    /// <summary>A side-effect-free read for debuggers: the readable registers as <see cref="Read"/>, the write-only ones as last
    /// written.</summary>
    public byte Peek(int reg)
    {
        reg &= 31;
        return reg switch
        {
            0x19 => PotX,
            0x1A => PotY,
            0x1B => (byte)(WaveOut(2) >> 4),
            0x1C => (byte)_env[2],
            _ => Regs[reg],
        };
    }

    /// <summary>Advances the chip by <paramref name="cycles"/> Φ2 cycles.</summary>
    public void Clock(int cycles)
    {
        if (cycles <= 0) return;
        _busTtl = _busTtl > cycles ? _busTtl - cycles : 0;
        bool audio = !DiscardOutput;
        if (audio) EnsureCoefficients();
        int[] acc = _acc, freq = _freq, ctrl = _ctrl;
        for (; cycles > 0; cycles--)
        {
            int rise = 0;
            for (int v = 0; v < 3; v++)
            {
                if ((ctrl[v] & 0x08) == 0)
                {
                    int a = acc[v], n = (a + freq[v]) & 0xFFFFFF;
                    acc[v] = n;
                    int up = ~a & n;
                    if ((up & 0x800000) != 0) rise |= 1 << v;
                    // the noise shift register is clocked by bit 19 of the oscillator going high
                    if ((up & 0x080000) != 0) ClockNoise(v);
                }
                StepEnvelope(v);
            }
            // hard sync: a voice with SYNC set is reset when its source's oscillator MSB rises (voice 1 <- 3, 2 <- 1, 3 <- 2)
            if (rise != 0)
            {
                if ((ctrl[0] & 0x02) != 0 && (rise & 4) != 0) acc[0] = 0;
                if ((ctrl[1] & 0x02) != 0 && (rise & 1) != 0) acc[1] = 0;
                if ((ctrl[2] & 0x02) != 0 && (rise & 2) != 0) acc[2] = 0;
            }
            if (audio) AudioCycle();
        }
    }

    void ClockNoise(int v)
    {
        int r = _lfsr[v];
        int c = _ctrl[v];
        // Noise combined with another waveform: the other waveform's zero bits pull the shared output lines low, and those
        // lines are written back into the shift register. The register gradually fills with zeros and noise stops (it stays
        // silent until the test bit refills it).
        if ((c & 0x80) != 0 && (c & 0x70) != 0)
        {
            int noise = NoiseOut(r);
            int lost = noise & ~WaveOut(v);
            r &= ~NoiseBits(lost);
        }
        int bit = ((r >> 22) ^ (r >> 17)) & 1;
        _lfsr[v] = ((r << 1) | bit) & 0x7FFFFF;
    }

    void StepEnvelope(int v)
    {
        int st = _envState[v];
        int rate = st == Attack ? _ad[v] >> 4 : st == Decay ? _ad[v] : _sr[v];
        // The rate counter is a 15-bit counter compared for equality with the period. A change to a shorter period while the
        // counter is already past it means the counter must wrap all the way round (32768 cycles) first: the "ADSR bug" that
        // makes notes sometimes start late, and the reason players do a hard restart.
        int rc = (_rateCnt[v] + 1) & 0x7FFF;
        if (rc != RatePeriod[rate & 15]) { _rateCnt[v] = rc; return; }
        _rateCnt[v] = 0;
        int e = _env[v] & 0xFF;
        if (st == Attack)
        {
            _expCnt[v] = 0;
            if (e < 0xFF) e++;
            if (e == 0xFF) _envState[v] = Decay;
        }
        else
        {
            // decay and release pass through a divider whose period grows as the level falls: a piecewise approximation of an
            // exponential curve
            if (++_expCnt[v] < _expPeriod[v]) return;
            _expCnt[v] = 0;
            int sustain = (_sr[v] >> 4) * 0x11;
            if (e != 0 && (st == Release || e != sustain)) e--; // at zero the counter freezes until the next attack
        }
        _env[v] = e;
        // the divider's period is switched when the counter passes these values (in either direction)
        switch (e)
        {
            case 0xFF: _expPeriod[v] = 1; break;
            case 0x5D: _expPeriod[v] = 2; break;
            case 0x36: _expPeriod[v] = 4; break;
            case 0x1A: _expPeriod[v] = 8; break;
            case 0x0E: _expPeriod[v] = 16; break;
            case 0x06: _expPeriod[v] = 30; break;
            case 0x00: _expPeriod[v] = 1; break;
        }
    }
}
