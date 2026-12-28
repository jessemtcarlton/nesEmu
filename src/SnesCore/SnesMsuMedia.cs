using System.IO.Compression;
using NesCore.Media;

namespace SnesCore;

/// <summary>
/// The files beside a Super NES game that an MSU-1 cartridge reads: "&lt;base&gt;.msu" (the data file) and "&lt;base&gt;-&lt;n&gt;.pcm"
/// (track n). The host gives an opener that returns a seekable, read-only stream for a file name, or null when the file is not
/// there; the console opens what the game asks for, when it asks for it (the tracks are never all open at once).
/// </summary>
public sealed class SnesMsuMedia
{
    public SnesMsuMedia(string baseName, Func<string, Stream?> open)
    {
        ArgumentException.ThrowIfNullOrEmpty(baseName);
        BaseName = baseName;
        Open = open ?? throw new ArgumentNullException(nameof(open));
    }

    /// <summary>The game's file name without its extension: the start of every MSU-1 file name.</summary>
    public string BaseName { get; }

    /// <summary>Opens a file beside the game by its file name (for example "game-3.pcm"); null when it is not there.</summary>
    public Func<string, Stream?> Open { get; }

    /// <summary>Why a file beside the game was not used (a deflated zip entry over <see cref="SnesMsu1.MaxDeflatedSize"/>), for the
    /// first such file; null when every file was used. The chip reads it as a missing file.</summary>
    public string? Refusal { get; private set; }

    /// <summary>What a host says when netplay is asked to host a game that uses these files (netplay can't check that both players
    /// have the same ones yet).</summary>
    public string NetplayRefusal =>
        $"This Super NES game plays MSU-1 files beside it ({BaseName}.msu and {BaseName}-n.pcm). Netplay can't check that both players have the same files, so this game can't be hosted.";

    /// <summary>The media of a game file in a folder: the files beside it.</summary>
    public static SnesMsuMedia ForFile(string romPath)
    {
        string full = Path.GetFullPath(romPath);
        string dir = Path.GetDirectoryName(full) ?? ".";
        return new SnesMsuMedia(Path.GetFileNameWithoutExtension(full), file =>
        {
            string p = Path.Combine(dir, file);
            if (!File.Exists(p)) return null;
            try { return new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); }
            catch (UnauthorizedAccessException) { return null; } // a file the user may not read plays as missing (the chip's error bit)
        });
    }

    /// <summary>The media of a game opened by its path: the MSU-1 files of its zip, or of its folder (null for a zip with no Super NES ROM).</summary>
    public static SnesMsuMedia? ForPath(string path) =>
        Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase) ? ForZip(path) : ForFile(path);

    /// <summary>The media of the Super NES game in a zip file at <paramref name="zipPath"/> (see <see cref="ForZip(string, Func{Stream})"/>).</summary>
    public static SnesMsuMedia? ForZip(string zipPath)
    {
        string full = Path.GetFullPath(zipPath);
        return ForZip(full, () => new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
    }

    /// <summary>The media of the Super NES game in a zip (<paramref name="openZip"/> opens the zip file for each read): the
    /// MSU-1 files in the same folder of the zip as the game. The game is the entry named like the zip, else the first Super NES
    /// ROM in it. Null when the zip holds no Super NES ROM.</summary>
    public static SnesMsuMedia? ForZip(string zipName, Func<Stream> openZip)
    {
        ArgumentNullException.ThrowIfNull(openZip);
        string? game = null;
        string zipBase = Path.GetFileNameWithoutExtension(zipName);
        using (var zip = new ZipArchive(openZip(), ZipArchiveMode.Read))
        {
            foreach (var entry in zip.Entries)
            {
                string ext = Path.GetExtension(entry.FullName);
                if (!RomExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) continue;
                string stem = Path.GetFileNameWithoutExtension(entry.FullName);
                if (game == null || string.Equals(stem, zipBase, StringComparison.OrdinalIgnoreCase)) game = entry.FullName;
                if (string.Equals(stem, zipBase, StringComparison.OrdinalIgnoreCase)) break;
            }
        }
        if (game == null) return null;
        int slash = game.LastIndexOf('/');
        string folder = slash >= 0 ? game[..(slash + 1)] : "";
        string baseName = Path.GetFileNameWithoutExtension(game);
        SnesMsuMedia? media = null;
        media = new SnesMsuMedia(baseName, file => OpenInZip(openZip, folder + file, file, m => media!.Refusal ??= m));
        // the game's MSU-1 files are checked now, not when the chip asks for them: a refusal reaches the host's notice at load
        foreach (string file in MsuFilesIn(openZip, folder, baseName))
            OpenInZip(openZip, folder + file, file, m => media!.Refusal ??= m)?.Dispose();
        return media;
    }

    /// <summary>The MSU-1 file names beside the game in its zip folder (the data file and the numbered tracks), from the central directory.</summary>
    static List<string> MsuFilesIn(Func<Stream> openZip, string folder, string baseName)
    {
        var files = new List<string>();
        using var zip = new ZipArchive(openZip(), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.StartsWith(folder, StringComparison.Ordinal)) continue;
            string file = entry.FullName[folder.Length..];
            if (file.Contains('/')) continue;
            if (file == baseName + ".msu" || IsTrackName(file, baseName)) files.Add(file);
        }
        return files;
    }

    /// <summary>"&lt;base&gt;-&lt;digits&gt;.pcm": the name of a numbered track.</summary>
    static bool IsTrackName(string file, string baseName) =>
        file.Length > baseName.Length + 5 && file.StartsWith(baseName + "-", StringComparison.Ordinal)
        && file.EndsWith(".pcm", StringComparison.Ordinal) && file[(baseName.Length + 1)..^4].All(char.IsAsciiDigit);

    /// <summary>Opens a file of a zip. A deflated entry over <see cref="SnesMsu1.MaxDeflatedSize"/> is refused (null, and <paramref name="refuse"/>
    /// gets the reason): each seek back in it inflates it again from the start, so it would stall the emulator.</summary>
    static Stream? OpenInZip(Func<Stream> openZip, string entry, string file, Action<string> refuse)
    {
        var s = ZipEntryStream.Open(openZip, entry);
        if (s == null) return null;
        if (s.Deflated && s.Length > SnesMsu1.MaxDeflatedSize)
        {
            s.Dispose();
            refuse("\"" + file + "\" is a deflated zip entry larger than " + (SnesMsu1.MaxDeflatedSize >> 20) + " MB: store the tracks uncompressed in the zip (a loop back inflates a deflated file from its start).");
            return null;
        }
        return s;
    }

    static readonly string[] RomExtensions = [".sfc", ".smc", ".swc", ".fig"];
}
