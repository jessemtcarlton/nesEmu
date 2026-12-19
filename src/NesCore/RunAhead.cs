namespace NesCore;

/// <summary>
/// Speculative frames on the NES: run-ahead and rollback re-simulation (the system-neutral logic is
/// <see cref="Systems.RunAhead"/>). While speculating:
///  * speculative audio is dropped at the source (<see cref="Apu.DiscardOutput"/>, which also keeps them out of the audio viewer's tap);
///  * script bus/exec hooks (<see cref="Hooks"/>) are detached, so Lua callbacks only ever see real frames;
///  * <see cref="Speculating"/> is set, for anything else that must not observe them (HD pack audio).
/// Not used with a debugger attached (breakpoints would fire inside speculation; <see cref="CanRunAhead"/>). Cheats / RAM freezes
/// apply to every frame. The PPU <see cref="Ppu.FrameBuffer"/> and <see cref="Ppu.IndexBuffer"/> are not state, so they keep
/// the presented (speculative) picture after the restore.
/// </summary>
public sealed partial class Nes
{
    /// <summary>True while run-ahead speculative frames are being emulated.</summary>
    public bool Speculating => _speculating;
    [NonState] bool _speculating;
    [NonState] MemoryStream? _aheadState;
    /// <summary>Nesting depth of <see cref="BeginSpeculation"/>, and what the outermost one saved.</summary>
    [NonState] int _specDepth;
    [NonState] IBusHooks? _specHooks;
    [NonState] bool _specWas, _specDiscard;

    /// <summary>
    /// Runs one real frame and then <paramref name="ahead"/> (0-4 sensible) speculative frames with the currently applied
    /// input, leaves the last speculative picture in the frame buffer and restores the state right after the real frame.
    /// Audio samples queued in the APU are exactly the real frame's. Returns like <see cref="RunFrame"/>.
    /// </summary>
    public bool RunFrameAhead(int ahead) => Systems.RunAhead.RunFrame(this, ahead, _aheadState ??= new MemoryStream());

    /// <summary>
    /// Runs <paramref name="body"/> (rollback netplay re-simulating frames that were already shown) exactly like run-ahead
    /// speculation: its audio is dropped at the source, script hooks are detached and <see cref="Speculating"/> is set.
    /// Unlike run-ahead the state is NOT restored afterwards: the re-simulated timeline is the real one.
    /// </summary>
    public void RunSilently(Action body) => Systems.RunAhead.RunSilently(this, body);

    /// <summary>Starts speculative frames (see the class summary). Nests; pair every call with <see cref="EndSpeculation"/>.</summary>
    public void BeginSpeculation()
    {
        if (_specDepth++ > 0) return;
        _specHooks = _hooks; _specWas = _speculating; _specDiscard = Apu.DiscardOutput;
        _speculating = true;
        Apu.DiscardOutput = true;
        Hooks = null;
    }

    /// <summary>Ends the outermost <see cref="BeginSpeculation"/>: audio output, hooks and <see cref="Speculating"/> as before it.</summary>
    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0) return;
        Apu.DiscardOutput = _specDiscard;
        _speculating = _specWas;
        Hooks = _specHooks;
        _specHooks = null;
    }
}
