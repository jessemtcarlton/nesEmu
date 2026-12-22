using NesCore;
using NesCore.Systems;

namespace PceCore;

// Enhancements (NesCore.Systems.Enhancements): the sprite limit (Vdc.NoSpriteLimit) and extra HuC6280 time per frame.
//
// Overclock: at the end of the display's last line (before the VDC raises the vertical blank interrupt) the CPU runs on for a
// share of a frame while time stands still for everything else: its cycles are not counted, so the VDCs, the VCE, the timer, the
// PSG and the CD unit see the same moment throughout. A game whose main loop overran the frame finishes its work before the
// interrupt and slows down less. The HuC6280 has no halt, so a game that is done just waits out the held time. Only while the
// first VDC shows the background or sprites.
public sealed partial class Pce : IEnhancedCore
{
    [NonState] Enhancements _enhancements;

    /// <summary>Extra CPU cycles given since power on (statistics; the tests read it).</summary>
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
    void ApplyEnhancements()
    {
        bool on = _enhancements.NoSpriteLimit && !SpriteLimitExceptions.Keeps(ConsoleSystem, _romCrc);
        Vdc1.NoSpriteLimit = on;
        Vdc2.NoSpriteLimit = on;
    }

    /// <summary>The overclock's held time (see the top of this file), when the first VDC's display ends with this line.</summary>
    void RunExtraTime()
    {
        if (_enhancements.Overclock == 0 || OverclockBlocked || FrameCount < NesCore.Systems.Enhancements.SettleFrames || !Vdc1.LastDisplayLine || !Vdc1.Shows) return;
        // a frame in CPU cycles at the CPU's present speed (3 master clocks a cycle at 7.16 MHz, 12 at 1.79 MHz)
        long budget = (long)LineClocks * Vce.LinesPerFrame / (Cpu.HighSpeed ? 3 : 12) * _enhancements.Overclock / 100;
        while (budget > 0)
        {
            int cycles = Cpu.Step();
            budget -= cycles <= 0 ? 1 : cycles;
            OverclockCycles += cycles;
        }
    }
}
