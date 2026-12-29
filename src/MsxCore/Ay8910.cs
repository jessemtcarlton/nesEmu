using NesCore;

namespace MsxCore;

/// <summary>
/// The General Instrument AY-3-8910 programmable sound generator (the MSX's PSG, or its YM2149 equivalent): three square-wave
/// tone channels with 12-bit periods, a 5-bit noise generator (17-bit shift register), the mixer, 4-bit logarithmic levels or
/// the shared envelope (16 steps, the ten documented shapes of register 13) and the two 8-bit I/O ports, which the MSX wires to
/// its joystick ports (A: input, B: output). Written from the AY-3-8910 data sheet (registers, period formulas, envelope shapes,
/// the level curve of about 3 dB a step) and the MSX Technical Handbook's PSG chapter (docs/cleanroom/MSX.md).
/// </summary>
/// <remarks>
/// The machine clocks the chip at 1.789772 MHz (the CPU clock / 2); <see cref="Tick"/> is called every 16 of the chip's clocks
/// (32 CPU cycles), the rate at which the tone and noise counters count, and the envelope counts every 16 ticks.
/// </remarks>
public sealed partial class Ay8910
{
    /// <summary>The sixteen registers as written (R0-R15).</summary>
    public readonly byte[] Regs = new byte[16];
    /// <summary>The register the next data access goes to.</summary>
    public int Address;

    readonly int[] _toneCount = new int[3];
    readonly bool[] _toneOut = new bool[3];
    int _noiseCount;
    int _lfsr = 1;
    bool _noiseOut;
    int _envCount;
    int _envStep;
    bool _envHold, _envAttack, _envAlternate, _envDone;
    int _envSubTick;
    int _envHeld;

    /// <summary>What port A (R14) reads: the machine's joystick port selected by R15 bit 6, the keyboard layout bit and the
    /// cassette input; set by the machine before each read.</summary>
    [NonState] public Func<byte>? ReadPortA;

    /// <summary>The level of each of the 16 steps: about 3 dB apart (1/sqrt 2), 0 silent; scaled so three channels at full
    /// level stay below 1.</summary>
    static readonly float[] Levels = BuildLevels();

    static float[] BuildLevels()
    {
        var t = new float[16];
        for (int i = 1; i < 16; i++) t[i] = (float)(Math.Pow(2, (i - 15) / 2.0) * 0.30);
        return t;
    }

    public Ay8910() => Reset();

    /// <summary>The /RESET line: every register cleared, the generators at their start.</summary>
    public void Reset()
    {
        Array.Clear(Regs);
        Address = 0;
        Array.Clear(_toneCount);
        Array.Clear(_toneOut);
        _noiseCount = 0; _lfsr = 1; _noiseOut = false;
        _envCount = 0; _envStep = 0; _envSubTick = 0;
        StartEnvelope();
    }

    /// <summary>Selects the register (port A0h on the MSX).</summary>
    /// <summary>The chip debugger's listener (NesCore.ChipStudio): told every register write while attached. Not state.</summary>
    [NonState] public NesCore.ChipStudio.IChipWriteSink? WriteSink;

    /// <summary>Selects the register the next data write goes to.</summary>
    public void WriteAddress(byte v) => Address = v & 0x0F;

    /// <summary>Writes the selected register (port A1h). The unused bits of the period and level registers are kept as written
    /// but ignored; writing R13 restarts the envelope.</summary>
    public void WriteData(byte v)
    {
        WriteSink?.ChipWrite(Address, v);
        Regs[Address] = v;
        if (Address == 13) StartEnvelope();
    }

    /// <summary>Reads the selected register (port A2h): the unused high bits of the period and level registers read 0, port A
    /// reads the machine's inputs when it is an input (R7 bit 6 clear).</summary>
    public byte ReadData()
    {
        int r = Address;
        byte v = Regs[r];
        return r switch
        {
            1 or 3 or 5 => (byte)(v & 0x0F),
            6 => (byte)(v & 0x1F),
            8 or 9 or 10 => (byte)(v & 0x1F),
            13 => (byte)(v & 0x0F),
            14 => (Regs[7] & 0x40) == 0 ? ReadPortA?.Invoke() ?? 0xFF : v,
            _ => v,
        };
    }

    void StartEnvelope()
    {
        int shape = Regs[13] & 0x0F;
        // shapes 0-3 are 9 (\___), 4-7 are 15 (/___): continue = 0 means hold at 0 after one cycle
        if ((shape & 0x08) == 0) shape = (shape & 0x04) != 0 ? 0x0F : 0x09;
        _envAttack = (shape & 0x04) != 0;
        _envAlternate = (shape & 0x02) != 0;
        _envHold = (shape & 0x01) != 0;
        _envStep = 0;
        _envDone = false;
        _envHeld = 0;
        _envCount = 0;
        _envSubTick = 0;
    }

    int EnvelopeLevel => _envAttack ? _envStep : 15 - _envStep;

    /// <summary>Advances 16 chip clocks: the tone counters count twice (they run at the clock / 8, so a tone of period TP is
    /// clock / (16 TP), the data sheet's formula), the noise counter once, the envelope every 16 ticks.</summary>
    public void Tick()
    {
        for (int half = 0; half < 2; half++)
            for (int c = 0; c < 3; c++)
            {
                int period = Regs[c * 2] | (Regs[c * 2 + 1] & 0x0F) << 8;
                if (period == 0) period = 1;
                if (++_toneCount[c] >= period)
                {
                    _toneCount[c] = 0;
                    _toneOut[c] = !_toneOut[c];
                }
            }
        // the noise generator runs at half the tone rate: its counter counts every tick, the shift register every second period
        int np = Regs[6] & 0x1F;
        if (np == 0) np = 1;
        if (++_noiseCount >= np * 2)
        {
            _noiseCount = 0;
            // 17-bit register, taps at bits 0 and 3 (the data sheet's pseudo-random generator)
            int bit = (_lfsr ^ (_lfsr >> 3)) & 1;
            _lfsr = (_lfsr >> 1) | (bit << 16);
            _noiseOut = (_lfsr & 1) != 0;
        }
        if (++_envSubTick >= 16)
        {
            _envSubTick = 0;
            int ep = Regs[11] | Regs[12] << 8;
            if (ep == 0) ep = 1;
            if (++_envCount >= ep)
            {
                _envCount = 0;
                StepEnvelope();
            }
        }
    }

    void StepEnvelope()
    {
        if (_envDone) return;
        if (++_envStep < 16) return;
        // end of a 16-step cycle: a held shape stays at its last level (flipped when it alternates), the others start again
        if (_envHold)
        {
            int last = _envAttack ? 15 : 0;
            _envHeld = _envAlternate ? 15 - last : last;
            _envDone = true;
            return;
        }
        if (_envAlternate) _envAttack = !_envAttack;
        _envStep = 0;
    }

    /// <summary>The chip's output now: the three channels mixed (0 to about 0.9).</summary>
    public float Output()
    {
        byte mix = Regs[7];
        float sum = 0;
        int env = _envDone ? _envHeld : EnvelopeLevel;
        for (int c = 0; c < 3; c++)
        {
            bool tone = (mix & (1 << c)) != 0 || _toneOut[c];
            bool noise = (mix & (8 << c)) != 0 || _noiseOut;
            if (!(tone && noise) || (MuteMask >> c & 1) != 0) continue;
            int lv = Regs[8 + c];
            int level = (lv & 0x10) != 0 ? env : lv & 0x0F;
            sum += Levels[level];
        }
        return sum;
    }
}
