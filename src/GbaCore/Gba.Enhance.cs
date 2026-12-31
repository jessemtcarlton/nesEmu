using NesCore;
using NesCore.Systems;

namespace GbaCore;

// Enhancements (NesCore.Systems.Enhancements): the OBJ time limit of a line (GbaPpu.NoSpriteLimit), extra ARM7 time per frame and
// the LCD's colours (GbaPpu.ColourCorrection) and high-resolution rotation (GbaPpu.HiRes.cs); the last two change the picture only.
//
// Overclock: in the HBlank of the picture's last line (line 159, before VBlank and its interrupt and DMA) the CPU runs on for a
// share of a frame while time stands still for everything else: after every instruction (or DMA transfer) the cycle counter is
// put back, so the PPU's lines, the timers, the sound, the serial port and the scheduled events see the same moment throughout.
// A game whose main loop overran the frame finishes its work before VBlank and slows down less. The hold ends early when the CPU
// halts (most games wait for VBlank in the BIOS's IntrWait / Halt). Only while the display is not force-blanked.
public sealed partial class Gba : IEnhancedCore, IHiResPictureCore
{
    [NonState] Enhancements _enhancements;
    /// <summary>Line 159's HBlank began with the overclock on: hold after this step.</summary>
    [NonState] bool _holdArmed;

    /// <summary>Extra CPU cycles given since power on (statistics; the tests read it).</summary>
    [NonState] public long OverclockCycles;

    public EnhancementKinds Offered => EnhancementKinds.NoSpriteLimit | EnhancementKinds.Overclock | EnhancementKinds.ColourCorrection | EnhancementKinds.HiResAffine;

    /// <inheritdoc/>
    public uint[]? HiResFrame => Ppu.HiResFrame;
    /// <inheritdoc/>
    public int HiResWidth => ScreenWidth * Ppu.HiResFrameScale;
    /// <inheritdoc/>
    public int HiResHeight => ScreenHeight * Ppu.HiResFrameScale;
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

    /// <summary>After a load or a change: the OBJ limit stays for games that rely on it (<see cref="SpriteLimitExceptions"/>).</summary>
    void ApplyEnhancements()
    {
        Ppu.NoSpriteLimit = _enhancements.NoSpriteLimit && !SpriteLimitExceptions.Keeps(ConsoleSystem.GameBoyAdvance, _romCrc);
        Ppu.ColourCorrection = _enhancements.ColourCorrection;
        Ppu.HiResScale = NesCore.Systems.Enhancements.ClampHiRes(_enhancements.HiResAffine);
    }

    [field: NonState] public bool OverclockBlocked { get; set; }

    /// <summary>Called by the PPU as line 159's HBlank starts: arm the hold (see the top of this file).</summary>
    internal void ArmExtraTime()
    {
        if (_enhancements.Overclock > 0 && !OverclockBlocked && !Ppu.ForcedBlank && FrameCount >= NesCore.Systems.Enhancements.SettleFrames) _holdArmed = true;
    }

    /// <summary>The held time, between two steps.</summary>
    void RunExtraTime()
    {
        _holdArmed = false;
        long budget = (long)CyclesPerFrame * _enhancements.Overclock / 100;
        long now = _now;
        while (budget > 0 && !Cpu.Halted)
        {
            if (_dmaPending != 0) RunPendingDma();
            else
            {
                StepHook?.Invoke();
                Cpu.Step();
            }
            long used = _now - now;
            budget -= used <= 0 ? 1 : used;
            OverclockCycles += used;
            _now = now;
        }
    }
}
