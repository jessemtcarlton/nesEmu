namespace CommodoreCore;

/// <summary>
/// The MOS 6522 Versatile Interface Adapter (VIC-20: two of them; the 1541 drive: two), from the MOS 6522 data sheet: two 8-bit
/// ports with data direction registers and the CA1/CA2/CB1/CB2 control lines, timer 1 (one-shot or free-running, optionally
/// toggling PB7), timer 2 (one-shot or counting PB6 pulses), the shift register and the interrupt flag / enable registers.
/// <para>The machine calls <see cref="Tick"/> once per Φ2 cycle, <see cref="Read"/> / <see cref="Write"/> for the CPU's
/// accesses, sets the input pins (<see cref="PortAIn"/>, <see cref="PortBIn"/>, <see cref="SetCA1"/>, <see cref="SetCB1"/>, ...)
/// and reads the outputs (<see cref="PortAOut"/>, <see cref="PortBOut"/>, <see cref="CA2Out"/>, <see cref="CB2Out"/>,
/// <see cref="Irq"/>). Timer 1 takes N + 1.5 cycles from the write of its high byte to the interrupt (one shot) and N + 2 cycles
/// per period free-running, as the data sheet's timing diagrams show; the half cycle is rounded up.</para>
/// </summary>
public sealed class Via6522
{
    public const int IfrCA2 = 0x01, IfrCA1 = 0x02, IfrSR = 0x04, IfrCB2 = 0x08, IfrCB1 = 0x10, IfrT2 = 0x20, IfrT1 = 0x40;

    public byte Ora, Orb, Ddra, Ddrb, Acr, Pcr, Ifr, Ier, Sr;
    public ushort T1Counter = 0xFFFF, T1Latch = 0xFFFF, T2Counter = 0xFFFF;
    public byte T2LatchLow = 0xFF;
    /// <summary>Levels on the port pins driven from outside (a pin set as input reads these; 1 = high, the pull-up default).</summary>
    public byte PortAIn = 0xFF, PortBIn = 0xFF;
    /// <summary>Input latches (ACR bits 0 / 1: the port's input is latched on the CA1 / CB1 active edge).</summary>
    public byte LatchA, LatchB;
    public bool CA1, CA2In = true, CB1, CB2In = true;
    bool _t1Armed, _t1Reload, _t2Armed, _t2Reload, _pb7, _ca2Out = true, _cb2Out = true;
    int _srCount, _srTick, _ca2Pulse, _cb2Pulse;
    bool _pb6Last = true;

    /// <summary>The /IRQ output, active (true) while an enabled flag is set.</summary>
    public bool Irq => (Ifr & Ier & 0x7F) != 0;

    /// <summary>Port A pins as the outside sees them (outputs from ORA, inputs pulled up or driven).</summary>
    public byte PortAOut => (byte)((Ora & Ddra) | (PortAIn & ~Ddra));
    /// <summary>Port B pins as the outside sees them; PB7 is timer 1's output when ACR bit 7 is set.</summary>
    public byte PortBOut
    {
        get
        {
            byte v = (byte)((Orb & Ddrb) | (PortBIn & ~Ddrb));
            if ((Acr & 0x80) != 0) v = (byte)((v & 0x7F) | (_pb7 ? 0x80 : 0));
            return v;
        }
    }
    /// <summary>The CA2 pin when it is an output (PCR bit 3); high otherwise.</summary>
    public bool CA2Out => (Pcr & 0x08) == 0 || _ca2Out;
    /// <summary>The CB2 pin when it is an output (PCR bit 7, or the shift register shifting out); high otherwise.</summary>
    public bool CB2Out => ((Acr >> 2) & 7) is >= 4 ? _cb2Out : (Pcr & 0x80) == 0 || _cb2Out;

    public void Reset()
    {
        Ora = Orb = Ddra = Ddrb = Acr = Pcr = Ifr = Ier = Sr = 0;
        T1Counter = T1Latch = T2Counter = 0xFFFF;
        T2LatchLow = 0xFF;
        _t1Armed = _t1Reload = _t2Armed = _t2Reload = false;
        _pb7 = true;
        _ca2Out = _cb2Out = true;
        _ca2Pulse = _cb2Pulse = 0;
        _srCount = 0;
        _srTick = 0;
    }

    /// <summary>One Φ2 cycle: the timers count, the shift register shifts.</summary>
    public void Tick()
    {
        // pulse output modes: CA2 / CB2 went low for one cycle on the port access and come back high on their own
        if (_ca2Pulse > 0 && --_ca2Pulse == 0) _ca2Out = true;
        if (_cb2Pulse > 0 && --_cb2Pulse == 0) _cb2Out = true;
        // timer 1
        if (_t1Reload) { T1Counter = T1Latch; _t1Reload = false; }
        else
        {
            if (T1Counter == 0)
            {
                if (_t1Armed)
                {
                    Ifr |= IfrT1;
                    _pb7 = !_pb7;
                    if ((Acr & 0x40) == 0) _t1Armed = false; // one shot: only one interrupt until the high byte is written again
                }
                if ((Acr & 0x40) != 0) { _t1Reload = true; } // free-running: the latch goes back in on the next cycle (N + 2)
                else T1Counter = 0xFFFF;
            }
            else T1Counter--;
        }
        // timer 2: Φ2 mode only (pulse counting happens on PB6 edges, see SetPB6)
        if ((Acr & 0x20) == 0)
        {
            if (_t2Reload) { _t2Reload = false; }
            else
            {
                if (T2Counter == 0 && _t2Armed) { Ifr |= IfrT2; _t2Armed = false; }
                T2Counter--;
            }
        }
        if (((Acr >> 2) & 7) != 0) ShiftTick();
    }

    void ShiftTick()
    {
        int mode = (Acr >> 2) & 7;
        if (_srCount >= 8 && mode != 4) return;
        bool step = mode switch
        {
            1 or 4 or 5 => (byte)T2Counter == 0 && ++_srTick >= 2, // under timer 2 (its low byte): one bit per two underflows
            2 or 6 => ++_srTick >= 2, // under Φ2
            _ => false, // modes 3 and 7: external CB1 clock (SetCB1)
        };
        if (!step) return;
        _srTick = 0;
        ShiftOne(mode);
    }

    void ShiftOne(int mode)
    {
        if (mode >= 4)
        {
            _cb2Out = (Sr & 0x80) != 0;
            Sr = (byte)(Sr << 1 | Sr >> 7); // shifting out recirculates; mode 4 runs free
        }
        else Sr = (byte)(Sr << 1 | (CB2In ? 1 : 0));
        if (mode != 4 && ++_srCount == 8) Ifr |= IfrSR;
    }

    public byte Read(int reg)
    {
        switch (reg & 15)
        {
            case 0:
            {
                ClearB();
                byte input = (Acr & 0x02) != 0 ? LatchB : PortBIn;
                byte v = (byte)((Orb & Ddrb) | (input & ~Ddrb));
                if ((Acr & 0x80) != 0) v = (byte)((v & 0x7F) | (_pb7 ? 0x80 : 0));
                return v;
            }
            case 1:
                ClearA();
                CA2Handshake();
                return ReadA();
            case 2: return Ddrb;
            case 3: return Ddra;
            case 4: Ifr &= unchecked((byte)~IfrT1); return (byte)T1Counter;
            case 5: return (byte)(T1Counter >> 8);
            case 6: return (byte)T1Latch;
            case 7: return (byte)(T1Latch >> 8);
            case 8: Ifr &= unchecked((byte)~IfrT2); return (byte)T2Counter;
            case 9: return (byte)(T2Counter >> 8);
            case 10: Ifr &= unchecked((byte)~IfrSR); _srCount = 0; return Sr;
            case 11: return Acr;
            case 12: return Pcr;
            case 13: return (byte)(Ifr | (Irq ? 0x80 : 0));
            case 14: return (byte)(Ier | 0x80);
            default: return ReadA();
        }
    }

    byte ReadA() => (byte)((Ora & Ddra) | (((Acr & 0x01) != 0 ? LatchA : PortAIn) & ~Ddra));

    /// <summary>Reads without side effects (debuggers, RAM viewers).</summary>
    public byte Peek(int reg) => (reg & 15) switch
    {
        0 => (byte)((Orb & Ddrb) | (PortBIn & ~Ddrb)),
        1 or 15 => ReadA(),
        4 => (byte)T1Counter, 8 => (byte)T2Counter, 10 => Sr,
        13 => (byte)(Ifr | (Irq ? 0x80 : 0)), 14 => (byte)(Ier | 0x80),
        _ => 0,
    };

    public void Write(int reg, byte v)
    {
        switch (reg & 15)
        {
            case 0:
                Orb = v; ClearB();
                if ((Pcr & 0xE0) == 0x80) _cb2Out = false;
                else if ((Pcr & 0xE0) == 0xA0) { _cb2Out = false; _cb2Pulse = 2; }
                break;
            case 1: Ora = v; ClearA(); CA2Handshake(); break;
            case 2: Ddrb = v; break;
            case 3: Ddra = v; break;
            case 4: case 6: T1Latch = (ushort)((T1Latch & 0xFF00) | v); break;
            case 5:
                T1Latch = (ushort)((T1Latch & 0x00FF) | v << 8);
                Ifr &= unchecked((byte)~IfrT1);
                T1Counter = T1Latch;
                _t1Reload = true; // the counter counts from the cycle after the next
                _t1Armed = true;
                if ((Acr & 0x80) != 0) _pb7 = false;
                break;
            case 7: T1Latch = (ushort)((T1Latch & 0x00FF) | v << 8); Ifr &= unchecked((byte)~IfrT1); break;
            case 8: T2LatchLow = v; break;
            case 9:
                T2Counter = (ushort)(T2LatchLow | v << 8);
                Ifr &= unchecked((byte)~IfrT2);
                _t2Armed = true;
                _t2Reload = true;
                break;
            case 10: Sr = v; Ifr &= unchecked((byte)~IfrSR); _srCount = 0; _srTick = 0; break;
            case 11: Acr = v; break;
            case 12:
                Pcr = v;
                if ((v & 0x0E) == 0x0C) _ca2Out = false; else if ((v & 0x0E) == 0x0E) _ca2Out = true;
                if ((v & 0xE0) == 0xC0) _cb2Out = false; else if ((v & 0xE0) == 0xE0) _cb2Out = true;
                break;
            case 13: Ifr &= (byte)~(v & 0x7F); break;
            case 14: if ((v & 0x80) != 0) Ier |= (byte)(v & 0x7F); else Ier &= (byte)~(v & 0x7F); break;
            default: Ora = v; break;
        }
    }

    // reading or writing ORA starts CA2's handshake (low until CA1's active edge) or its one-cycle pulse
    void CA2Handshake()
    {
        if ((Pcr & 0x0E) == 0x08) _ca2Out = false;
        else if ((Pcr & 0x0E) == 0x0A) { _ca2Out = false; _ca2Pulse = 2; }
    }

    // reading or writing port A clears CA1 and CA2 (CA2 not in its "independent" modes)
    void ClearA()
    {
        Ifr &= unchecked((byte)~IfrCA1);
        if ((Pcr & 0x0A) != 0x02) Ifr &= unchecked((byte)~IfrCA2);
    }

    void ClearB()
    {
        Ifr &= unchecked((byte)~IfrCB1);
        if ((Pcr & 0xA0) != 0x20) Ifr &= unchecked((byte)~IfrCB2);
    }

    /// <summary>The CA1 input pin; the edge PCR bit 0 selects (0 = falling, 1 = rising) sets the flag and latches port A.</summary>
    public void SetCA1(bool level)
    {
        if (level == CA1) return;
        bool rising = level;
        CA1 = level;
        if (rising == ((Pcr & 0x01) != 0))
        {
            Ifr |= IfrCA1;
            LatchA = PortAIn;
            if ((Pcr & 0x0E) == 0x08) _ca2Out = true; // handshake mode: CA1's active edge ends the data-ready pulse
        }
    }

    /// <summary>The CA2 pin as an input (PCR bit 3 clear): the edge PCR bit 2 selects sets the flag.</summary>
    public void SetCA2(bool level)
    {
        if (level == CA2In) return;
        CA2In = level;
        if ((Pcr & 0x08) == 0 && level == ((Pcr & 0x04) != 0)) Ifr |= IfrCA2;
    }

    /// <summary>The CB1 input pin (edge per PCR bit 4); also the shift register's external clock.</summary>
    public void SetCB1(bool level)
    {
        if (level == CB1) return;
        CB1 = level;
        if (level == ((Pcr & 0x10) != 0))
        {
            Ifr |= IfrCB1;
            LatchB = PortBIn;
            if ((Pcr & 0xE0) == 0x80) _cb2Out = true;
        }
        int mode = (Acr >> 2) & 7;
        if (level && mode is 3 or 7 && _srCount < 8) ShiftOne(mode);
    }

    /// <summary>The CB2 pin as an input (PCR bit 7 clear): the edge PCR bit 6 selects sets the flag.</summary>
    public void SetCB2(bool level)
    {
        if (level == CB2In) return;
        CB2In = level;
        if ((Pcr & 0x80) == 0 && level == ((Pcr & 0x40) != 0)) Ifr |= IfrCB2;
    }

    /// <summary>The PB6 input: timer 2 counts its falling edges in pulse-counting mode (ACR bit 5).</summary>
    public void SetPB6(bool level)
    {
        if (_pb6Last && !level && (Acr & 0x20) != 0)
        {
            if (T2Counter == 0 && _t2Armed) { Ifr |= IfrT2; _t2Armed = false; }
            T2Counter--;
        }
        _pb6Last = level;
    }
}
