using NesCore;
using NesCore.Systems;

namespace MsxCore;

// Enhancements (NesCore.Systems.Enhancements): the sprite limit (IMsxVdp.NoSpriteLimit) and extra Z80 time per frame.
//
// Overclock: as the line after the picture is about to start (before the VDP raises the frame flag and the interrupt) the Z80
// runs on for a share of a frame while time stands still for everything else: after every instruction its cycle counter is put
// back, so the VDP (and its command engine), the PSG, the FM unit, the clock chip and the disk see the same moment throughout.
// The BIOS's and the disk's traps run as usual. The hold ends early when the Z80 halts (it waits for the interrupt). Only while
// the display is on: programs time the CPU against the frame flag with the display off.
public sealed partial class Msx : IEnhancedCore
{
    [NonState] Enhancements _enhancements;

    /// <summary>Extra Z80 cycles given since the machine was made (statistics; the tests read it).</summary>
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
    void ApplyEnhancements() => Vdp.NoSpriteLimit = _enhancements.NoSpriteLimit && !SpriteLimitExceptions.Keeps(System, _contentCrc);

    /// <summary>The overclock's held time before line <see cref="IMsxVdp.ActiveLines"/> (see the top of this file).</summary>
    void RunExtraTime()
    {
        if (_enhancements.Overclock == 0 || OverclockBlocked || Frames < NesCore.Systems.Enhancements.SettleFrames || !Vdp.DisplayOn) return;
        long budget = (long)CyclesPerLine * Vdp.TotalLines * _enhancements.Overclock / 100;
        long now = Cpu.Cycles;
        while (budget > 0 && !Cpu.Halted)
        {
            StepCpu();
            long used = Cpu.Cycles - now;
            budget -= used <= 0 ? 4 : used; // a trap that took no cycles still counts, so the hold always ends
            OverclockCycles += used;
            Cpu.Cycles = now;
        }
    }
}
