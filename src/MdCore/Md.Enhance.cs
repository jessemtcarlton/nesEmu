using NesCore;
using NesCore.Systems;

namespace MdCore;

// Enhancements (NesCore.Systems.Enhancements): the sprite limit (MdVdp.NoSpriteLimit) and extra 68000 time per frame.
//
// Overclock: as the first line after the picture starts (before the vertical interrupt, which comes at that line's active
// start) the main 68000 runs on for a share of a frame while time stands still for everything else: after every instruction its
// cycle counter is put back, so the VDP (its counters, FIFO and DMA), the Z80, the sound chips, the 32X's SH-2s and the Sega
// CD's sub CPU see the same moment throughout. A game whose main loop overran the frame finishes its work before the interrupt
// and slows down less. The hold ends early when the 68000 stops (STOP: it waits for the interrupt), halts, or starts a DMA from
// its bus (the transfer needs time to pass). Only while the display is on. Not with the 32X or the Sega CD: there the work is the
// SH-2s' and the sub CPU's, which do not run in held time, and the sweep showed no gain (more lag frames, not fewer).
public sealed partial class Md : IEnhancedCore
{
    [NonState] Enhancements _enhancements;

    /// <summary>Extra 68000 cycles given since power on (statistics; the tests read it).</summary>
    [NonState] public long OverclockCycles;

    public EnhancementKinds Offered => Mars == null && Mcd == null ? EnhancementKinds.NoSpriteLimit | EnhancementKinds.Overclock : EnhancementKinds.NoSpriteLimit;

    public Enhancements Enhancements
    {
        get => _enhancements;
        set
        {
            if (value == _enhancements) return;
            _enhancements = value;
            ApplyEnhancements();
        }
    }

    [field: NonState] public bool OverclockBlocked { get; set; }

    /// <summary>After a load or a change: the sprite limit stays for games that rely on it (<see cref="SpriteLimitExceptions"/>).</summary>
    void ApplyEnhancements() => Vdp.NoSpriteLimit = _enhancements.NoSpriteLimit && !SpriteLimitExceptions.Keeps(((IConsoleCore)this).System, _romCrc);

    /// <summary>A 68000 frame: 7 master clocks a cycle.</summary>
    long CpuCyclesPerFrame => (long)MdVdp.LineClocks * Vdp.TotalLines / 7;

    /// <summary>The overclock's held time (see the top of this file).</summary>
    void RunExtraTime()
    {
        if (_enhancements.Overclock == 0 || OverclockBlocked || FrameCount < NesCore.Systems.Enhancements.SettleFrames || !Vdp.DisplayOn || Mars != null || Mcd != null) return;
        long budget = CpuCyclesPerFrame * _enhancements.Overclock / 100;
        var cpu = Cpu;
        long now = cpu.Cycles;
        while (budget > 0)
        {
            if (Vdp.CpuBlocked || cpu.Halted || cpu.Stopped) break;
            StepHook?.Invoke();
            cpu.Step();
            long used = cpu.Cycles - now;
            budget -= used <= 0 ? 4 : used;
            OverclockCycles += used;
            cpu.Cycles = now;
            _cpuPenalty = 0; // the Z80 takes no bus cycles from the 68000 in held time
        }
    }
}
