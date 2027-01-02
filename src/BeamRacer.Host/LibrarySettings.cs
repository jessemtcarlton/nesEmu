using System.Text.Json.Serialization;
using NesCore.Library;

namespace NesEmu;

/// <summary>Persisted library settings (part of settings.json).</summary>
public sealed class LibrarySettings
{
    public const string DefaultFolder = @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Definitive";
    /// <summary>Library folder; null = not chosen yet (the default folder is used if it exists).</summary>
    public string? Folder { get; set; }
    /// <summary>Open the library window when BeamRacer starts without a ROM (and a folder is configured).</summary>
    public bool ShowOnStartup { get; set; } = true;
    /// <summary>Selected view: a category ("Games", "_Homebrew", ...) or "*all", "*fav", "*recent".</summary>
    public string View { get; set; } = "Games";
    public int Sort { get; set; }
    public bool Descending { get; set; }
    public int Region { get; set; }
    public int Mapper { get; set; } = -1;
    /// <summary>System filter: a NesCore.Systems.ConsoleSystem value, -1 = all systems.</summary>
    public int System { get; set; } = -1;
    public int[]? Bounds { get; set; }
    /// <summary>Download cover pictures from libretro-thumbnails (GitHub) for the preview (off by default; only game names are sent).</summary>
    public bool BoxArt { get; set; }
    public bool Maximized { get; set; }
    /// <summary>One row per game, its versions (regions, revisions, dumps, hacks) under it (View > Group versions of a game).</summary>
    public bool Grouped { get; set; } = true;
    /// <summary>The preferred regions, best first ("USA, World, Europe, Japan"); empty = the system's locale (NesCore.Library.RegionOrder).</summary>
    public string RegionOrder { get; set; } = "";
    /// <summary>The version chosen as a game's default: group key -> the version's path key (NesCore.Library.GameGroups).</summary>
    public Dictionary<string, string> GroupDefaults { get; set; } = new();
    /// <summary>Favourite keys and play history (key -> unix ms), see NesCore.Library.LibraryState.</summary>
    public HashSet<string> Favourites { get; set; } = new();
    public Dictionary<string, long> Played { get; set; } = new();

    LibraryState? _state;
    [JsonIgnore] public LibraryState State => _state ??= new LibraryState { Favourites = Favourites, Played = Played };

    /// <summary>The folder to use: the chosen one, else the default folder if it exists; null = ask.</summary>
    [JsonIgnore] public string? EffectiveFolder => Folder is { Length: > 0 } f ? f : Directory.Exists(DefaultFolder) ? DefaultFolder : null;
}
