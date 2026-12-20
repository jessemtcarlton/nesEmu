namespace PmCore;

// The interrupt controller (Interrupt Hardware, Registers $20-$2A): an event latches its bit in IRQ_ACT (on its rising edge) until
// software writes a 1 there; a latched interrupt is requested when its IRQ_ENA bit is set and its group's 2-bit priority
// (IRQ_PRI) is not 0. The highest priority wins, then the lowest number; the CPU takes it when the priority is above its
// I1 I0 level (S1C88 manual 3.5.3).
public sealed partial class Pm
{
    /// <summary>The interrupt numbers (BIOS vector table).</summary>
    public const int IrqPrcCopy = 0x03, IrqPrcRender = 0x04, IrqTimer2Hi = 0x05, IrqTimer2Lo = 0x06, IrqTimer1Hi = 0x07,
        IrqTimer1Lo = 0x08, IrqTimer3Hi = 0x09, IrqTimer3Pivot = 0x0A, Irq32Hz = 0x0B, Irq8Hz = 0x0C, Irq2Hz = 0x0D, Irq1Hz = 0x0E,
        IrqIr = 0x0F, IrqShock = 0x10, IrqCartridge = 0x14, IrqPowerKey = 0x15;

    /// <summary>IRQ_ACT1-4 ($27-$2A).</summary>
    readonly byte[] _irqActive = new byte[4];

    /// <summary>Where each interrupt (3-1Fh) has its IRQ_ENA / IRQ_ACT bit: register index (0-3) x 8 + bit; -1 for none.</summary>
    static readonly sbyte[] IrqBit = MakeIrqBits();

    /// <summary>Each interrupt's priority field: register ($20-$22) index x 8 + the field's low bit.</summary>
    static readonly sbyte[] IrqPriority = MakeIrqPriorities();

    static sbyte[] MakeIrqBits()
    {
        var t = new sbyte[0x20];
        Array.Fill(t, (sbyte)-1);
        for (int i = 0; i < 8; i++) t[0x03 + i] = (sbyte)(0 * 8 + 7 - i);       // $23 / $27: 03h-0Ah from bit 7
        for (int i = 0; i < 4; i++) t[0x0B + i] = (sbyte)(1 * 8 + 5 - i);       // $24 / $28: 0Bh-0Eh at bits 5-2
        t[0x13] = 1 * 8 + 1; t[0x14] = 1 * 8 + 0;                               // cartridge eject / cartridge
        for (int i = 0; i < 8; i++) t[0x15 + i] = (sbyte)(2 * 8 + 7 - i);       // $25 / $29: keys 15h-1Ch
        t[0x0F] = 3 * 8 + 7; t[0x10] = 3 * 8 + 6; t[0x11] = 3 * 8 + 5; t[0x12] = 3 * 8 + 4; // $26 / $2A
        t[0x1D] = 3 * 8 + 2; t[0x1E] = 3 * 8 + 1; t[0x1F] = 3 * 8 + 0;
        return t;
    }

    static sbyte[] MakeIrqPriorities()
    {
        var t = new sbyte[0x20];
        Array.Fill(t, (sbyte)-1);
        t[0x03] = t[0x04] = 6; t[0x05] = t[0x06] = 4; t[0x07] = t[0x08] = 2; t[0x09] = t[0x0A] = 0;    // $20
        for (int i = 0x0B; i <= 0x0E; i++) t[i] = 8 + 6;                                              // $21
        t[0x13] = t[0x14] = 8 + 4;
        for (int i = 0x15; i <= 0x1C; i++) t[i] = 8 + 2;
        t[0x1D] = t[0x1E] = t[0x1F] = 8 + 0;
        t[0x0F] = t[0x10] = t[0x11] = t[0x12] = 16 + 0;                                               // $22
        return t;
    }

    /// <summary>An interrupt event: latches its IRQ_ACT bit.</summary>
    internal void RaiseIrq(int irq)
    {
        int b = IrqBit[irq];
        if (b < 0) return;
        _irqActive[b >> 3] |= (byte)(1 << (b & 7));
        UpdateIrq();
    }

    /// <summary>Gives the CPU the request of the highest priority among the latched, enabled interrupts.</summary>
    internal void UpdateIrq()
    {
        int best = 0, vector = 0;
        for (int irq = 3; irq < 0x20; irq++)
        {
            int b = IrqBit[irq];
            if (b < 0) continue;
            int mask = 1 << (b & 7);
            if ((_irqActive[b >> 3] & _io[0x23 + (b >> 3)] & mask) == 0) continue;
            int p = IrqPriority[irq];
            int level = (_io[0x20 + (p >> 3)] >> (p & 7)) & 3;
            if (level > best) { best = level; vector = irq; }
        }
        Cpu.IrqLevel = best;
        Cpu.IrqVector = vector;
    }
}
