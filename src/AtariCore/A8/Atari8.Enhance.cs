using NesCore;
using NesCore.Systems;

namespace AtariCore;

// Enhancements (NesCore.Systems.Enhancements) of the 400/800/XL/XE: extra 6502 time per frame only (AnticMachine.RunHeldTime).
// No sprite-limit option: the player/missile graphics are four players and four missiles that GTIA always draws, with no
// per-line limit to lift; games that show more objects multiplex them in software (moving the players down the screen, or
// alternating frames), which an emulator cannot undo without knowing each game. No colour option here: the palette is the
// GTIA's NTSC or PAL colours, as the Video standard setting picks.
public sealed partial class Atari8 : IEnhancedCore
{
    [NonState] Enhancements _enhancements;

    public EnhancementKinds Offered => EnhancementKinds.Overclock;

    public Enhancements Enhancements
    {
        get => _enhancements;
        set => _enhancements = value with { NoSpriteLimit = false, ColourCorrection = false };
    }

    [field: NonState] public bool OverclockBlocked { get; set; }

    /// <summary>The overclock's share this frame: none in hardcore mode or in the first 3 s after power-on (games time a loop
    /// between two frames at start-up, <see cref="NesCore.Systems.Enhancements.SettleFrames"/>).</summary>
    protected override int ExtraTimePercent =>
        _enhancements.Overclock > 0 && !OverclockBlocked && FrameCount >= NesCore.Systems.Enhancements.SettleFrames ? _enhancements.Overclock : 0;
}
