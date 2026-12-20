namespace BeamRacer.Sdk;

/// <summary>
/// The fixed description of a platform. Only <see cref="Id"/>, <see cref="Name"/>, <see cref="Extensions"/> and
/// <see cref="Input"/> are required; the rest have defaults that suit a simple home console.
/// </summary>
public sealed record PlatformInfo
{
    /// <summary>
    /// The platform's identity in every file and message that outlives the process: save states, movies, netplay, the library's
    /// scan cache, settings keys. Lower case letters, digits, '.', '-' and '_', 3 to 64 characters, starting with a letter, and
    /// never changed once released: use a reverse domain name or a name with your handle in it ("example.glimmer"). The ids of
    /// the built-in systems ("nes", "gb", "gbc", "snes", "gba", "sg1000", "sms", "gg", "md", ...) and any id without a '.' are
    /// reserved for BeamRacer itself.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>The name shown to users ("Glimmer").</summary>
    public required string Name { get; init; }

    /// <summary>A short tag for the library's system column ("GLM"); default: <see cref="Name"/>.</summary>
    public string ShortName { get; init; } = "";

    /// <summary>Who made the real thing ("Nintendo"), or "" for a fantasy console.</summary>
    public string Manufacturer { get; init; } = "";

    /// <summary>Where the platform sorts in lists of systems (the library's system filter): by default its name.</summary>
    public string SortName { get; init; } = "";

    /// <summary>The file extensions of its games, lower case with the dot (".glim"). The first is the main one (file dialogs,
    /// a zip with several candidates). An extension a built-in system already uses is ignored for naming (the built-in system
    /// keeps it); the platform can still claim such files by content in <see cref="IPlatform.Probe"/>.</summary>
    public required IReadOnlyList<string> Extensions { get; init; }

    /// <summary>No-Intro / Redump style folder names ("Maker - System") the library treats as this platform's folders, and the
    /// DAT names netplay matches games against. A built-in system's folder cannot be taken over.</summary>
    public IReadOnlyList<string> LibraryFolders { get; init; } = [];

    /// <summary>Bytes of a file's start that <see cref="IPlatform.Probe"/> is given (16 to 65536; default 512).</summary>
    public int ProbeBytes { get; init; } = 512;

    /// <summary>Largest game image the app opens for this platform, after unzipping and patching (default 16 MiB, at most
    /// 256 MiB). Netplay sends at most this much.</summary>
    public int MaxRomBytes { get; init; } = 16 << 20;

    /// <summary>Bytes at the start of a game file that are a dump header rather than the game (a copier header): left out of the
    /// content hashes that netplay and DAT matching use. Default 0.</summary>
    public int ContentHeaderBytes { get; init; }

    /// <summary>Frames per second of the main model, for anything that needs a rate before a game runs (a movie's length).</summary>
    public double NominalFrameRate { get; init; } = 60;

    /// <summary>How the picture is shown.</summary>
    public DisplayInfo Display { get; init; } = new();

    /// <summary>The controllers and how one frame of input is laid out.</summary>
    public required InputLayoutSpec Input { get; init; }

    /// <summary>BIOS / firmware files the platform can use. The app finds them (next to the game, in its BIOS folder, or the file
    /// the user chose), checks their size, adds the BIOS settings to the platform's settings, and hands the chosen image to
    /// <see cref="IPlatformCore.Load"/>. Empty: no BIOS.</summary>
    public IReadOnlyList<BiosSpec> Bios { get; init; } = [];

    /// <summary>Battery saves.</summary>
    public SaveInfo Saves { get; init; } = new();

    /// <summary>RetroAchievements support, or null for none.</summary>
    public AchievementsInfo? Achievements { get; init; }

    /// <summary>Netplay (rollback) may be used with this platform: the core must be deterministic and its states cheap (see
    /// docs/PLUGINS.md). Default true.</summary>
    public bool Netplay { get; init; } = true;

    /// <summary>A 16x16 icon, 256 0xAARRGGBB pixels row by row, for lists (Help &gt; Plugins, the library); null for none.</summary>
    public IReadOnlyList<uint>? Icon { get; init; }

    /// <summary>Hints for an on-screen touch controller (Android builds that include the plugin from source).</summary>
    public TouchLayoutHint Touch { get; init; } = new();
}
