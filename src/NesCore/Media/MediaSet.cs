using System.IO.Compression;
using System.Text.RegularExpressions;

namespace NesCore.Media;

/// <summary>
/// The images that belong to one game, in order (<see cref="MediaCommand"/>s name them by index): one disk or tape, the disks of a
/// multi-disk game, the sides the core splits a flippy image into. Built when the game is opened, from
/// <list type="bullet">
/// <item>a single image file, or a zip holding several (all images of the slot's formats, in name order: "Disk 1 of 3" first);</item>
/// <item>an <c>.m3u</c> playlist (one image per line, relative to the list; <c>#</c> comments);</item>
/// <item>the image's siblings: opening "Game (Disk 1 of 3).d64" (or its zip) also takes "Game (Disk 2 of 3)" and "(Disk 3 of 3)"
/// from the same folder, as No-Intro and TOSEC name them.</item>
/// </list>
/// Both netplay peers and a movie's playback must have the same set: states name each image by CRC (<see cref="MediaBay"/>).
/// </summary>
public sealed partial class MediaSet
{
    /// <summary>The most images in a set (a command's argument is one byte).</summary>
    public const int MaxImages = 64;

    readonly List<MediaImage> _images = [];

    public IReadOnlyList<MediaImage> Images => _images;
    public int Count => _images.Count;
    public MediaImage this[int index] => _images[index];

    readonly List<string> _problems = [];
    /// <summary>What was left out of the set and why (a zip cut by its budget or its image count), for the user; empty when all was read.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>Records something the user should be told about the set (<see cref="Problems"/>).</summary>
    public void AddProblem(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        _problems.Add(message);
    }

    public MediaSet() { }
    public MediaSet(IEnumerable<MediaImage> images) { foreach (var i in images) Add(i); }

    /// <summary>Adds an image at the end; returns its index (or -1 when the set is full).</summary>
    public int Add(MediaImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (_images.Count >= MaxImages) return -1;
        _images.Add(image);
        return _images.Count - 1;
    }

    /// <summary>The index of the image with this CRC, or -1.</summary>
    public int IndexOf(uint crc)
    {
        for (int i = 0; i < _images.Count; i++) if (_images[i].Crc == crc) return i;
        return -1;
    }

    [GeneratedRegex(@"\((?:Disk|Disc|Side|Tape) ?(\d+|[A-Z])(?: of (\d+))?\)", RegexOptions.IgnoreCase)]
    private static partial Regex DiskNumber();

    /// <summary>The "(Disk n of m)" part of a name with n replaced by a wildcard, or null when the name has none.</summary>
    public static string? SiblingPattern(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var m = DiskNumber().Match(fileName);
        if (!m.Success) return null;
        return fileName[..m.Index] + "\u0001" + fileName[(m.Index + m.Length)..];
    }

    /// <summary>
    /// The set for a file the user opened: an .m3u's images, a zip's images of <paramref name="extensions"/>, a single image; plus
    /// its "(Disk n of m)" siblings in the same folder (when <paramref name="siblings"/>). Throws <see cref="InvalidDataException"/>
    /// with a message for the user when nothing usable is found.
    /// </summary>
    public static MediaSet Open(string path, IReadOnlyList<string> extensions, bool siblings = true)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(extensions);
        var set = new MediaSet();
        if (Path.GetExtension(path).Equals(".m3u", StringComparison.OrdinalIgnoreCase))
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
            // one byte budget for the whole list: its plain files and the images of its zips come out of the same MaxZipBytes
            var budget = new ZipBudget(ZipLimits.MaxZipBytes);
            string? cut = null; // why the rest of the list was not read (the user is told)
            foreach (var raw in File.ReadLines(path).Take(MaxImages * 4))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                if (set.Count == MaxImages) { cut = $"a set takes at most {MaxImages} images"; break; }
                cut = AddPlaylistFile(set, PlaylistFile(dir, line, extensions), extensions, budget);
                if (cut != null) break;
            }
            if (cut != null) set.AddProblem($"Only the first {set.Count} images of the playlist were read ({cut}).");
        }
        else
        {
            AddFile(set, path, extensions);
            if (siblings && SiblingPattern(Path.GetFileName(path)) is { } pat)
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
                var others = new List<string>();
                try
                {
                    foreach (var f in Directory.EnumerateFiles(dir))
                        if (!string.Equals(Path.GetFullPath(f), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
                            && SiblingPattern(Path.GetFileName(f)) == pat) others.Add(f);
                }
                catch (IOException) { } // an unreadable folder: just the one disk
                catch (UnauthorizedAccessException) { }
                others.Sort(CompareNames);
                foreach (var f in others) { try { AddFile(set, f, extensions); } catch (InvalidDataException) { } }
            }
        }
        if (set.Count == 0) throw new InvalidDataException($"{Path.GetFileName(path)} holds no {string.Join(" / ", extensions)} image.");
        return set;
    }

    /// <summary>Name order that puts "Disk 2" before "Disk 10".</summary>
    public static int CompareNames(string? a, string? b)
    {
        static int Num(string s) { var m = DiskNumber().Match(s); return !m.Success ? 0 : int.TryParse(m.Groups[1].Value, out int n) ? n : char.ToUpperInvariant(m.Groups[1].Value[0]) - 'A' + 1; }
        if (a == null || b == null) return string.CompareOrdinal(a, b);
        int c = Num(Path.GetFileName(a)).CompareTo(Num(Path.GetFileName(b)));
        return c != 0 ? c : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The file a playlist line names, inside the playlist's folder. A playlist is text from whoever wrote it, so only a bare name
    /// or a relative path is taken: no drive, no rooted or network path, no ".." (a "\" is a separator too), and a file of the
    /// slot's formats (or a zip) that is a regular file, not a link, and not reached through a link (every folder on the way is
    /// checked, a junction included). Throws <see cref="InvalidDataException"/> with a message for the user otherwise.
    /// No size is checked here: a disk is checked when it is read into memory (<see cref="AddFile"/>), and a CD is read in place
    /// (a CHD of hundreds of MB is a normal disc).
    /// </summary>
    public static string PlaylistFile(string dir, string line, IReadOnlyList<string> extensions)
    {
        string rel = line.Replace('\\', '/');
        bool inside = !rel.StartsWith('/') && !rel.Contains(':') && !Path.IsPathRooted(line)
            && rel.Split('/').All(part => part.Length > 0 && part != "..");
        if (!inside) throw new InvalidDataException($"The playlist names {line}, which is not a file in its folder.");
        string root = Path.TrimEndingDirectorySeparator(dir) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(root, rel));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"The playlist names {line}, which is not a file in its folder.");
        // each folder between the list and the file: a junction there sends the name to another folder (only the last part was checked before)
        string folder = Path.TrimEndingDirectorySeparator(dir);
        var parts = rel.Split('/');
        for (int i = 0; i < parts.Length - 1; i++)
        {
            folder = Path.Combine(folder, parts[i]);
            var di = new DirectoryInfo(folder);
            if (di.Exists && (di.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"The playlist names {line}, which goes through a link ({parts[i]}).");
        }
        string ext = Path.GetExtension(full).ToLowerInvariant();
        if (ext != ".zip" && !extensions.Contains(ext)) throw new InvalidDataException($"The playlist names {line}, which is not a {string.Join(" / ", extensions)} image.");
        var fi = new FileInfo(full);
        if (!fi.Exists) throw new InvalidDataException($"The playlist names {line}, which was not found next to it.");
        if ((fi.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException($"The playlist names {line}, which is not a plain file.");
        return full;
    }

    static void AddFile(MediaSet set, string path, IReadOnlyList<string> extensions)
    {
        var fi = new FileInfo(path);
        string ext = Path.GetExtension(fi.Name).ToLowerInvariant();
        if (ext != ".zip" && !extensions.Contains(ext)) throw new InvalidDataException($"{fi.Name} is not a {string.Join(" / ", extensions)} image.");
        if (fi.Length > MediaImage.MaxBytes * 2L) throw new InvalidDataException($"{fi.Name} is too large.");
        var data = File.ReadAllBytes(path);
        AddBytes(set, data, fi.Name, extensions);
    }

    /// <summary>
    /// Adds the image or zip a playlist line names, its bytes taken from <paramref name="budget"/> (shared by the whole list).
    /// Returns why the set stopped taking images, or null when this one was taken (or was a zip read in full).
    /// </summary>
    static string? AddPlaylistFile(MediaSet set, string path, IReadOnlyList<string> extensions, ZipBudget budget)
    {
        var fi = new FileInfo(path);
        string ext = Path.GetExtension(fi.Name).ToLowerInvariant();
        if (ext != ".zip" && !extensions.Contains(ext)) throw new InvalidDataException($"{fi.Name} is not a {string.Join(" / ", extensions)} image.");
        if (fi.Length > MediaImage.MaxBytes * 2L) throw new InvalidDataException($"{fi.Name} is too large.");
        if (ext == ".zip") return AddImages(set, File.ReadAllBytes(path), extensions, budget).Cut;
        if (set.Count == MaxImages) return $"a set takes at most {MaxImages} images";
        if (!budget.Take(fi.Length)) return $"the images hold at most {ZipLimits.MaxZipBytes >> 20} MB together";
        set.Add(new MediaImage(DisplayName(fi.Name), fi.Name, File.ReadAllBytes(path)));
        return null;
    }

    /// <summary>Adds an image file's bytes (or a zip's images of <paramref name="extensions"/>, in name order).</summary>
    public static void AddBytes(MediaSet set, byte[] data, string fileName, IReadOnlyList<string> extensions)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(extensions);
        if (!Systems.RomFiles.IsZip(data))
        {
            set.Add(new MediaImage(DisplayName(fileName), fileName, data));
            return;
        }
        // the images share one byte budget and the zip takes at most a few: a zip of many entries, each under its own cap, is
        // not read in full (a 4 MB zip of zeros once held gigabytes)
        var (cut, taken, total) = AddImages(set, data, extensions, new ZipBudget(ZipLimits.MaxZipBytes));
        if (cut != null) set.AddProblem($"Only the first {taken} of the {total} images in {fileName} were read ({cut}).");
    }

    /// <summary>
    /// Adds a zip's images of <paramref name="extensions"/>, in name order, while they fit <paramref name="budget"/> and the set.
    /// Returns why the rest were not read (null when all were), and how many were taken of how many the zip holds.
    /// </summary>
    static (string? Cut, int Taken, int Total) AddImages(MediaSet set, byte[] data, IReadOnlyList<string> extensions, ZipBudget budget)
    {
        using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
        var entries = zip.Entries.Where(e => e.Length > 0 && extensions.Contains(Path.GetExtension(e.Name).ToLowerInvariant()))
            .OrderBy(e => e.FullName, Comparer<string>.Create(CompareNames)).ToList();
        int taken = 0;
        foreach (var e in entries)
        {
            if (taken == ZipLimits.MaxZipImages) return ($"a zip takes at most {ZipLimits.MaxZipImages} images", taken, entries.Count);
            var bytes = budget.Read(e, MediaImage.MaxBytes);
            if (bytes == null) return ($"the images of a zip hold at most {ZipLimits.MaxZipBytes >> 20} MB together", taken, entries.Count);
            if (set.Add(new MediaImage(DisplayName(e.Name), e.Name, bytes)) < 0) return ($"a set takes at most {MaxImages} images", taken, entries.Count);
            taken++;
        }
        return (null, taken, entries.Count);
    }

    /// <summary>The name shown in menus: the file name without extension and without the region / language tags that every
    /// disk of a set shares, keeping "(Disk 2 of 3)" and "(Side B)".</summary>
    public static string DisplayName(string fileName)
    {
        string n = Path.GetFileNameWithoutExtension(fileName ?? "");
        var m = DiskNumber().Match(n);
        return m.Success ? m.Value.Trim('(', ')') : n;
    }
}
