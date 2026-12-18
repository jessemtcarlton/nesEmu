using System.IO.Compression;

namespace NesCore.HdPacks;

/// <summary>Where a pack's files come from: a folder holding hires.txt, or a .zip with hires.txt at its root or in one subfolder.</summary>
public abstract class HdPackSource : IDisposable
{
    /// <summary>Folder or zip path (for messages).</summary>
    public string Location { get; protected init; } = "";
    /// <summary>Bytes of a file relative to the pack root ('/' or '\' separators), or null if it does not exist.</summary>
    public abstract byte[]? Read(string relPath);
    public virtual void Dispose() => GC.SuppressFinalize(this);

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
        /// <summary>Largest file read from a pack zip (images and music; a 4x pack's biggest PNGs are a few MB).</summary>
        const int MaxEntryBytes = 256 << 20;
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
            try
            {
                ZipArchiveEntry? best = null;
                foreach (var e in zip.Entries)
                    if (e.Name.Equals("hires.txt", StringComparison.OrdinalIgnoreCase)
                        && (best == null || e.FullName.Count(c => c == '/') < best.FullName.Count(c => c == '/'))) best = e;
                if (best == null) { zip.Dispose(); return null; }
                string full = best.FullName.Replace('\\', '/');
                return new ZipSource(path, zip, full[..^best.Name.Length]);
            }
            catch { zip.Dispose(); throw; } // a corrupt central directory: do not leave the file open
        }

        public override byte[]? Read(string relPath)
        {
            if (!_entries.TryGetValue(_root + relPath.Replace('\\', '/'), out var e)) return null;
            lock (_zip)
            {
                // the sizes in a zip header are claims, not facts: refuse absurd entries instead of allocating them
                return ZipLimits.ReadAll(e, MaxEntryBytes);
            }
        }

        public override void Dispose() { _zip.Dispose(); base.Dispose(); }
    }
}
