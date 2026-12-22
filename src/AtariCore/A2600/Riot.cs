namespace AtariCore;

/// <summary>
/// The 6532 RIOT of the 2600: 128 bytes of RAM, two 8-bit ports (port A: the joysticks, or the keypads' rows and the paddles'
/// buttons; port B: the console switches) with their direction registers, and the interval timer (1, 8, 64 or 1024 cycles a
/// count; after it passes zero it counts every cycle so a program can see how late it is). From the MOS 6532 data sheet and the
/// Stella Programmer's Guide.
/// </summary>
public sealed class Riot
{
    public readonly byte[] Ram = new byte[128];
    public byte Ora, Ddra, Orb, Ddrb;
    /// <summary>What the devices put on the port pins (bits the CPU does not drive).</summary>
    public byte InputA = 0xFF, InputB = 0xFF;
    public byte Timer;
    public int Interval = 1024, Prescale;
    /// <summary>TIMINT: bit 7 = the timer passed zero, bit 6 = an edge on PA7.</summary>
    public byte Flags;
    public bool EdgePositive;
    bool _pa7;

    public void PowerOn()
    {
        Array.Clear(Ram);
        Ora = Ddra = Orb = Ddrb = 0;
        InputA = InputB = 0xFF;
        // the timer's state at power-on is undefined; a game that waits on it before setting it (Activision's Boxing and
        // Checkers) needs it still counting at its slow rate rather than past zero
        Timer = 0x40;
        Interval = 1024;
        Prescale = 0;
        Flags = 0;
        EdgePositive = false;
        _pa7 = true;
    }

    /// <summary>One CPU cycle.</summary>
    public void Tick()
    {
        if (Prescale > 0) { Prescale--; return; }
        if (Timer == 0)
        {
            Timer = 0xFF;
            Interval = 1;
            Flags |= 0x80;
        }
        else Timer--;
        Prescale = Interval - 1;
        bool pa7 = (PortA & 0x80) != 0;
        if (pa7 != _pa7 && pa7 == EdgePositive) Flags |= 0x40;
        _pa7 = pa7;
    }

    public byte PortA => (byte)((Ora & Ddra) | (InputA & ~Ddra));
    public byte PortB => (byte)((Orb & Ddrb) | (InputB & ~Ddrb));

    /// <summary>A read of RIOT register space (address bits 0..4 used).</summary>
    public byte Read(int a)
    {
        if ((a & 4) == 0)
        {
            return (a & 3) switch { 0 => PortA, 1 => Ddra, 2 => PortB, _ => Ddrb };
        }
        if ((a & 1) == 0)
        {
            Flags &= 0x7F;
            return Timer;
        }
        byte f = Flags;
        Flags &= 0xBF;
        return f;
    }

    public void Write(int a, byte v)
    {
        if ((a & 4) == 0)
        {
            switch (a & 3)
            {
                case 0: Ora = v; break;
                case 1: Ddra = v; break;
                case 2: Orb = v; break;
                default: Ddrb = v; break;
            }
            return;
        }
        if ((a & 0x10) != 0)
        {
            // TIM1T / TIM8T / TIM64T / T1024T: the next cycle counts the first step
            Timer = v;
            Interval = (a & 3) switch { 0 => 1, 1 => 8, 2 => 64, _ => 1024 };
            Prescale = 0;
            Flags &= 0x7F;
            return;
        }
        EdgePositive = (a & 1) != 0;
    }
}
