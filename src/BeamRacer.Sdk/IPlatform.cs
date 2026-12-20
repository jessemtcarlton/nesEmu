namespace BeamRacer.Sdk;

/// <summary>
/// One emulated platform (console, handheld, fantasy console) as the app sees it: a description (<see cref="Info"/>), a test that
/// claims game files (<see cref="Probe"/>) and a factory for its emulator (<see cref="CreateCore"/>). Everything else is optional
/// and has a default: no settings, no controller drawing (the app draws the buttons as labelled pills), no frame of its own, no
/// menu commands, English only.
/// <para>Members are called on the app's UI thread or its library worker threads, never while a frame of this platform's core
/// is running; they must not keep state that a core depends on.</para>
/// </summary>
public interface IPlatform
{
    /// <summary>The platform's description: identity, files, display, input, BIOS, saves. Read once at registration; must not
    /// change afterwards.</summary>
    PlatformInfo Info { get; }

    /// <summary>
    /// Whether a file is a game for this platform. <paramref name="head"/> is the start of the file (up to
    /// <see cref="PlatformInfo.ProbeBytes"/> bytes; inside a zip, of the entry), <paramref name="fileName"/> its name (the entry's
    /// name inside a zip), <paramref name="fileSize"/> its whole size. Called for files whose extension is one of
    /// <see cref="PlatformInfo.Extensions"/> and for files no built-in system recognises, from library worker threads, thousands
    /// of times in a scan: look at magic bytes and sizes only, allocate nothing large, never throw (a throwing probe counts as
    /// <see cref="ProbeResult.No"/>). Never claim a file by a weak guess: answer <see cref="ProbeResult.ByContent"/> only for a
    /// signature that other files cannot have.
    /// </summary>
    ProbeResult Probe(ReadOnlySpan<byte> head, string fileName, long fileSize);

    /// <summary>A new, empty emulator for this platform. The app keeps one per platform for as long as it runs, and calls
    /// <see cref="IPlatformCore.Load"/> on it for each game; it is disposed when the app closes.</summary>
    IPlatformCore CreateCore();

    /// <summary>The platform's settings, drawn by the app (Emulation &gt; Platform settings), stored by the app, given to the
    /// core at load time. Default: none.</summary>
    SettingsSchema Settings => SettingsSchema.Empty;

    /// <summary>A drawing of the controller for the controller setup screen and the input display, or null: the app then
    /// draws the layout's buttons as a row of labelled pills.</summary>
    ControllerDrawing? Controller => null;

    /// <summary>A frame drawn around the picture (a handheld's case, a cabinet), or null. Used when
    /// <see cref="DisplayInfo.Frame"/> is <see cref="FrameFamily.Handheld"/> and the user's handheld frame setting is Auto.</summary>
    IFramePainter? Frame => null;

    /// <summary>Commands the app adds to its menu while one of this platform's games runs (a "swap disk" button, a "coin" for
    /// an arcade platform). Default: none.</summary>
    IReadOnlyList<PlatformCommand> Commands => [];

    /// <summary>The text in <paramref name="language"/> (a culture name, "fr-CA") for one of this platform's own English strings
    /// (setting labels and help, button names, command names), or null to show the English text. Called by the app's UI thread.</summary>
    string? Translate(string text, string language) => null;
}
