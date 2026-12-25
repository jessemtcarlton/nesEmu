using SnesCore;

namespace NesAndroid;

/// <summary>The MSU-1 files of a Super NES game opened from the library: the files beside it in its folder (listed through the
/// library's document tree, as the Sega CD tracks are, MainActivity.SegaCd.cs), or the entries of the zip it comes from. Nothing is
/// copied: the data file and the tracks are read as the game asks for them.</summary>
public partial class MainActivity
{
    static readonly string[] SnesRomExtensions = [".sfc", ".smc", ".swc", ".fig"];

    /// <summary>The media for the game at <paramref name="uri"/> (<paramref name="name"/>: its file name); null for a document that
    /// can't be read at all.</summary>
    SnesMsuMedia? SnesMsuMediaFor(Android.Net.Uri uri, string name)
    {
        string ext = Path.GetExtension(name);
        if (string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
            return SnesMsuMedia.ForZip(name, () => OpenSeekable(uri));
        // only a Super NES ROM can have MSU-1 files beside it (no folder listing for the other systems' games)
        if (!SnesRomExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) return null;
        string baseName = Path.GetFileNameWithoutExtension(name);
        var siblings = SiblingDocuments(uri);
        // a document from the file picker can't list its folder: the game runs without its files
        if (siblings == null) return new SnesMsuMedia(baseName, _ => null);
        return new SnesMsuMedia(baseName, file =>
        {
            var u = siblings.FirstOrDefault(s => string.Equals(s.Name, file, StringComparison.OrdinalIgnoreCase)).Uri;
            return u == null ? null : TryOpenSeekable(u);
        });
    }

    /// <summary>A file beside the game as a stream, or null when the system refuses it: the chip then plays it as missing. A Java
    /// exception from the content resolver must not come out of the emulator's frame (SnesMsu1 reads through this opener).</summary>
    Stream? TryOpenSeekable(Android.Net.Uri u)
    {
        try { return OpenSeekable(u); }
        catch (Java.Lang.SecurityException) { return null; }
        catch (Java.IO.IOException) { return null; }
    }
}
