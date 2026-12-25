namespace SnesCore;

// The Super FX's schedule against the 65C816 (SnesSuperFx.Bus.cs): the chip is caught up to the master clock after every CPU
// instruction (and DMA), before the Super NES touches its register window, or its ROM or RAM while it runs, and at every
// scanline. A STOP therefore reaches the CPU's IRQ line before the CPU's next instruction, as on the console: catching up only
// when the CPU polls SFR would raise the IRQ inside a 16-bit read of SFR, whose high byte clears it again before the CPU could
// take it (Vortex waits for that IRQ). Its own clock is the master clock at 21.4 MHz (CLSR bit 0) and half of it at 10.7 MHz.
public sealed partial class Snes
{
    /// <summary>The cartridge's Super FX (the same object as <see cref="Coprocessor"/>), or null; set by <see cref="Load"/>.</summary>
    [NesCore.NonState] SnesSuperFx? _superFx;

    /// <summary>The cartridge's Super FX, or null.</summary>
    public SnesSuperFx? SuperFx => _superFx;

    /// <summary>Runs the Super FX up to the current master clock and updates the IRQ line from its STOP.</summary>
    internal void CatchUpSuperFx()
    {
        var g = _superFx;
        if (g is null) return;
        g.RunTo(_clock);
        Cpu.IrqLine = _irqFlag || (g.IrqRaised && !g.IrqMasked);
    }

    /// <summary>The Super FX's IRQ flag or mask changed (a read of SFR, a write of CFGR): the CPU's IRQ line is the H/V timer's
    /// flag or the chip's.</summary>
    internal void SuperFxIrqChanged()
    {
        if (_superFx is { } g) Cpu.IrqLine = _irqFlag || (g.IrqRaised && !g.IrqMasked);
    }
}
