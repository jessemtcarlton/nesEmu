namespace NesCore;

// "Reduce slowdown": extra CPU time per frame while the picture is held, for games whose logic overruns a frame.
//
// A game slows down on a real NES when its main loop has not finished a frame's work by the next vblank NMI: the NMI handler
// sees the work unfinished, skips the controller read and the frame is shown again (a lag frame, Nes.Lag.cs). With this option
// the console stops the clock for everything except the CPU for a while each frame, so the CPU gets more cycles between two
// NMIs and the frame's work finishes in time. The player still sees 60 (50) frames a second, and no pixel changes.
//
// Where: at the first instruction boundary on the post-render line (240; on Dendy anywhere in 240..290), i.e. after the
// frame's last visible line and before vblank starts. Nothing is being drawn there and no raster effect is due, the vblank
// flag and NMI are still ahead and sprite-0 hit / overflow keep the values the frame gave them. Not at the end of vblank: a
// game that waits there for sprite-0 hit to clear (SMB-style status bars) would spend all the extra time in that wait loop,
// and Gradius, given time there, starts waiting for a sprite-0 hit in a frame that has none and never reads the pads again.
//
// During the held cycles ("extra lines"):
//  * the CPU runs normally (bus accesses, RAM, cartridge PRG/RAM, PPU/APU register reads and writes, OAM DMA, interrupts);
//  * the PPU does not advance: its clock is moved along with the master clock (Nes.RunPpu then finds nothing to do), so the
//    CPU/PPU phase is unchanged afterwards and the PPU resumes exactly where it stopped. No frame, scanline or A12 edge happens;
//  * the APU does not advance (Apu.Step is skipped): no samples are produced, so the audio's length, pitch and tempo are
//    unchanged, and the frame counter / DMC timers and their IRQs keep their place relative to the picture. A DMC DMA already
//    requested still completes (it only fetches a byte), and no new one is requested;
//  * the mapper is not clocked (Mapper.CpuCycle is skipped): CPU-cycle IRQ counters (VRC, FME-7, MMC5, Namco 163...) and
//    expansion audio stay locked to the picture like the PPU-driven ones. Games set those counters for raster splits, so
//    from the screen's point of view nothing moved. Writes to mapper registers still take effect;
//  * the controller strobe (OUT0) still follows $4016 writes, so a game that reads the pads in the extra time reads them right.
// The held cycle count is even, so the APU's get/put phase (which follows CycleCount parity) is the same afterwards.
//
// Only while drawing: no extra time in a frame whose picture is off (PPUMASK shows neither background nor sprites). Games
// load and decompress with the picture off, and at power on many of them time the CPU against the vblank flag to tell NTSC,
// PAL and Dendy consoles apart (counting loop passes from one vblank to the next) or calibrate delays; extra time there
// makes them think they run on another console (Double Dragon II, River City Ransom and Battletoads & Double Dragon then
// never start). Slowdown only happens while a game draws anyway.
//
// What it can still break: a game only ever sees the extra time as a faster CPU while it draws. A game that measures its own
// speed while drawing, or whose main loop and NMI handler share work without a handshake that holds at any CPU speed, could
// behave differently; none of the games tested does (slowdowntest). Off is always the real console.
//
// Determinism: the adaptive level and the remaining held cycles are part of save states (rewind and run-ahead's rollback
// restore them, so run-ahead's speculative frames see the same extra time as the real ones). Hosts set ReduceSlowdownBlocked
// for netplay, movies, the TAS editor, RetroAchievements hardcore and the NSF player; it is also off with a debugger attached.
public sealed partial class Nes
{
    /// <summary>The "Reduce slowdown" setting (host setting, not part of save states). Off is the real console.</summary>
    [NonState] public SlowdownReduction ReduceSlowdown;
    /// <summary>Set by the host while determinism matters (netplay, movies, TAS editor, hardcore achievements, NSF player):
    /// no extra time is given and the adaptive level is not changed.</summary>
    [NonState] public bool ReduceSlowdownBlocked;
    /// <summary>Extra CPU cycles given since power on / the last <see cref="ResetExtraTimeStats"/> (statistics).</summary>
    [NonState] public long ExtraCyclesGiven;

    /// <summary>Adaptive level in eighths of a frame (0-<see cref="MaxExtraLevel"/>). Part of save states.</summary>
    int _extraTimeLevel;
    /// <summary>Frames without lag since the last lag frame (capped at <see cref="CalmFrames"/>). Part of save states.</summary>
    int _extraTimeCalm;
    /// <summary>Frames spent at the top level in the current window, and the lag frames among them. Part of save states.</summary>
    int _extraTimeTopFrames, _extraTimeTopLag;
    /// <summary>Frames before Adaptive tries again after giving up on a game (see <see cref="AdaptExtraTime"/>). Part of save states.</summary>
    int _extraTimeBackoff;
    /// <summary>CPU cycles of the current hold still to run (counted down in <see cref="HeldCycle"/>). Part of save states.</summary>
    int _holdCycles;

    /// <summary>Most extra time: one whole frame (the CPU gets twice its time).</summary>
    const int MaxExtraLevel = 8;
    /// <summary>Frames without lag before the adaptive level drops one step (two seconds).</summary>
    const int CalmFrames = 120;
    /// <summary>Two lag frames this close together are slowdown (a game at half speed lags every other frame).</summary>
    const int LagWindow = 8;
    /// <summary>Frames between further steps down once the game runs without lag.</summary>
    const int StepDownFrames = 60;
    /// <summary>The "is it helping" window at the top level, the lag frames in it that mean it is not, and how long to wait
    /// before trying again.</summary>
    const int TopWindow = 240, TopWindowMaxLag = 60, BackoffFrames = 1800;
    /// <summary>More than any hold can last (a whole Dendy frame is 35464 CPU cycles); bounds a loaded state's value.</summary>
    const int MaxHoldCycles = 40000;

    /// <summary>True when this frame may get extra CPU time.</summary>
    bool ExtraTimeActive => ReduceSlowdown != SlowdownReduction.Off && !ReduceSlowdownBlocked && _dbg == null;

    /// <summary>Extra time the next frame gets, in eighths of a frame (0 when off or blocked).</summary>
    public int ExtraTimeLevel => !ExtraTimeActive ? 0 : ReduceSlowdown switch
    {
        SlowdownReduction.Adaptive => Math.Clamp(_extraTimeLevel, 0, MaxExtraLevel),
        SlowdownReduction.Fixed25 => 2,
        SlowdownReduction.Fixed50 => 4,
        _ => MaxExtraLevel,
    };

    public void ResetExtraTimeStats() => ExtraCyclesGiven = 0;

    /// <summary>
    /// Hosts call this once per pass of the emulation loop, before any frame of that pass runs (TAS editor seeks included):
    /// no extra time while determinism matters. Movie start and netplay sessions also block it themselves (MovieSession,
    /// NetplaySession), so a frame run before the host's next pass is covered too.
    /// </summary>
    public void BlockExtraTimeFor(bool netplay, MovieSession movies, bool tasEditor, bool hardcore, bool nsfPlayer)
    {
        ArgumentNullException.ThrowIfNull(movies);
        ReduceSlowdownBlocked = netplay || movies.Active || tasEditor || hardcore || nsfPlayer;
    }

    /// <summary>Power on: real timing until the game lags again.</summary>
    void ResetExtraTime()
    {
        _extraTimeLevel = 0; _extraTimeCalm = CalmFrames; _holdCycles = 0;
        _extraTimeTopFrames = _extraTimeTopLag = _extraTimeBackoff = 0;
    }

    bool ExtraTimeStateIsConsistent() => (uint)_holdCycles <= MaxHoldCycles && (uint)_extraTimeLevel <= MaxExtraLevel;

    /// <summary>
    /// Called by RunFrameCore before its loop when the option is on: runs the frame up to the hold point (first instruction
    /// boundary on the post-render line) and arms the hold. The rest of the frame (the held cycles, then the run up to vblank)
    /// is RunFrameCore's normal loop. A frame whose post-render line went by inside one long OAM DMA gets no hold.
    /// </summary>
    void RunToExtraTime(long frame, bool[]? exec)
    {
        int level = ExtraTimeLevel;
        if (level == 0) return;
        while (Ppu.FrameCount == frame && (Ppu.Scanline < 240 || Ppu.Scanline >= Ppu.VblankLine))
        {
            if (exec != null)
            {
                ushort pc = Cpu.PC;
                if (exec[pc]) _hooks!.OnExec(pc);
            }
            Cpu.Step();
        }
        if (Ppu.FrameCount != frame || (Ppu.Mask & 0x18) == 0) return; // nothing drawn: see "Only while drawing" above
        int lines = level * (Region == Region.Ntsc ? 262 : 312) / MaxExtraLevel;
        int cycles = lines * 341 * _ppuDiv / (_readHead + _readTail);
        _holdCycles = cycles & ~1; // even: keeps the APU get/put phase
        ExtraCyclesGiven += _holdCycles;
    }

    /// <summary>
    /// StartCycle of a held cycle (after the master clock and CycleCount moved): the PPU clock moves by the whole cycle, so
    /// neither this cycle's RunPpu calls nor the next ones step the PPU, and the APU and mapper are not clocked.
    /// </summary>
    void HeldCycle()
    {
        _holdCycles--;
        _ppuClock += _readHead + _readTail;
        UpdateStrobePin();
    }

    /// <summary>
    /// After every completed frame (Nes.Lag.cs). Only slowdown counts: a lag frame with the picture on (PPUMASK shows the
    /// background or sprites) within <see cref="LagWindow"/> frames of the previous one raises the level one step. Lag frames
    /// with rendering off are a game loading or between screens (on purpose, and nothing to see), and a single lag frame is
    /// usually a level or screen change; neither raises it, which also keeps games that only lag while loading at the real
    /// console's timing. The level falls one step after <see cref="CalmFrames"/> frames without lag, then every
    /// <see cref="StepDownFrames"/>.
    /// Some games lag on purpose: they run their logic and read the pads every other frame. Extra time can't change that,
    /// and it would sit at the top level for nothing (twice the CPU time; on a phone, battery). So when a game still lags in
    /// a quarter or more of <see cref="TopWindow"/> frames at the top level, Adaptive gives up on it, back to the real
    /// timing, for <see cref="BackoffFrames"/> frames (30 seconds), then tries again.
    /// </summary>
    void AdaptExtraTime()
    {
        if (ReduceSlowdown != SlowdownReduction.Adaptive || !ExtraTimeActive) return;
        if (_extraTimeBackoff > 0) { _extraTimeBackoff--; return; }
        bool slowLag = LagFrame && (Ppu.Mask & 0x18) != 0;
        if (_extraTimeLevel < MaxExtraLevel) _extraTimeTopFrames = _extraTimeTopLag = 0;
        else
        {
            _extraTimeTopFrames++;
            if (slowLag) _extraTimeTopLag++;
            if (_extraTimeTopFrames >= TopWindow)
            {
                bool helpless = _extraTimeTopLag >= TopWindowMaxLag;
                _extraTimeTopFrames = _extraTimeTopLag = 0;
                if (helpless)
                {
                    _extraTimeLevel = 0;
                    _extraTimeCalm = CalmFrames;
                    _extraTimeBackoff = BackoffFrames;
                    return;
                }
            }
        }
        if (slowLag)
        {
            bool burst = _extraTimeCalm < LagWindow;
            _extraTimeCalm = 0;
            if (burst && _extraTimeLevel < MaxExtraLevel) _extraTimeLevel++;
            return;
        }
        if (_extraTimeCalm < CalmFrames) _extraTimeCalm++;
        if (_extraTimeCalm >= CalmFrames && _extraTimeLevel > 0)
        {
            _extraTimeLevel--;
            _extraTimeCalm = CalmFrames - StepDownFrames;
        }
    }
}
