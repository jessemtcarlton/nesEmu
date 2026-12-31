using NesCore;
using NesCore.Systems;

namespace SnesCore;

// Enhancements (NesCore.Systems.Enhancements): the sprite limits (SnesPpu.NoSpriteLimit), extra 65816 time per frame and
// high-resolution Mode 7 (SnesPpu.HiRes.cs, picture only).
//
// Overclock: after the last visible line's HDMA (in its HBlank, before vertical blank and its NMI) the CPU runs on for a share of
// a frame while time stands still for everything else: its cycles do not advance the master clock (Tick), so the PPU's counters,
// HDMA, the IRQ timer, auto joypad, the SPC700 and DSP and the cartridge's chips see the same moment throughout. A game whose main
// loop overran the frame finishes its work before the NMI and slows down less. The hold ends early when the CPU waits (WAI) or
// stops (STP). Only while the picture is not force-blanked. Games whose slowdown is in the coprocessor (SA-1, Super FX) gain
// little: the chip runs on the master clock, which the hold stands still, so it gets no extra time.
public sealed partial class Snes : IEnhancedCore, IHiResPictureCore
{
    [NonState] Enhancements _enhancements;
    /// <summary>Master clocks of the hold still to run without ticking the rest of the console (0 = time runs).</summary>
    [NonState] int _holdLeft;
    /// <summary>The last visible line's HDMA ran with the overclock on: hold after this instruction.</summary>
    [NonState] bool _holdArmed;

    /// <summary>Extra master clocks of CPU time given since power on (statistics; the tests read it).</summary>
    [NonState] public long OverclockClocks;

    public EnhancementKinds Offered => EnhancementKinds.NoSpriteLimit | EnhancementKinds.Overclock | EnhancementKinds.HiResAffine | EnhancementKinds.SmoothPerspective;

    /// <inheritdoc/>
    public uint[]? HiResFrame => Ppu.HiResFrame;
    /// <inheritdoc/>
    public int HiResWidth => Ppu.HiResWidth;
    /// <inheritdoc/>
    public int HiResHeight => Ppu.HiResHeight;
    /// <inheritdoc/>
    public int HiResScale => Ppu.HiResFrameScale;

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

    /// <summary>After a load or a change: the sprite limits stay for games that rely on them (<see cref="SpriteLimitExceptions"/>).</summary>
    void ApplyEnhancements()
    {
        Ppu.NoSpriteLimit = _enhancements.NoSpriteLimit && !SpriteLimitExceptions.Keeps(ConsoleSystem.SuperNes, _romCrc);
        Ppu.HiResScale = NesCore.Systems.Enhancements.ClampHiRes(_enhancements.HiResAffine);
        Ppu.SmoothPerspective = _enhancements.SmoothPerspective;
    }

    /// <summary>At the last visible line's HDMA: arm the hold (see the top of this file).</summary>
    void ArmExtraTime()
    {
        if (_enhancements.Overclock > 0 && !OverclockBlocked && (Ppu.Inidisp & 0x80) == 0 && FrameCount >= NesCore.Systems.Enhancements.SettleFrames) _holdArmed = true;
    }

    /// <summary>The held time, between two instructions.</summary>
    void RunExtraTime()
    {
        _holdArmed = false;
        int budget = (int)((long)1364 * TotalLines * _enhancements.Overclock / 100);
        _holdLeft = budget;
        while (_holdLeft > 0 && !Cpu.Waiting && !Cpu.Stopped)
        {
            StepHook?.Invoke();
            Cpu.Step();
            if (_mdmaPending != 0) RunGpDma();
        }
        OverclockClocks += budget - Math.Max(0, _holdLeft);
        _holdLeft = 0;
    }
}
