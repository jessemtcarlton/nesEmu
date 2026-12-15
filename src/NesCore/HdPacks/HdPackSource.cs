using System.IO.Compression;

namespace NesCore.HdPacks;

/// <summary>Where a pack's files come from: a folder holding hires.txt, or a .zip with hires.txt at its root or in one subfolder.</summary>
public abstract class HdPackSource : IDisposable
{
    /// <summary>Folder or zip path (for messages).</summary>
    public string Location { get; protected init; } = "";
    /// <summary>Bytes of a file relative to the pack root ('/' or '\' separators), or null if it does not exist.</summary>
    public abstract byte[]? Read(string relPath);
    public virtual void Dispose() { }

    /// <summary>Opens a folder (containing hires.txt) or a zip; null if neither holds a hires.txt.</summary>
    public static HdPackSource? Open(string path)
    {
        if (Directory.Exists(path))
            return File.Exists(Path.Combine(path, "hires.txt")) ? new FolderSource(path) : null;
        if (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return ZipSource.TryOpen(path);
        if (File.Exists(path) && Path.GetFileName(path).Equals("hires.txt", StringComparison.OrdinalIgnoreCase))
            return new FolderSource(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return null;
    }

    sealed class FolderSource : HdPackSource
    {
        readonly string _dir;
        public FolderSource(string dir) { _dir = dir; Location = dir; }
        public override byte[]? Read(string relPath)
        {
            var p = Path.Combine(_dir, relPath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(p)) return File.ReadAllBytes(p);
            // packs authored on Windows may differ in letter case (Android file systems are case-sensitive)
            var dir = Path.GetDirectoryName(p);
            if (dir == null || !Directory.Exists(dir)) return null;
            var name = Path.GetFileName(p);
            foreach (var f in Directory.EnumerateFiles(dir))
                if (string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase)) return File.ReadAllBytes(f);
            return null;
        }
    }

    sealed class ZipSource : HdPackSource
    {
        readonly ZipArchive _zip;
        readonly string _root;
        readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        ZipSource(string path, ZipArchive zip, string root)
        {
            Location = path; _zip = zip; _root = root;
            foreach (var e in zip.Entries) _entries[e.FullName.Replace('\\', '/')] = e;
        }

        public static ZipSource? TryOpen(string path)
        {
            var zip = ZipFile.OpenRead(path);
            ZipArchiveEntry? best = null;
            foreach (var e in zip.Entries)
                if (e.Name.Equals("hires.txt", StringComparison.OrdinalIgnoreCase)
                    && (best == null || e.FullName.Count(c => c == '/') < best.FullName.Count(c => c == '/'))) best = e;
            if (best == null) { zip.Dispose(); return null; }
            string full = best.FullName.Replace('\\', '/');
            return new ZipSource(path, zip, full[..^best.Name.Length]);
        }

        public override byte[]? Read(string relPath)
        {
            if (!_entries.TryGetValue(_root + relPath.Replace('\\', '/'), out var e)) return null;
            lock (_zip)
            {
                using var s = e.Open();
                var ms = new MemoryStream((int)Math.Max(0, e.Length));
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        public override void Dispose() => _zip.Dispose();
    }
}
