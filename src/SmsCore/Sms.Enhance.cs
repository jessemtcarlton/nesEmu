using NesCore;
using NesCore.Systems;

namespace SmsCore;

// Enhancements (NesCore.Systems.Enhancements): the sprite limit (SmsVdp.NoSpriteLimit) and extra Z80 time per frame.
//
// Overclock: when a frame's picture is complete (RunFrame stops as the bottom border starts, before the frame interrupt) the Z80
// runs on for a share of a frame while time stands still for everything else: after every instruction its cycle counter is put
// back, so the VDP's line, counters and flags, the PSG and the FM unit see the same moment throughout. A game whose main loop
// overran the frame finishes its work before the frame interrupt comes, and slows down less. The hold ends early when the Z80
// halts (it waits for an interrupt: the frame's work is done). Only while the display is on: games time the CPU against the
// frame flag with the display off at power on.
public sealed partial class Sms : IEnhancedCore
{
    [NonState] Enhancements _enhancements;

    /// <summary>Extra Z80 cycles given since power on (statistics; the tests read it).</summary>
    [NonState] public long OverclockCycles;

    public EnhancementKinds Offered => EnhancementKinds.NoSpriteLimit | EnhancementKinds.Overclock;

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
    void ApplyEnhancements() => Vdp.NoSpriteLimit = _enhancements.NoSpriteLimit && !SpriteLimitExceptions.Keeps(ConsoleSystem, _romCrc);

    /// <summary>The overclock's held time at the end of a frame (see the top of this file).</summary>
    void RunExtraTime()
    {
        if (_enhancements.Overclock == 0 || OverclockBlocked || FrameCount < NesCore.Systems.Enhancements.SettleFrames || !Vdp.DisplayOn) return;
        long budget = (long)CyclesPerLine * Vdp.TotalLines * _enhancements.Overclock / 100;
        long now = Cpu.Cycles;
        while (budget > 0 && !Cpu.Halted)
        {
            StepHook?.Invoke();
            Cpu.Step();
            long used = Cpu.Cycles - now;
            budget -= used;
            OverclockCycles += used;
            Cpu.Cycles = now;
        }
    }
}
