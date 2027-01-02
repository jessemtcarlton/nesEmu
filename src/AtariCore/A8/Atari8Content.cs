using System.IO.Compression;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace AtariCore;

/// <summary>
/// What an Atari 400/800/XL/XE file opens as: a disk or tape with the other images of its set (a zip's images, or "(Disk n of
/// m)" files next to it), or one program or cartridge file (a patch applied). <see cref="Image"/> is what RetroAchievements
/// and netplay use: the first disk's or the file's bytes. A "disk" that holds no disk header but a cartridge's size (the No-Intro
/// set names some 8 KB cartridges .atx) opens as the cartridge. A zip of KryoFlux track files ("NN.S.raw") opens as the disk it
/// holds (<see cref="AtariFlux"/>).
/// </summary>
public sealed record Atari8Content(string FileName, byte[] Data, MediaSet? Media)
{
    public byte[] Image => Media is { Count: > 0 } m ? m[0].Data : Data;

    /// <summary>What the apps tell the user about the file's set (a zip cut by its budget or its image count); empty when none.</summary>
    public IReadOnlyList<string> Problems => Media?.Problems ?? [];

    /// <summary>The largest KryoFlux track file read (a track of five turns is about 250 KB).</summary>
    const int MaxFluxTrackBytes = 4 << 20;

    static readonly string[] MediaExtensions = [.. Atari8.DiskExtensions, .. Atari8.TapeExtensions];
    static readonly string[] Others = [.. Atari8.ProgramExtensions, .. Atari8.CartExtensions];

    public static Atari8Content Open(byte[] file, string path, byte[]? patch = null, bool siblings = true)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(path);
        if (RomFiles.IsArchive(file)) return OpenZip(RomFiles.AsZip(file), path, patch); // a 7z is read as the same files in a zip
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (MediaExtensions.Contains(ext) && !Atari8.LooksLikeCart(file))
        {
            var set = siblings && File.Exists(path) ? MediaSet.Open(path, MediaExtensions) : new MediaSet([new MediaImage(MediaSet.DisplayName(path), Path.GetFileName(path), file)]);
            return new Atari8Content(Path.GetFileName(path), [], set);
        }
        if (patch != null) file = RomPatcher.Apply(file, patch);
        return new Atari8Content(Path.GetFileName(path), file, null);
    }

    static Atari8Content OpenZip(byte[] zip, string path, byte[]? patch)
    {
        using var za = new ZipArchive(new MemoryStream(zip, false), ZipArchiveMode.Read);
        var entries = za.Entries.Where(e => e.Length > 0 && !RomPatcher.IsPatchName(e.Name)).ToList();
        string Ext(ZipArchiveEntry e) => Path.GetExtension(e.Name).ToLowerInvariant();
        if (AtariFlux.LooksLikeDump(entries.Select(e => e.FullName)))
        {
            // a KryoFlux dump of one disk: its side-0 track files decoded into a track image
            var files = new List<(int, int, byte[])>();
            foreach (var e in entries)
                if (KryoFluxStream.IsTrackName(e.FullName, out int track, out int side) && side == 0 && e.Length <= MaxFluxTrackBytes)
                    files.Add((track, side, ZipLimits.ReadAll(e, MaxFluxTrackBytes)));
            var atx = AtariFlux.ToAtx(files) ?? throw new InvalidDataException("This flux dump holds no Atari 810 (single density) sectors");
            string name = Path.GetFileNameWithoutExtension(path) + ".atx";
            return new Atari8Content(name, [], new MediaSet([new MediaImage(MediaSet.DisplayName(name), name, atx) { ReadOnly = true }]));
        }
        var media = entries.Where(e => MediaExtensions.Contains(Ext(e))).OrderBy(e => e.FullName, Comparer<string>.Create(MediaSet.CompareNames)).ToList();
        if (media.Count > 0)
        {
            // the set reads the zip's disks once (within the zip budget); the first is what says whether this is a cartridge
            var set = new MediaSet();
            MediaSet.AddBytes(set, zip, Path.GetFileName(path), MediaExtensions);
            if (set.Count > 0 && !Atari8.LooksLikeCart(set[0].Data))
                return new Atari8Content(media[0].Name, [], set);
            entries = [media[0]];
        }
        var main = entries.Where(e => Others.Contains(Ext(e)) || media.Contains(e)).FirstOrDefault()
            ?? entries.OrderByDescending(e => e.Length).FirstOrDefault()
            ?? throw new InvalidDataException("The zip holds no files");
        var data = ZipLimits.ReadAll(main, ZipLimits.MaxRomBytes);
        if (patch == null && za.Entries.FirstOrDefault(e => RomPatcher.IsPatchName(e.Name)) is { } pe) patch = ZipLimits.ReadAll(pe, ZipLimits.MaxRomBytes);
        if (patch != null) data = RomPatcher.Apply(data, patch);
        return new Atari8Content(Path.GetFileNameWithoutExtension(path) + Path.GetExtension(main.Name), data, null);
    }

    /// <summary>"(Europe)", "(PAL)" or a European country in a name says PAL.</summary>
    public static bool IsPalName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var tag in (string[])["(Europe", "(PAL", "(Germany", "(UK", "(France", "(Italy", "(Spain", "(Sweden", "(Netherlands", "(Australia", " PAL"])
            if (name.Contains(tag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Loads this content into a machine (which powers on).</summary>
    public void LoadInto(Atari8 machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        machine.Load(Media is { Count: > 0 } m ? m[0].FileName : FileName, Data, Media);
    }
}
