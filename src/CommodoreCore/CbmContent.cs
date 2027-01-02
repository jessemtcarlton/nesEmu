using System.IO.Compression;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace CommodoreCore;

/// <summary>
/// What a VIC-20 / C64 file opens as: the main file (a cartridge, a program, or the first disk / tape), the other ROM files of
/// a multi-chip VIC-20 cartridge zip, and the disks / tapes of its set (a zip's images, or "(Disk n of m)" files next to it).
/// <see cref="Image"/> is what RetroAchievements hashes and netplay compares: the main file's bytes.
/// </summary>
public sealed record CbmContent(string FileName, byte[] Data, List<(string Name, byte[] Data)> Others, MediaSet? Media)
{
    public byte[] Image => Media is { Count: > 0 } m ? m[0].Data : Data;

    /// <summary>What the apps tell the user about the file (the set cut by its budget or its image count, the cartridge files cut by
    /// the zip budget); empty when all was read.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    static readonly string[] Programs = [".prg", ".p00", ".t64"];
    static readonly string[] Carts = [".crt", ".a0", ".b0", ".20", ".40", ".60", ".70", ".80", ".bin", ".rom"];
    static string[] MediaExtensions => [.. CbmMachine.DiskExtensions, .. CbmMachine.TapeExtensions.Where(e => e != ".t64")];

    /// <summary>Opens a file's bytes (<paramref name="path"/> for its name and siblings; null: no siblings), a patch applied to a
    /// cartridge or program.</summary>
    public static CbmContent Open(byte[] file, string path, byte[]? patch = null, bool siblings = true)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(path);
        if (RomFiles.IsArchive(file)) return OpenZip(RomFiles.AsZip(file), path, patch); // a 7z is read as the same files in a zip
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (MediaExtensions.Contains(ext))
        {
            var set = siblings && File.Exists(path) ? MediaSet.Open(path, MediaExtensions) : new MediaSet([new MediaImage(MediaSet.DisplayName(path), Path.GetFileName(path), file)]);
            return new CbmContent(Path.GetFileName(path), [], [], set) { Problems = set.Problems };
        }
        if (patch != null) file = RomPatcher.Apply(file, patch);
        return new CbmContent(Path.GetFileName(path), file, [], null);
    }

    static CbmContent OpenZip(byte[] zip, string path, byte[]? patch)
    {
        using var za = new ZipArchive(new MemoryStream(zip, false), ZipArchiveMode.Read);
        var entries = za.Entries.Where(e => e.Length > 0 && !RomPatcher.IsPatchName(e.Name)).ToList();
        string Ext(ZipArchiveEntry e) => Path.GetExtension(e.Name).ToLowerInvariant();
        var media = entries.Where(e => MediaExtensions.Contains(Ext(e))).ToList();
        if (media.Count > 0)
        {
            var set = new MediaSet();
            MediaSet.AddBytes(set, zip, Path.GetFileName(path), MediaExtensions);
            return new CbmContent(media.OrderBy(e => e.FullName, Comparer<string>.Create(MediaSet.CompareNames)).First().Name, [], [], set) { Problems = set.Problems };
        }
        var main = entries.FirstOrDefault(e => Programs.Contains(Ext(e)))
            ?? entries.Where(e => Carts.Contains(Ext(e))).OrderBy(e => Array.IndexOf(Carts, Ext(e))).FirstOrDefault()
            ?? entries.OrderByDescending(e => e.Length).FirstOrDefault()
            ?? throw new InvalidDataException("The zip holds no files");
        var data = ZipLimits.ReadAll(main, ZipLimits.MaxRomBytes);
        if (patch == null && entries.FirstOrDefault(e => RomPatcher.IsPatchName(e.Name)) is { } pe) patch = ZipLimits.ReadAll(pe, ZipLimits.MaxRomBytes);
        if (patch != null) data = RomPatcher.Apply(data, patch);
        var others = new List<(string, byte[])>();
        var problems = new List<string>();
        var budget = new ZipBudget(ZipLimits.MaxZipBytes);
        foreach (var e in entries)
        {
            if (e == main || !Carts.Contains(Ext(e))) continue;
            // the extra cartridges share one byte budget (see ZipBudget): the rest of the zip is not read, and the user is told
            var bytes = budget.Read(e, ZipLimits.MaxRomBytes);
            if (bytes == null)
            {
                problems.Add($"Only part of {Path.GetFileName(path)} was read: its cartridge files are over the zip's {ZipLimits.MaxZipBytes >> 20} MB budget, so the rest were not read.");
                break;
            }
            others.Add((e.Name, bytes));
        }
        // the zip's name carries the tags ("(SYS 32592)") its files may not
        string name = Path.GetFileNameWithoutExtension(path) + Path.GetExtension(main.Name);
        return new CbmContent(name, data, others, null) { Problems = problems };
    }

    /// <summary>The PAL / NTSC choice for a file: "(Europe)", "(PAL)" or a European country in its name says PAL.</summary>
    public static bool IsPalName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var tag in (string[])["(Europe", "(PAL", "(Germany", "(UK", "(France", "(Italy", "(Spain", "(Sweden", "(Netherlands", "(Australia", "(Denmark", "(Finland", "(Norway", " PAL"])
            if (name.Contains(tag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Loads this content into a machine (which powers on).</summary>
    public void LoadInto(CbmMachine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        machine.Load(Media is { Count: > 0 } m ? m[0].FileName : FileName, Data, Others, Media);
    }
}
