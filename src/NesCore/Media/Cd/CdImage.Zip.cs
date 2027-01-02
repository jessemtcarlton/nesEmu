namespace NesCore.Media;

/// <summary>
/// A disc kept in a zip (a Redump set's "Game (Japan).zip" with its .cue and .bin files): read in place, never extracted. The
/// zip's first .cue (else .ccd, .chd or .iso) is the image; the files it names are the entries beside it in the zip, opened for
/// random reads (<see cref="ZipEntryStream.OpenSeekable"/>: a stored entry in place, a deflated one with checkpoints so a seek
/// back costs at most about 1 MiB of inflating).
/// </summary>
public sealed partial class CdImage
{
    /// <summary>Image entries a zip is searched for, in order of preference.</summary>
    static readonly string[] ZipImageExtensions = [".cue", ".ccd", ".chd", ".iso"];

    /// <summary>True for a ".zip" name (a zip may hold a disc: <see cref="ZipDiscEntry"/>).</summary>
    public static bool IsZipName(string fileName) =>
        fileName != null && Path.GetExtension(fileName).Equals(".zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>The entry of the disc image inside a zip (the first .cue, else .ccd, .chd, .iso), or null when the zip holds none or
    /// cannot be read.</summary>
    public static string? ZipDiscEntry(Func<Stream> openZip)
    {
        List<string> names;
        try { names = ZipEntryStream.EntryNames(openZip); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
        return PickDiscEntry(names);
    }

    static string? PickDiscEntry(List<string> names)
    {
        foreach (var ext in ZipImageExtensions)
            foreach (var n in names)
                if (!n.EndsWith('/') && Path.GetExtension(n).Equals(ext, StringComparison.OrdinalIgnoreCase)) return n;
        return null;
    }

    /// <summary>Opens the disc in the zip at <paramref name="path"/>; <paramref name="resolve"/> (when given) opens the zip file by
    /// its name, called again for each read window. Throws <see cref="InvalidDataException"/> for a zip without a disc image, a
    /// missing track file or a damaged entry.</summary>
    static CdImage OpenZip(string path, Func<string, Stream>? resolve)
    {
        string zipName = Path.GetFileName(path);
        Func<Stream> openZip = resolve != null ? () => resolve(zipName)
            : () => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        var names = ZipEntryStream.EntryNames(openZip);
        string entry = PickDiscEntry(names) ?? throw new InvalidDataException($"{zipName} holds no CD image (.cue, .ccd, .chd or .iso).");
        int slash = entry.LastIndexOf('/');
        string folder = slash < 0 ? "" : entry[..(slash + 1)];
        // the files beside the sheet, for a one-file sheet naming an older name of its track file (RenamedTrack)
        var beside = names.Where(n => n.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && n.IndexOf('/', folder.Length) < 0)
            .Select(n => n[folder.Length..]).ToList();
        Stream Resolve(string name)
        {
            string want = folder + Path.GetFileName(name.Replace('\\', '/'));
            string? hit = names.FirstOrDefault(n => string.Equals(n, want, StringComparison.OrdinalIgnoreCase));
            if (hit == null)
                throw new InvalidDataException(names.Any(n => string.Equals(n, want + ".ecm", StringComparison.OrdinalIgnoreCase)) ? EcmMessage(Path.GetFileName(want))
                    : $"The CD's track file {Path.GetFileName(name)} is not in {zipName}.");
            return ZipEntryStream.OpenSeekable(openZip, hit) ?? throw new InvalidDataException($"{hit} in {zipName} cannot be read (an encrypted or unknown kind of zip entry).");
        }
        return Open(Path.GetFileName(entry), Resolve, beside);
    }
}
