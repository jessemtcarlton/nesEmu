using NesCore;
using NesCore.Systems;

namespace GbCore;

// Enhancements (NesCore.Systems.Enhancements): the object limit (GbPpu.NoSpriteLimit), extra CPU time per frame and the Color's
// LCD colours (GbPpu.ColourCorrection).
//
// Overclock: in the HBlank of the picture's last line (line 143, mode 0, before VBlank and its interrupt) the CPU runs on for a
// share of a frame while time stands still for everything else: its M-cycles do not tick the PPU, the timer and DIV, the APU,
// the serial port, OAM / HDMA DMA or the cartridge's clock (Tick), so all of them see the same moment throughout. This is the
// "CPU-only double speed" of a DMG game at +100%. A game whose main loop overran the frame finishes its work before VBlank and
// slows down less. The hold ends early when the CPU halts or stops (it waits for an interrupt). Only while the LCD is on.
public sealed partial class GameBoy : IEnhancedCore
{
    [NonState] Enhancements _enhancements;
    /// <summary>M-cycles of the hold still to run without ticking the rest of the console (0 = time runs).</summary>
    [NonState] int _holdLeft;

    /// <summary>Extra CPU M-cycles given since power on (statistics; the tests read it).</summary>
    [NonState] public long OverclockCycles;

    public EnhancementKinds Offered => EnhancementKinds.NoSpriteLimit | EnhancementKinds.Overclock
        | (_cgbHardware ? EnhancementKinds.ColourCorrection : EnhancementKinds.None);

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

    /// <summary>After a load or a change: the object limit stays for games that rely on it (<see cref="SpriteLimitExceptions"/>).</summary>
    void ApplyEnhancements()
    {
        Ppu.NoSpriteLimit = _enhancements.NoSpriteLimit && !SpriteLimitExceptions.Keeps(RunningSystem, _romCrc);
        Ppu.ColourCorrection = _enhancements.ColourCorrection;
    }

    /// <summary>RunFrame with the overclock on: the same loop, with the hold once a frame at line 143's HBlank.</summary>
    void RunFrameWithExtraTime()
    {
        bool held = false;
        while (true)
        {
            Cpu.Step();
            if (Ppu.FrameReady) { _dotsSinceFrame = 0; break; }
            if (_dotsSinceFrame >= DotsPerFrame) { _dotsSinceFrame -= DotsPerFrame; break; }
            if (!held && Ppu.Line == GbPpu.Height - 1 && Ppu.Mode == 0 && Ppu.LcdOn)
            {
                held = true;
                RunExtraTime();
            }
        }
    }

    /// <summary>The held time (see the top of this file).</summary>
    void RunExtraTime()
    {
        int budget = (int)((long)DotsPerFrame / (_doubleSpeed ? 2 : 4) * _enhancements.Overclock / 100);
        _holdLeft = budget;
        // an OAM DMA needs time to pass: the game's wait loop in HRAM would end before the copy does and return into the blocked
        // bus (the sweep found games that crash that way), so the hold ends when one starts
        while (_holdLeft > 0 && !Cpu.Halted && !Cpu.Stopped && !Cpu.Locked && !OamDmaActive) Cpu.Step();
        OverclockCycles += budget - _holdLeft;
        _holdLeft = 0;
    }
}
