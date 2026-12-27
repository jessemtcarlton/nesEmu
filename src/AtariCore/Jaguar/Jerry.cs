using NesCore;

namespace AtariCore;

/// <summary>
/// Jerry (Technical Reference Manual, "Jerry", "Programmable Timers", "Jerry Interrupts", "Synchronous Serial Interface",
/// "Controllers"; docs/cleanroom/JAGUAR.md): the two timers (prescaler and divider, interrupting the DSP and the 68000), the
/// interrupt control register (J_INT, which drives Tom's Jerry interrupt), the joystick registers, the I2S sound output and its
/// word-strobe interrupt, the DSP's registers and RAM (through the 16-bit doorway), the wave table ROM and the cartridge
/// EEPROM's pins.
/// </summary>
public sealed class Jerry
{
    [NonState] readonly Jaguar _j;

    /// <summary>JPIT1-JPIT4: timer 1 prescaler and divider, timer 2 prescaler and divider.</summary>
    public readonly ushort[] Timer = new ushort[4];
    /// <summary>When each timer next reaches zero (long.MaxValue while off).</summary>
    public readonly long[] TimerNext = [long.MaxValue, long.MaxValue];
    /// <summary>J_INT: the enabled sources (bits 0-5) and the pending ones.</summary>
    public int IntEnable, IntPending;
    /// <summary>JOYSTICK as last written (the row select outputs, the output enable, the audio enable bit 8).</summary>
    public ushort Joystick;
    /// <summary>SCLK, SMODE and the I2S data registers as written (F1A148h, F1A14Ch).</summary>
    public uint Sclk, Smode, I2s148, I2s14C;
    /// <summary>The next word-strobe edge.</summary>
    public long I2sNext = long.MaxValue;
    /// <summary>The word strobe's level.</summary>
    public bool WordStrobe;
    public uint ReadLatch, WriteLatch;
    /// <summary>The UART (ComLynx / MIDI): ASICTRL and ASICLK as written, and the clock its transmit buffer empties at
    /// (long.MaxValue while empty). Nothing is connected: no character is ever received.</summary>
    public ushort AsiCtrl, AsiClk;
    public long AsiTxDone = long.MaxValue;
    /// <summary>The cartridge's serial EEPROM.</summary>
    public readonly JaguarEeprom Eeprom = new();

    public Jerry(Jaguar j) => _j = j;

    public void PowerOn()
    {
        Array.Clear(Timer);
        TimerNext[0] = TimerNext[1] = long.MaxValue;
        IntEnable = IntPending = 0;
        Joystick = 0;
        Sclk = Smode = I2s148 = I2s14C = 0;
        I2sNext = long.MaxValue;
        WordStrobe = false;
        ReadLatch = WriteLatch = 0;
        AsiCtrl = AsiClk = 0;
        AsiTxDone = long.MaxValue;
        Eeprom.PowerOn();
    }

    /// <summary>A Jerry interrupt source (0 external, 1 DSP, 2 timer 1, 3 timer 2, 4 UART, 5 I2S) asks: pending while enabled,
    /// and Tom's Jerry interrupt follows.</summary>
    public void Interrupt(int source)
    {
        if ((IntEnable >> source & 1) == 0) return;
        IntPending |= 1 << source;
        _j.Tom.Interrupt(4);
    }

    long Period(int t) => (long)(Timer[2 * t] + 1) * (Timer[2 * t + 1] + 1);

    void RestartTimer(int t, long now) => TimerNext[t] = Timer[2 * t] == 0 && Timer[2 * t + 1] == 0 ? long.MaxValue : now + Period(t);

    long I2sHalfPeriod() => 32L * (Sclk + 1); // 16 bit clocks of SCLK frequency (system / (2 (N + 1)))

    void RestartI2s(long now) => I2sNext = (Smode & 1) != 0 && (Smode & 4) != 0 ? now + I2sHalfPeriod() : long.MaxValue;

    /// <summary>The timers and the word strobe whose time has come (called between slices).</summary>
    public void Tick(long now)
    {
        for (int t = 0; t < 2; t++)
        {
            while (now >= TimerNext[t])
            {
                _j.Dsp.Raise(2 + t);
                Interrupt(2 + t);
                TimerNext[t] += Period(t);
            }
        }
        if (now >= AsiTxDone)
        {
            // the character has gone: the transmit buffer is empty again (an interrupt with TINTEN)
            AsiTxDone = long.MaxValue;
            if ((AsiCtrl & 0x10) != 0) Interrupt(4);
        }
        while (now >= I2sNext)
        {
            WordStrobe = !WordStrobe;
            if (WordStrobe ? (Smode & 8) != 0 : (Smode & 0x10) != 0) _j.Dsp.Raise(1);
            I2sNext += I2sHalfPeriod();
        }
    }

    /// <summary>The earliest timer event.</summary>
    public long NextEvent => Math.Min(Math.Min(Math.Min(TimerNext[0], TimerNext[1]), I2sNext), AsiTxDone);

    /// <summary>ASISTAT (the manual's "Asynchronous Serial Status"): bits 0-5 and 14 echo ASICTRL, TBE (bit 8) is set while the
    /// transmit buffer is empty, SERSIN (bit 13) shows the idle receive line (high: nothing connected; BeamRacer's reading,
    /// unverified); RBF and the error bits stay 0 since nothing is ever received.</summary>
    public ushort AsiStatus => (ushort)((AsiCtrl & 0x403F) | (AsiTxDone == long.MaxValue ? 0x100 : 0) | ((AsiCtrl & 8) == 0 ? 0x2000 : 0));

    /// <summary>A character's time on the line: start, eight data bits, parity and stop, 16 clocks of the ASICLK divider each.</summary>
    long AsiCharTime => 11L * 16 * (AsiClk + 1);

    // ---------------------------------------------------------------- the I/O bus

    public ushort Read16(uint a)
    {
        uint off = a & 0xFFFF;
        switch (off)
        {
            case 0x20: return (ushort)(IntPending & 0x3F);
            case 0x30: return 0; // ASIDATA: the last character received (none)
            case 0x32: return AsiStatus;
            case 0x34: return AsiClk;
            case 0x4000: return _j.ReadJoystick();
            case 0x4002: return _j.ReadButtons();
        }
        if (off >= 0x4800 && off < 0x6000) return Eeprom.Access(off, false, 0);
        if (off >= 0xB000 && off < 0xD000)
        {
            uint l = _j.Dsp.Ram[(off - 0xB000) >> 2];
            return (ushort)((off & 2) == 0 ? l >> 16 : l);
        }
        if (off >= 0xA000 && off < 0xE000)
        {
            if ((off & 2) != 0) return (ushort)ReadLatch;
            uint v = Read32(a & ~3u);
            ReadLatch = v & 0xFFFF;
            return (ushort)(v >> 16);
        }
        return 0xFFFF;
    }

    public void Write16(uint a, ushort v)
    {
        uint off = a & 0xFFFF;
        if (off < 0x08) { Timer[off >> 1] = v; RestartTimer((int)(off >> 2), _j.Clock); return; }
        switch (off)
        {
            case 0x20:
                IntEnable = v & 0x3F;
                IntPending &= ~(v >> 8 & 0x3F);
                IntPending &= IntEnable;
                return;
            case 0x4000: Joystick = v; return;
            case 0x30: // ASIDATA: the character goes out (to nothing) after a character time
                AsiTxDone = _j.Clock + AsiCharTime;
                return;
            case 0x32: AsiCtrl = v; return;
            case 0x34: AsiClk = v; return;
        }
        if (off >= 0x4800 && off < 0x6000) { Eeprom.Access(off, true, v); return; }
        if (off >= 0xB000 && off < 0xD000)
        {
            ref uint l = ref _j.Dsp.Ram[(off - 0xB000) >> 2];
            l = (off & 2) == 0 ? (l & 0xFFFF) | (uint)v << 16 : (l & 0xFFFF0000) | v;
            return;
        }
        if (off >= 0xA000 && off < 0xE000)
        {
            if ((off & 2) == 0) { WriteLatch = v; return; }
            Write32(0xF10000 | (off & ~3u), WriteLatch << 16 | v);
        }
    }

    /// <summary>A 32-bit read (the DSP's local bus and the other 32-bit masters).</summary>
    public uint Read32(uint a)
    {
        uint off = a & 0xFFFC;
        if (off >= 0xB000 && off < 0xD000) return _j.Dsp.Ram[(off - 0xB000) >> 2];
        if (off >= 0xD000 && off < 0xE000) return (uint)(int)WaveTable[(off - 0xD000) >> 2 & 1023];
        if (off >= 0xA100 && off < 0xA124) return _j.Dsp.ReadRegister(0xF10000 | off);
        if (off >= 0xA140 && off < 0xA160)
        {
            return off switch
            {
                0xA150 => WordStrobe ? 1u : 0, // SSTAT
                _ => 0, // received data: nothing is connected
            };
        }
        if (off < 0xA000) return (uint)Read16(a & ~3u) << 16 | Read16((a & ~3u) + 2);
        return 0;
    }

    /// <summary>A 32-bit write.</summary>
    public void Write32(uint a, uint v)
    {
        uint off = a & 0xFFFC;
        if (off >= 0xB000 && off < 0xD000) { _j.Dsp.Ram[(off - 0xB000) >> 2] = v; return; }
        if (off >= 0xA100 && off < 0xA124) { _j.Dsp.WriteRegister(0xF10000 | off, v); return; }
        switch (off)
        {
            case 0xA148: I2s148 = v & 0xFFFF; return;
            case 0xA14C: I2s14C = v & 0xFFFF; return;
            case 0xA150: Sclk = v & 0xFF; RestartI2s(_j.Clock); return;
            case 0xA154: Smode = v & 0x3F; RestartI2s(_j.Clock); return;
        }
        if (off < 0xA000)
        {
            Write16(0xF10000 | off, (ushort)(v >> 16));
            Write16(0xF10000 | (off + 2), (ushort)v);
        }
    }

    /// <summary>The audio is enabled (JOYSTICK bit 8; muted after reset).</summary>
    public bool AudioOn => (Joystick & 0x100) != 0;

    /// <summary>The right channel's sample (F1A148h: R_DAC in the manual's DAC names, the left I2S word in its I2S names; the
    /// DAC names are BeamRacer's choice, unverified by ear).</summary>
    public short Right => (short)I2s148;

    /// <summary>The left channel's sample (F1A14Ch).</summary>
    public short Left => (short)I2s14C;

    /// <summary>The wave table ROM: eight 128-entry signed 16-bit tables in the order the manual lists (triangle, sine,
    /// amplitude-modulated sine, sine plus second harmonic, chirp, noisy triangle, spike, noise). The manual gives only their
    /// shapes; BeamRacer computes its own tables of those shapes (not the console's values).</summary>
    public static readonly short[] WaveTable = MakeWaveTable();

    static short[] MakeWaveTable()
    {
        var t = new short[1024];
        uint seed = 0x1234567;
        for (int i = 0; i < 128; i++)
        {
            double ph = i / 128.0;
            double tri = ph < 0.25 ? ph * 4 : ph < 0.75 ? 2 - ph * 4 : ph * 4 - 4;
            double sin = Math.Sin(2 * Math.PI * ph);
            seed = seed * 1103515245 + 12345;
            double noise = ((seed >> 16) & 0x7FFF) / 16384.0 - 1;
            t[i] = Q(tri);
            t[128 + i] = Q(sin);
            t[256 + i] = Q(sin * (0.5 + 0.5 * Math.Sin(2 * Math.PI * ph * 4)));
            t[384 + i] = Q((sin + 0.5 * Math.Sin(4 * Math.PI * ph)) / 1.5);
            t[512 + i] = Q(Math.Sin(2 * Math.PI * ph * (1 + 3 * ph)));
            t[640 + i] = Q(tri * 0.8 + noise * 0.2);
            t[768 + i] = i == 0 ? (short)32767 : (short)0;
            t[896 + i] = Q(noise);
        }
        return t;
    }

    static short Q(double v) => (short)Math.Clamp(Math.Round(v * 32767), -32768, 32767);
}
