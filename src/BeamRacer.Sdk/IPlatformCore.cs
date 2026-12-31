namespace BeamRacer.Sdk;

/// <summary>
/// A platform's emulator. The app owns it and drives it from its emulation thread, one call at a time (never two at once, never
/// from two threads together): load a game, then per frame <see cref="SetInput"/>, <see cref="RunFrame"/>, read the picture and
/// the sound. Rewind, run-ahead, netplay rollback, movies, RAM search, cheats-by-address and achievements are the app's and
/// work through this interface alone.
/// <para><b>Determinism.</b> The same state and the same input frames must give the same pictures, sound and states, on every
/// machine and every run: no clocks, no random numbers that are not part of the state, no threads whose timing shows in the
/// result, no reading of settings or files during a frame. Everything that changes emulation and is chosen at load time (a
/// region, a model, a setting) must be saved in the state, because netplay and movies start from a state.</para>
/// <para><b>Errors.</b> A call that throws stops the game: the app shows the message and returns to an empty screen; it never
/// calls the core again for that game. Throw <see cref="PlatformContentException"/> from <see cref="Load"/> for a game the core
/// cannot run, and <see cref="InvalidDataException"/> from <see cref="LoadState"/> for a state that does not fit (before changing
/// anything).</para>
/// </summary>
public interface IPlatformCore : IDisposable
{
    // ---------------------------------------------------------------- content

    /// <summary>Loads a game and powers the console on. Replaces any game loaded before. Throw
    /// <see cref="PlatformContentException"/> (with a message for the user) when the game cannot run; the app's running game is
    /// then untouched, since the app only switches to this core after Load returns.</summary>
    void Load(LoadRequest request);

    // ---------------------------------------------------------------- timing

    /// <summary>Frames per second as set up now (it may depend on the loaded game's region). The app paces at this rate.</summary>
    double FrameRate { get; }

    /// <summary>The video standard or model shown to users ("NTSC", "PAL"; "" for a platform with one model).</summary>
    string RegionName { get; }

    // ---------------------------------------------------------------- video

    /// <summary>Width of the last frame's picture in pixels (see <see cref="DisplayInfo"/> for the sizes the app shows).</summary>
    int VideoWidth { get; }

    /// <summary>Height of the last frame's picture in pixels.</summary>
    int VideoHeight { get; }

    /// <summary>The last frame's picture: 0xAARRGGBB pixels (alpha ignored), rows of <see cref="VideoWidth"/>, at least
    /// VideoWidth x VideoHeight long. The app copies it after each <see cref="RunFrame"/>; it is not part of states.</summary>
    uint[] VideoBuffer { get; }

    // ---------------------------------------------------------------- audio

    /// <summary>The rate of the samples <see cref="ReadAudio"/> gives, in Hz (8000 to 192000). The app resamples to its output
    /// rate when they differ; a core that can make sound at any rate may follow <see cref="LoadRequest.HostSampleRate"/>.</summary>
    int AudioSampleRate { get; }

    /// <summary>1 (mono) or 2 (stereo: left/right pairs, interleaved).</summary>
    int AudioChannels { get; }

    /// <summary>Moves the samples made since the last call into <paramref name="dest"/> (floats about -1..1, interleaved for
    /// stereo) and returns how many floats were written: a whole number of sample frames, at most dest.Length. Samples that do
    /// not fit stay queued for the next call. Called once or more after every frame.</summary>
    int ReadAudio(Span<float> dest);

    // ---------------------------------------------------------------- input

    /// <summary>The input of the next frame: <see cref="InputLayoutSpec.FrameSize"/> bytes laid out as the platform's
    /// <see cref="PlatformInfo.Input"/> says. Called once before each <see cref="RunFrame"/>. The app handles the reset and power
    /// flags itself (it calls <see cref="Reset"/> / <see cref="PowerOn"/> first).</summary>
    void SetInput(ReadOnlySpan<byte> frame);

    /// <summary>The last frame never read the controllers (a "lag frame" for movie tools); false if the core can't tell.</summary>
    bool LagFrame { get; }

    // ---------------------------------------------------------------- running

    /// <summary>Emulates until the next frame's picture is complete.</summary>
    void RunFrame();

    /// <summary>The reset button.</summary>
    void Reset();

    /// <summary>A power cycle: the console as just switched on with the same game, BIOS and battery RAM. Must give the same state
    /// on every machine (no leftover values from before).</summary>
    void PowerOn();

    // ---------------------------------------------------------------- save states

    /// <summary>The version of the layout <see cref="SaveState"/> writes. Increase it when the layout changes; keep reading the
    /// versions that came before if you can (<see cref="LoadState"/> is given the version of the data).</summary>
    int StateVersion { get; }

    /// <summary>Writes the complete emulated state (not the picture, not queued sound) to <paramref name="output"/>. Called every
    /// frame for rewind and several times a frame for run-ahead and rollback, so it must be fast (no compression; the app
    /// compresses files) and allocate little. Two cores in the same state must write the same bytes: the app hashes them to
    /// find netplay desyncs.</summary>
    void SaveState(Stream output);

    /// <summary>Restores a state written by <see cref="SaveState"/> with layout <paramref name="version"/>. The data may come from
    /// a file or a netplay peer: check every length and value before using it, and throw <see cref="InvalidDataException"/>
    /// without changing anything when it does not fit. The app has already checked that the state is for this platform and
    /// this game.</summary>
    void LoadState(ReadOnlySpan<byte> data, int version);

    // ---------------------------------------------------------------- battery saves

    /// <summary>The game's battery-backed memory, live (the app saves it when it changes and when the game closes), or null when
    /// the loaded game has none.</summary>
    byte[]? SaveRam { get; }

    /// <summary>The save file's bytes (default: a copy of <see cref="SaveRam"/>). Override when the file holds more than the RAM
    /// (a real-time clock).</summary>
    byte[]? ExportSave() => SaveRam is { } ram ? (byte[])ram.Clone() : null;

    /// <summary>Loads a save file, before the game starts (default: copied into <see cref="SaveRam"/>). The bytes come from a file:
    /// check the size (<see cref="SaveInfo.ValidSizes"/> is checked by the app first).</summary>
    void ImportSave(ReadOnlySpan<byte> data)
    {
        if (SaveRam is { } ram) data[..Math.Min(data.Length, ram.Length)].CopyTo(ram);
    }

    // ---------------------------------------------------------------- memory

    /// <summary>The core's address spaces for RAM search, the memory viewer, cheats by address and achievements. Read again
    /// after each <see cref="Load"/>.</summary>
    IReadOnlyList<MemoryRegion> Memory { get; }

    // ---------------------------------------------------------------- devices (SDK 1.1)

    /// <summary>The choice for each of the layout's <see cref="InputLayoutSpec.Plugs"/> the loaded game needs (-1: no opinion), or
    /// null (default). Read after <see cref="Load"/>; the app plugs them in when the user lets the game choose its devices.</summary>
    IReadOnlyList<int>? SuggestedPlugs() => null;

    // ---------------------------------------------------------------- optional

    /// <summary>The app is about to run frames whose picture and sound are not used (run-ahead, and rollback re-running frames
    /// that then count): a core may skip work that only makes output, but the state must change exactly as in a normal frame
    /// (a sound generator's phase, a filter's memory that is in the state). The app drops their sound itself. Default:
    /// nothing.</summary>
    void BeginSpeculation() { }

    /// <summary>Speculative frames are over.</summary>
    void EndSpeculation() { }

    /// <summary>A setting with <see cref="SettingApply.Immediately"/> changed while a game runs (a sound filter). Called between
    /// frames. Settings that change emulation must not apply here (they would break movies and netplay): mark them
    /// <see cref="SettingApply.NextLoad"/>. Default: nothing.</summary>
    void SettingsChanged(ISettingsView settings) { }

    /// <summary>A hash of the emulated state for the netplay desync check, or null to let the app hash
    /// <see cref="SaveState"/>'s bytes (the default, right for most cores).</summary>
    uint? StateHash() => null;
}
