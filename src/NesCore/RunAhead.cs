namespace NesCore;

/// <summary>
/// Run-ahead (RetroArch-style input-lag reduction, single instance).
///
/// One host frame = one REAL frame (its audio is kept, its state is the timeline) followed by N SPECULATIVE frames run
/// with the same input from a raw snapshot; the frame buffer of the last speculative frame is what gets presented,
/// then the snapshot is restored. A game that reacts to input k frames late therefore shows the reaction up to N
/// frames earlier. Exactly like the real console the timeline never sees the speculative frames:
///  * the whole emulation state (RAM, SRAM/battery RAM, FDS disk + dirty flag, mapper, APU, frame counters...) rolls back;
///  * speculative audio is dropped at the source (<see cref="Apu.DiscardOutput"/>, which also keeps them out of the audio viewer's tap);
///  * script bus/exec hooks (<see cref="Hooks"/>) are detached, so Lua callbacks only ever see real frames;
///  * <see cref="Speculating"/> is set while they run, for anything else that must not observe them.
/// Not used with a debugger attached (breakpoints would fire inside speculation; <see cref="RunFrameAhead"/> falls
/// back to <see cref="RunFrame"/>). Hosts disable it during netplay. Cheats / RAM freezes apply to every frame.
/// The PPU <see cref="Ppu.FrameBuffer"/> and <see cref="Ppu.IndexBuffer"/> are not state, so they keep the presented
/// (speculative) picture after the restore.
/// </summary>
public sealed partial class Nes
{
    /// <summary>True while run-ahead speculative frames are being emulated.</summary>
    public bool Speculating => _speculating;
    [NonState] bool _speculating;
    [NonState] MemoryStream? _aheadState;

    /// <summary>
    /// Runs one real frame and then <paramref name="ahead"/> (0-4 sensible) speculative frames with the currently applied
    /// input, leaves the last speculative picture in the frame buffer and restores the state right after the real frame.
    /// Audio samples queued in the APU are exactly the real frame's. Returns like <see cref="RunFrame"/>.
    /// </summary>
    public bool RunFrameAhead(int ahead)
    {
        if (ahead <= 0 || _dbg != null || Cart == null) return RunFrame();
        if (!RunFrame()) return false;
        var ms = _aheadState ??= new MemoryStream();
        SaveStateRaw(ms);
        var hooks = _hooks;
        _speculating = true;
        Apu.DiscardOutput = true;
        Hooks = null;
        try
        {
            for (int i = 0; i < ahead; i++) RunFrame();
        }
        finally
        {
            LoadStateRaw(new ReadOnlyMemory<byte>(ms.GetBuffer(), 0, (int)ms.Length), keepAudio: true);
            Apu.DiscardOutput = false;
            _speculating = false;
            Hooks = hooks;
        }
        return true;
    }

    /// <summary>
    /// Runs <paramref name="body"/> (rollback netplay re-simulating frames that were already shown) exactly like run-ahead
    /// speculation: its audio is dropped at the source, script hooks are detached and <see cref="Speculating"/> is set.
    /// Unlike run-ahead the state is NOT restored afterwards: the re-simulated timeline is the real one.
    /// </summary>
    public void RunSilently(Action body)
    {
        var hooks = _hooks;
        bool spec = _speculating, discard = Apu.DiscardOutput;
        _speculating = true;
        Apu.DiscardOutput = true;
        Hooks = null;
        try { body(); }
        finally { Apu.DiscardOutput = discard; _speculating = spec; Hooks = hooks; }
    }
}
