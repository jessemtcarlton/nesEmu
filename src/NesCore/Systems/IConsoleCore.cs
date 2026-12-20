namespace NesCore.Systems;

/// <summary>
/// An emulated console as the system-neutral services see it: rewind, run-ahead, netplay rollback, movies, frame pacing, RAM
/// search and achievements work through this interface only, so a new system plugs into them by implementing it. Everything that
/// is one system's own (the NES's mappers, FDS, light gun, HD packs, debugger, Game Genie cheats) stays on that system's class;
/// services that need it check <c>core is Nes</c>.
///
/// Rules every core keeps:
/// <list type="bullet">
/// <item>Deterministic: the same state and the same <see cref="ApplyInput"/> frames give the same frames, audio and state,
/// on every machine (netplay and movies depend on it). Host settings that change emulation are part of the state or of the
/// session setup, never read from the host during a frame.</item>
/// <item>Not thread-safe: the host calls every member under its emulation lock, between frames unless stated.</item>
/// <item><see cref="SaveStateRaw"/> / <see cref="LoadStateRaw"/> are cheap enough to call every frame (rewind, rollback).</item>
/// </list>
/// </summary>
public interface IConsoleCore
{
    // ---------------------------------------------------------------- identity
    ConsoleSystem System { get; }
    /// <summary>A game is loaded (the other members may assume so unless stated).</summary>
    bool IsLoaded { get; }
    /// <summary>CRC32 identifying the loaded game; movies, full save states and netplay refuse a different one. 0 when none.</summary>
    uint ContentCrc { get; }

    // ---------------------------------------------------------------- timing
    /// <summary>Frames per second of the console as it is set up now (NES: 60.0988 NTSC, 50.007 PAL and Dendy; Game Boy 59.7275).
    /// Hosts pace at this rate (see <see cref="Pacing.HostRate"/>).</summary>
    double FrameRate { get; }
    /// <summary>The video standard / model shown to users ("NTSC", "PAL", "Dendy"; "" for handhelds with one model).</summary>
    string RegionName { get; }

    // ---------------------------------------------------------------- video
    /// <summary>Width and height of the picture of the last frame, in pixels. May change from one frame to the next (Super NES
    /// hi-res and overscan modes); hosts read them every frame.</summary>
    int FrameWidth { get; }
    int FrameHeight { get; }
    /// <summary>The picture of the last frame: 0xAARRGGBB pixels, rows of <see cref="FrameWidth"/>, at least
    /// FrameWidth x FrameHeight long. Not part of save states; the core overwrites it while running a frame.</summary>
    uint[] FrameBuffer { get; }

    // ---------------------------------------------------------------- audio
    /// <summary>Output sample rate the host wants (a host setting, kept across state loads).</summary>
    int SampleRate { get; set; }
    /// <summary>1 = mono samples, 2 = interleaved left/right pairs. The hosts play both as they come (<see cref="Audio.AudioFrames"/>).</summary>
    int AudioChannels { get; }
    /// <summary>Moves queued output samples (floats, about -1..1) into <paramref name="dest"/>; returns how many. May be called
    /// from the host's audio path while the core is not running a frame.</summary>
    int ReadSamples(float[] dest);
    /// <summary>Drops the queued samples (after a seek, a state load, a pause).</summary>
    void ClearAudio();

    // ---------------------------------------------------------------- input
    /// <summary>The ports and buttons of this system and how an <see cref="InputFrame"/> is laid out.</summary>
    InputLayout Input { get; }
    /// <summary>Applies one frame of input; call once before each <see cref="RunFrame"/>. A frame with the layout's reset or
    /// power flag resets / power-cycles the console first.</summary>
    void ApplyInput(in InputFrame frame);
    /// <summary>The live button mask of a port as the console sees it now (after turbo and the like). Rewind keeps it per frame to
    /// re-render a past frame exactly.</summary>
    uint GetPortButtons(int port);
    /// <summary>Sets a port's live buttons directly (rewind re-rendering), without anything else <see cref="ApplyInput"/> does.</summary>
    void SetPortButtons(int port, uint buttons);
    /// <summary>The last completed frame never read the controllers (a "lag frame" for TAS tools). False if the core can't tell.</summary>
    bool LagFrame { get; }

    // ---------------------------------------------------------------- running
    /// <summary>Emulates until the next frame is complete. False when an attached debugger stopped it part way (call again after
    /// resuming); cores without a debugger always return true.</summary>
    bool RunFrame();
    /// <summary>Soft reset (the reset button).</summary>
    void Reset();
    /// <summary>Power cycle: the console as just switched on, with the same game and battery RAM.</summary>
    void PowerOn();

    // ---------------------------------------------------------------- speculative frames (run-ahead, rollback)
    /// <summary>Run-ahead may be used now (false while a debugger is attached, where breakpoints would fire in speculation).</summary>
    bool CanRunAhead { get; }
    /// <summary>True between <see cref="BeginSpeculation"/> and <see cref="EndSpeculation"/>.</summary>
    bool Speculating { get; }
    /// <summary>Frames run from here are not shown as real ones: their audio is dropped at the source and script hooks are
    /// detached. Nests; every call is paired with <see cref="EndSpeculation"/>. See <see cref="RunAhead"/>.</summary>
    void BeginSpeculation();
    /// <summary>Ends the outermost <see cref="BeginSpeculation"/>: audio and hooks are as they were before it.</summary>
    void EndSpeculation();

    // ---------------------------------------------------------------- save states
    /// <summary>A complete, portable state of the running game (file format with header and checks; loads in later builds).</summary>
    byte[] SaveState();
    /// <summary>Restores a <see cref="SaveState"/> blob. Throws InvalidDataException when it does not fit; the game is then unchanged.</summary>
    void LoadState(byte[] data);
    /// <summary>Fast snapshot for this instance and build only (rewind, run-ahead, rollback), written into a reused stream. The
    /// picture (<see cref="FrameBuffer"/>) is not included.</summary>
    void SaveStateRaw(MemoryStream body);
    /// <summary>Restores a <see cref="SaveStateRaw"/> snapshot. <paramref name="keepAudio"/>: leave the queued samples alone.</summary>
    void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false);
    /// <summary>Hash of the emulated state that two machines on the same timeline agree on (netplay desync check): leave out what
    /// depends on host settings, such as audio filters at the host's sample rate.</summary>
    uint StateHash();

    // ---------------------------------------------------------------- battery
    /// <summary>The battery-backed RAM of the game itself (live, not a copy; the host saves it when it changes and copies a loaded
    /// .sav into it before power on), or null when the game has none.</summary>
    byte[]? BatteryRam { get; }

    // ---------------------------------------------------------------- memory
    /// <summary>The core's address spaces (Lua, RAM search, achievements). The list may be rebuilt when a game is loaded; don't
    /// keep it across loads.</summary>
    IReadOnlyList<MemorySpace> Memory { get; }
}
