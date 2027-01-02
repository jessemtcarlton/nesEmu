using System.Text;

namespace NesCore.Media;

/// <summary>
/// A disc kept in a .7z (a cue sheet with its .bin files, a CloneCD set, an .iso or a .chd). A 7z's files are compressed
/// together and cannot be read at random places, so the disc's files are unpacked once, as the disc opens, into temporary files
/// that delete themselves when the image is closed (<see cref="FileOptions.DeleteOnClose"/>); files left by a crash are removed
/// the next time a disc is unpacked. Memory stays at the decoder's dictionary (<see cref="LzmaStream.MaxDictionary"/> at most).
/// </summary>
public sealed partial class CdImage
{
    /// <summary>The most bytes a disc's files in a 7z may unpack to (a CD holds at most about 900 MB; a .chd or a set with
    /// subchannel files a little more).</summary>
    public const long MaxArchivedDiscBytes = 2L << 30;

    /// <summary>Bytes of a solid block decoded to reach a cue sheet before the tracks are chosen by it: beyond this, the tracks
    /// beside the sheet are unpacked in the same pass as the sheet and the ones it does not name are dropped.</summary>
    const long SheetFirstLimit = 16 << 20;

    /// <summary>True for a ".7z" name (a 7z may hold a disc).</summary>
    public static bool IsSevenZipName(string fileName) => SevenZipArchive.IsSevenZipName(fileName);

    /// <summary>The folder the discs of 7z archives are unpacked to while they are open.</summary>
    public static string UnpackFolder => Path.Combine(Path.GetTempPath(), "BeamRacer", "unpacked");

    /// <summary>The entry of the disc image in a 7z's file list (the first .cue, else .ccd, .chd, .iso), or null.</summary>
    public static string? SevenZipDiscEntry(SevenZipArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        return PickDiscEntry(archive.Entries.Where(e => !e.IsDirectory).Select(e => e.Name).ToList());
    }

    static CdImage OpenSevenZip(string path, Func<string, Stream>? resolve)
    {
        string arcName = Path.GetFileName(path);
#pragma warning disable CA2000 // the archive owns the stream and closes it (Open closes it too when it refuses the file)
        var file = resolve != null ? resolve(arcName)
            : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
#pragma warning restore CA2000
        using var arc = SevenZipArchive.Open(file);
        string entry = SevenZipDiscEntry(arc) ?? throw new InvalidDataException($"{arcName} holds no CD image (.cue, .ccd, .chd or .iso).");
        var image = arc.Entries.First(e => e.Name == entry);
        int slash = entry.LastIndexOf('/');
        string folder = slash < 0 ? "" : entry[..(slash + 1)];
        string ext = Path.GetExtension(entry).ToLowerInvariant();
        var unpacked = new Dictionary<string, Stream>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (ext is ".chd" or ".iso")
            {
                Unpack(arc, [image], unpacked, null, arcName);
                var s = unpacked[image.FileName];
                unpacked.Clear();
                return ext == ".chd" ? FromChd(image.FileName, s) : FromIso(image.FileName, s);
            }
            // the files beside the sheet that may be its tracks
            var beside = arc.Entries.Where(e => !e.IsDirectory && e != image && e.Name.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                && e.Name.IndexOf('/', folder.Length) < 0 && !IsCdName(e.Name)).ToList();
            byte[] sheetBytes;
            List<SevenZipEntry> named;
            string sheetName = image.FileName;
            if (image.Size > CueSheet.MaxBytes) throw new InvalidDataException($"{sheetName} is too large for a cue sheet.");
            var besideNames = beside.Select(e => e.FileName).ToList();
            if (SevenZipArchive.BytesBefore(image) <= SheetFirstLimit)
            {
                sheetBytes = arc.ReadEntry(image, CueSheet.MaxBytes);
                var first = ParseSheet(sheetBytes, sheetName);
                var names = SheetFiles(first).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (RenamedTrack(sheetName, first, besideNames, true) is { } renamed) names.Add(renamed);
                named = beside.Where(e => names.Contains(e.FileName)).ToList();
                Unpack(arc, named, unpacked, null, arcName);
            }
            else
            {
                // the sheet comes after its tracks in the solid block (7-Zip orders a solid block by extension): one pass
                var ms = new MemoryStream();
                Unpack(arc, beside, unpacked, (image, ms), arcName);
                sheetBytes = ms.ToArray();
            }
            var sheet = ParseSheet(sheetBytes, sheetName);
            var keep = SheetFiles(sheet).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string? alias = RenamedTrack(sheetName, sheet, besideNames, true);
            if (alias != null) keep.Add(alias);
            foreach (var k in unpacked.Keys.Where(k => !keep.Contains(k)).ToList()) { unpacked[k].Dispose(); unpacked.Remove(k); }
            var given = new Dictionary<string, Stream>(unpacked, StringComparer.OrdinalIgnoreCase);
            Stream Resolve(string name)
            {
                string want = Path.GetFileName(name.Replace('\\', '/'));
                if (!given.ContainsKey(want) && alias != null) want = alias;
                if (!given.Remove(want, out var track))
                    throw new InvalidDataException(besideNames.Contains(want + ".ecm", StringComparer.OrdinalIgnoreCase) ? EcmMessage(want)
                        : $"The CD's track file {want} is not in {arcName}.");
                track.Position = 0;
                return track;
            }
            var cd = FromCue(sheetName, sheet, Resolve);
            foreach (var s in given.Values) s.Dispose(); // named by the sheet but not used by a track
            unpacked.Clear();
            return cd;
        }
        finally
        {
            foreach (var s in unpacked.Values) s.Dispose();
        }
    }

    static CueSheet ParseSheet(byte[] bytes, string sheetName)
    {
        string text = Encoding.Latin1.GetString(bytes);
        return Path.GetExtension(sheetName).Equals(".ccd", StringComparison.OrdinalIgnoreCase)
            ? CloneCdSheet.Parse(text, CloneCdSheet.ImageName(sheetName)) : CueSheet.Parse(text);
    }

    /// <summary>
    /// The file a one-file sheet means when the name it gives is not among <paramref name="files"/> (the files beside it): a rip's
    /// track file renamed after the sheet and the sheet left naming the old one. Taken: the file named as the sheet with .bin or
    /// .img (or the sheet's whole name with .bin: "X.img.cue" and "X.img.bin"), else, in an archive (<paramref name="oneGame"/>:
    /// the files are one game's), the only .bin / .img beside it; null when the named file is there, the sheet names several
    /// files, or nothing fits.
    /// </summary>
    internal static string? RenamedTrack(string sheetName, CueSheet sheet, IReadOnlyCollection<string> files, bool oneGame)
    {
        var named = SheetFiles(sheet).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (named.Count != 1 || files.Contains(named[0], StringComparer.OrdinalIgnoreCase)) return null;
        string stem = Path.GetFileNameWithoutExtension(sheetName);
        foreach (var guess in new[] { stem + ".bin", stem + ".img", Path.GetFileNameWithoutExtension(stem) + ".bin" })
        {
            var hit = files.FirstOrDefault(f => f.Equals(guess, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
        }
        if (!oneGame) return null;
        var tracks = files.Where(f => Path.GetExtension(f).ToLowerInvariant() is ".bin" or ".img").ToList();
        return tracks.Count == 1 ? tracks[0] : null;
    }

    /// <summary>The refusal of a track file kept ECM-packed (name.ecm), a form BeamRacer does not unpack.</summary>
    internal static string EcmMessage(string name) =>
        $"The CD's track file {name} is ECM-packed ({name}.ecm), which BeamRacer does not read: unpack it with an ECM tool first.";

    static IEnumerable<string> SheetFiles(CueSheet sheet) => sheet.Files.Select(f => Path.GetFileName(f.Name.Replace('\\', '/')));

    /// <summary>Unpacks <paramref name="files"/> into self-deleting temporary files (by their names, in
    /// <paramref name="into"/>), and the one file of <paramref name="memory"/> into its stream, in one pass over the archive.
    /// Refused when they are too large for a disc or the temporary folder's drive has no room for them.</summary>
    static void Unpack(SevenZipArchive arc, List<SevenZipEntry> files, Dictionary<string, Stream> into, (SevenZipEntry Entry, Stream To)? memory, string arcName)
    {
        long total = files.Sum(e => e.Size);
        if (total > MaxArchivedDiscBytes) throw new InvalidDataException($"The disc in {arcName} is too large ({total >> 20} MB).");
        string dir = UnpackFolder;
        Directory.CreateDirectory(dir);
        RemoveStale(dir);
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir)) ?? dir);
            if (drive.IsReady && drive.AvailableFreeSpace < total + (64L << 20))
                throw new InvalidDataException($"Opening {arcName} needs {(total >> 20) + 64} MB free for unpacking its disc; {drive.AvailableFreeSpace >> 20} MB are free.");
        }
        catch (ArgumentException) { } // a path without a drive (Android's cache folder on some systems): not checked
        var wanted = new List<SevenZipEntry>(files);
        if (memory is { } m) wanted.Add(m.Entry);
        arc.Extract(wanted, e =>
        {
            if (memory is { } mm && e == mm.Entry) return mm.To;
            string safe = string.Concat(e.FileName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var s = new FileStream(Path.Combine(dir, Guid.NewGuid().ToString("N")[..12] + "-" + safe), FileMode.CreateNew, FileAccess.ReadWrite,
                FileShare.Read | FileShare.Delete, 1 << 16, FileOptions.DeleteOnClose);
            if (into.Remove(e.FileName, out var old)) old.Dispose(); // two files of one name in different folders: the later one
            into[e.FileName] = s;
            return s;
        }, MaxArchivedDiscBytes);
        foreach (var e in files.Where(f => !into.ContainsKey(f.FileName)))
            into[e.FileName] = new MemoryStream(); // an empty file
    }

    /// <summary>Removes unpacked files a closed program left (a crash; an open one's files are in use and stay).</summary>
    static void RemoveStale(string dir)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                try { if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddHours(-1)) File.Delete(f); }
                catch (IOException) { } // in use by a running copy of BeamRacer: it deletes it on close
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The start of the disc in the 7z at <paramref name="path"/>, without unpacking it: the first data sectors of its image file
    /// (an .iso, or the track file beside its sheet: the one named "Track 1" / "Track 01", else the largest) as a one-track image,
    /// enough to tell the console (RomFiles.DetectCd). Null when the archive holds no disc, its image is a .chd, or reaching the
    /// sectors would decode more than 1 GiB.
    /// </summary>
    public static CdImage? SevenZipDiscHead(string path)
    {
        try
        {
            using var arc = SevenZipArchive.Open(path);
            string? entry = SevenZipDiscEntry(arc);
            if (entry == null) return null;
            var image = arc.Entries.First(e => e.Name == entry);
            string ext = Path.GetExtension(entry).ToLowerInvariant();
            SevenZipEntry? data;
            if (ext == ".chd") return null;
            if (ext == ".iso") data = image;
            else
            {
                int slash = entry.LastIndexOf('/');
                string folder = slash < 0 ? "" : entry[..(slash + 1)];
                var tracks = arc.Entries.Where(e => !e.IsDirectory && e.Size > 0 && e.Name.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                    && Path.GetExtension(e.Name).ToLowerInvariant() is ".bin" or ".img" or ".iso").ToList();
                data = tracks.FirstOrDefault(e => e.FileName.Contains("(Track 1)", StringComparison.OrdinalIgnoreCase)
                    || e.FileName.Contains("(Track 01)", StringComparison.OrdinalIgnoreCase)) ?? tracks.OrderByDescending(e => e.Size).FirstOrDefault();
            }
            if (data == null || SevenZipArchive.BytesBefore(data) > 1L << 30) return null;
            var head = arc.ReadHead(data, 20 * RawSectorSize);
            return head.Length < RawSectorSize ? null : FromIso(data.FileName, new MemoryStream(head, false));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }
}
