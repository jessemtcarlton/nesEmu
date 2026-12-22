namespace FmTownsCore;

/// <summary>
/// One Intel 8259A programmable interrupt controller (Intel 8259A datasheet): initialisation words ICW1-4, the mask (OCW1), EOI
/// and rotation commands (OCW2), the read-register and special-mask commands (OCW3), edge or level triggering, fully nested and
/// special fully nested priority, automatic EOI, cascading. The FM Towns has two: the master at 00h / 02h with the slave on IR7
/// (FM TOWNS Technical Databook 3.2).
/// </summary>
public sealed class Pic8259
{
    /// <summary>Interrupt request, in-service and mask registers.</summary>
    public byte Irr, Isr, Imr;
    /// <summary>The input lines as the devices drive them (level).</summary>
    public byte Lines;
    /// <summary>Lines seen at the last edge check (edge-triggered mode).</summary>
    byte _lastLines;
    /// <summary>ICW1-ICW4.</summary>
    public byte Icw1, Icw2, Icw3, Icw4;
    /// <summary>Which ICW the next write to the odd port is (0 = operational: OCW1).</summary>
    public int InitStep;
    /// <summary>OCW3 read select: false IRR, true ISR.</summary>
    public bool ReadIsr;
    /// <summary>Special mask mode (OCW3).</summary>
    public bool SpecialMask;
    /// <summary>The lowest-priority IR after a rotation (priority runs from Lowest + 1).</summary>
    public int Lowest = 7;
    /// <summary>A poll command is pending: the next read of the even port returns the poll word.</summary>
    public bool Poll;
    /// <summary>The master's IR line the slave is wired to (cascade): set by the board.</summary>
    public int CascadeLine = -1;

    bool Level => (Icw1 & 8) != 0;
    bool AutoEoi => (Icw4 & 2) != 0;
    bool SpecialFullyNested => (Icw4 & 0x10) != 0;

    /// <summary>Sets an input line's level.</summary>
    public void SetLine(int irq, bool high)
    {
        byte m = (byte)(1 << irq);
        if (high) Lines |= m; else Lines &= (byte)~m;
        UpdateIrr();
    }

    void UpdateIrr()
    {
        // level-triggered: the request follows the line; edge-triggered: a rising edge sets it until acknowledged
        if (Level) Irr = Lines;
        else Irr |= (byte)(Lines & ~_lastLines);
        _lastLines = Lines;
    }

    /// <summary>The highest-priority request that may interrupt now, or -1.</summary>
    public int Pending
    {
        get
        {
            byte req = (byte)(Irr & ~Imr);
            if (req == 0) return -1;
            for (int k = 1; k <= 8; k++)
            {
                int irq = (Lowest + k) & 7;
                byte bit = (byte)(1 << irq);
                if ((Isr & bit) != 0 && !SpecialMask)
                {
                    // a higher-priority interrupt is in service; in special fully nested mode the cascade line may nest
                    if (!(SpecialFullyNested && irq == CascadeLine && (req & bit) != 0)) return -1;
                }
                if ((req & bit) != 0) return irq;
            }
            return -1;
        }
    }

    /// <summary>INT output.</summary>
    public bool Int => InitStep == 0 && Pending >= 0;

    /// <summary>The first INTA pulse: the request goes in service; returns the IR acknowledged (7 when nothing was pending, the
    /// 8259's spurious IR7).</summary>
    public int Acknowledge()
    {
        int irq = Pending;
        if (irq < 0) return 7;
        byte bit = (byte)(1 << irq);
        if (!Level) Irr &= (byte)~bit;
        if (!AutoEoi) Isr |= bit;
        return irq;
    }

    /// <summary>The vector the 8259 puts on the bus for IR <paramref name="irq"/> (8086 mode).</summary>
    public byte Vector(int irq) => (byte)((Icw2 & 0xF8) | irq);

    /// <summary>A write to the even (A0 = 0) port: ICW1, OCW2 or OCW3.</summary>
    public void WriteCommand(byte v)
    {
        if ((v & 0x10) != 0)
        {
            Icw1 = v;
            Imr = 0; Isr = 0; Irr = 0; _lastLines = 0;
            Lowest = 7; SpecialMask = false; ReadIsr = false; Poll = false;
            if ((v & 1) == 0) Icw4 = 0;
            InitStep = 2;
            UpdateIrr();
            return;
        }
        if ((v & 8) == 0)
        {
            int cmd = v >> 5, level = v & 7;
            switch (cmd)
            {
                case 1: EoiHighest(false); break;
                case 3: Isr &= (byte)~(1 << level); break;
                case 5: EoiHighest(true); break;
                case 6: Lowest = level; break;
                case 7: Isr &= (byte)~(1 << level); Lowest = level; break;
            }
            return;
        }
        if ((v & 4) != 0) Poll = true;
        if ((v & 2) != 0) ReadIsr = (v & 1) != 0;
        if ((v & 0x40) != 0) SpecialMask = (v & 0x20) != 0;
    }

    void EoiHighest(bool rotate)
    {
        for (int k = 1; k <= 8; k++)
        {
            int irq = (Lowest + k) & 7;
            if ((Isr & (1 << irq)) != 0)
            {
                Isr &= (byte)~(1 << irq);
                if (rotate) Lowest = irq;
                return;
            }
        }
    }

    /// <summary>A write to the odd (A0 = 1) port: ICW2-4 during initialisation, else OCW1 (the mask).</summary>
    public void WriteData(byte v)
    {
        switch (InitStep)
        {
            case 2:
                Icw2 = v;
                InitStep = (Icw1 & 2) == 0 ? 3 : (Icw1 & 1) != 0 ? 4 : 0;
                break;
            case 3:
                Icw3 = v;
                InitStep = (Icw1 & 1) != 0 ? 4 : 0;
                break;
            case 4:
                Icw4 = v;
                InitStep = 0;
                break;
            default:
                Imr = v;
                break;
        }
    }

    /// <summary>A read of the even port: the poll word after a poll command, else IRR or ISR as OCW3 selected.</summary>
    public byte ReadCommand()
    {
        if (Poll)
        {
            Poll = false;
            int irq = Pending;
            if (irq < 0) return 0;
            Acknowledge();
            return (byte)(0x80 | irq);
        }
        return ReadIsr ? Isr : Irr;
    }

    /// <summary>A read of the odd port: the mask.</summary>
    public byte ReadData() => Imr;

    /// <summary>Power-on state (uninitialised: everything masked off until ICW1).</summary>
    public void Reset()
    {
        Irr = Isr = Imr = 0;
        Lines = _lastLines = 0;
        Icw1 = Icw2 = Icw3 = Icw4 = 0;
        InitStep = 0;
        ReadIsr = SpecialMask = Poll = false;
        Lowest = 7;
    }
}
