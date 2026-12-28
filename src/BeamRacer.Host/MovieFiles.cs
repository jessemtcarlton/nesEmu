using NesCore;

namespace NesEmu;

/// <summary>Movie files as both desktop apps open them: BeamRacer's own (.nesmov), FCEUX (.fm2) and BizHawk (.bk2).</summary>
public static class MovieFiles
{
    /// <summary>The file types File &gt; Movie &gt; Play offers.</summary>
    public static readonly (string Name, string[] Patterns)[] PlayTypes = [("Movies (*.nesmov, *.fm2, *.bk2)", ["*.nesmov", "*.fm2", "*.bk2"]), ("All files", ["*.*"])];

    /// <summary>Reads a movie of any of the three kinds; <paramref name="warnings"/> gets what an imported one could not carry.</summary>
    public static Movie Load(string path, List<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.EndsWith(".fm2", StringComparison.OrdinalIgnoreCase)) return Movie.FromFm2(File.ReadAllText(path), warnings);
        if (path.EndsWith(Movie.Bk2Extension, StringComparison.OrdinalIgnoreCase)) return Movie.FromBk2(path, warnings);
        return Movie.Load(path);
    }

    /// <summary>The file is BeamRacer's own (playback can keep recording into it).</summary>
    public static bool IsNative(string path) => path?.EndsWith(Movie.Extension, StringComparison.OrdinalIgnoreCase) == true;
}
