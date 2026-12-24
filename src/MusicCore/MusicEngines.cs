using NesCore.Music;

namespace MusicCore;

/// <summary>Opens a music file in the engine for its format (by its first bytes, else its name).</summary>
public static class MusicEngines
{
    /// <summary>Reads and parses a music file. Throws <see cref="InvalidDataException"/> with a message for the user when the file
    /// is not one the player can play.</summary>
    public static IMusicEngine Open(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Open(MusicPlaylist.ReadMusicFile(path), path);
    }

    /// <summary>Parses a music file's bytes; <paramref name="path"/> names it (its extension, and the folder a GSF's libraries
    /// are read from). <paramref name="libraries"/> false: the file has no folder (Android's documents), so a GSF that names a
    /// library is refused with a message that says a GSF set needs the desktop app.</summary>
    public static IMusicEngine Open(byte[] data, string path, bool libraries = true)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(path);
        string code = MusicFormats.CodeOfContent(data);
        if (code.Length == 0) code = MusicFormats.CodeOfName(path);
        try
        {
            return code switch
            {
                "NSF" => new NsfEngine(data),
                "GBS" => new GbsEngine(data),
                "SPC" => new SpcEngine(data),
                "SID" => new SidEngine(data),
                "VGM" => new VgmEngine(data),
                "HES" => new HesEngine(data),
                "KSS" => new KssEngine(data),
                "SAP" => new SapEngine(data),
                "GSF" => new GsfEngine(data, libraries ? path : null),
                _ => throw new InvalidDataException($"{Path.GetFileName(path)} is not a music file the player knows."),
            };
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException or InvalidOperationException)
        {
            // a parser that missed a check must still refuse the file, not take the app down
            throw new InvalidDataException($"{Path.GetFileName(path)} is damaged: {e.Message}", e);
        }
    }
}
