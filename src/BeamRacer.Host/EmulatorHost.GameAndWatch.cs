using GwCore;
using NesCore;
using NesCore.GameAndWatch;

namespace NesEmu;

// The Game & Watch's artwork: the unit's pictures from the user's .mgw package, found by the name its built-in map gives
// (NesCore.GameAndWatch.GwArtwork), in the artwork folder setting, the game's own folder and the library folder.
public sealed partial class EmulatorHost
{
    /// <summary>Emulation &gt; Game &amp; Watch &gt; Artwork folder (empty: none), searched first. Any thread; read when a game starts.</summary>
    public volatile string GwArtworkFolderSetting = "";
    /// <summary>The library folder, searched last for .mgw packages (null: none); asked when a game starts. Set by the window.</summary>
    public Func<string?>? GwLibraryFolder { get; set; }

    /// <summary>What the last Game &amp; Watch start did about artwork ("Artwork from ...", "No ... found ..."), for the window.</summary>
    public string GwArtworkStatus { get; private set; } = "";
    /// <summary>The last Game &amp; Watch game started has an artwork map (its artwork shows when its .mgw is found).</summary>
    public bool GwArtworkMapped { get; private set; }

    /// <summary>The folders searched for a game's .mgw package, in order: the setting, the game's folder, the library (each also
    /// with its "Nintendo - Game &amp; Watch" subfolder, the No-Intro set's folder name).</summary>
    public IReadOnlyList<string> GwArtworkFolders(string? romPath)
    {
        var list = new List<string>();
        void Add(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            foreach (string d in new[] { dir, Path.Combine(dir, "Nintendo - Game & Watch") })
                if (!list.Contains(d, StringComparer.OrdinalIgnoreCase)) list.Add(d);
        }
        Add(GwArtworkFolderSetting);
        Add(romPath == null ? null : Path.GetDirectoryName(Path.GetFullPath(romPath)));
        Add(GwLibraryFolder?.Invoke());
        return list;
    }

    /// <summary>The artwork for a Game &amp; Watch program (null: the segment grid), read before the game starts (file I/O and
    /// decoding, outside the emulation lock). Sets <see cref="GwArtworkStatus"/>.</summary>
    GwArtwork? FindGwArtwork(byte[] image, string? romPath)
    {
        var folders = GwArtworkFolders(romPath);
        uint crc = Cartridge.Crc32Of(image);
        GwArtworkMapped = GwArtMap.For(crc, GwInputLayout.Buttons).Any();
        var art = GwArtwork.Find(crc, GwInputLayout.Buttons, name =>
        {
            foreach (string dir in folders)
            {
                string p = Path.Combine(dir, name);
                try
                {
                    if (File.Exists(p)) return (File.OpenRead(p), p);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // an unreadable folder: try the next one
            }
            return null;
        }, out string status);
        GwArtworkStatus = status;
        return art;
    }
}
