using System.IO.Compression;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace MsxCore;

/// <summary>
/// What a file holds for the MSX, the way the apps and the tests open it: a cartridge (.rom / .mx1 / .mx2 / .ri), a tape (.cas)
/// or a disk set (.dsk; a zip of several disks is a set), a zip's first such entry, and the region its name says.
/// </summary>
public sealed class MsxContent
{
    public string FileName = "";
    public byte[] Data = [];
    public MediaSet? Media;

    static readonly string[] Known = [.. Msx.CartridgeExtensions, .. Msx.TapeExtensions, .. Msx.DiskExtensions];

    /// <summary>The bytes the game is known by (netplay, achievements): the cartridge or tape, or the first disk.</summary>
    public byte[] Image => Data;

    /// <summary>What the apps tell the user about the file's images (a zip cut by its budget or its disk count); empty when none.</summary>
    public IReadOnlyList<string> Problems => Media?.Problems ?? [];

    /// <summary>Opens <paramref name="data"/> (the file at <paramref name="path"/>; a disk also takes its "(Disk n of m)"
    /// siblings), with a patch applied to a cartridge (<paramref name="patch"/>, or a patch file inside the zip).</summary>
    public static MsxContent Open(byte[] data, string path, byte[]? patch = null, bool siblings = true)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(path);
        MsxContent c;
        if (RomFiles.IsArchive(data))
        {
            data = RomFiles.AsZip(data); // a 7z is read as the same files in a zip
            using var za = new ZipArchive(new MemoryStream(data, false), ZipArchiveMode.Read);
            var budget = new ZipBudget(ZipLimits.MaxZipBytes);
            // the entries are scanned first: a zip's first cartridge (or tape) is its content, and then its disks are ignored, so
            // they are neither read nor reported; the entries share one byte budget (see ZipBudget)
            var disks = new List<ZipArchiveEntry>();
            ZipArchiveEntry? cart = null;
            foreach (var e in za.Entries.OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase))
            {
                if (e.Length <= 0) continue;
                if (patch == null && RomPatcher.IsPatchName(e.Name)) { patch = ZipLimits.ReadAll(e, ZipLimits.MaxRomBytes); continue; }
                string ext = Path.GetExtension(e.Name).ToLowerInvariant();
                if (!Known.Contains(ext)) continue;
                if (Msx.DiskExtensions.Contains(ext)) disks.Add(e);
                else cart ??= e;
            }
            string? cut = null; // what the budget or the disk count left out: the set says so (the user is told)
            var cartBytes = cart == null ? null : budget.Read(cart, MediaImage.MaxBytes);
            if (cart != null && cartBytes != null) c = new MsxContent { FileName = cart.Name, Data = cartBytes };
            else
            {
                if (cart != null) cut = $"the cartridge {cart.Name} is larger than the zip's {ZipLimits.MaxZipBytes >> 20} MB";
                var images = new List<MediaImage>();
                foreach (var e in disks)
                {
                    if (images.Count == ZipLimits.MaxZipImages) { cut ??= $"a zip takes at most {ZipLimits.MaxZipImages} disks"; continue; }
                    var bytes = budget.Read(e, MediaImage.MaxBytes);
                    if (bytes == null)
                    {
                        cut ??= $"the images of a zip hold at most {ZipLimits.MaxZipBytes >> 20} MB together";
                        break; // the budget is full: nothing after this entry fits either
                    }
                    images.Add(new MediaImage(Path.GetFileNameWithoutExtension(e.Name), e.Name, bytes));
                }
                if (images.Count == 0)
                {
                    if (cut != null) throw new InvalidDataException($"The zip's MSX images were not read ({cut}).");
                    throw new InvalidDataException("The zip holds no MSX cartridge, tape or disk");
                }
                var set = new MediaSet(images);
                if (cut != null) set.AddProblem($"Only the first {images.Count} disks of {Path.GetFileName(path)} were read ({cut}).");
                c = new MsxContent { FileName = images[0].FileName, Data = images[0].Data, Media = set };
            }
        }
        else
        {
            c = new MsxContent { FileName = Path.GetFileName(path), Data = data };
            if (siblings && Msx.DiskExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()) && File.Exists(path))
            {
                var set = MediaSet.Open(path, Msx.DiskExtensions);
                if (set.Count > 1) c.Media = set;
            }
        }
        if (patch != null && c.Media == null && !Msx.TapeExtensions.Contains(Path.GetExtension(c.FileName).ToLowerInvariant()))
            c.Data = RomPatcher.Apply(c.Data, patch);
        return c;
    }

    /// <summary>The original ROMs found in the library folders (NesCore.Firmware.FirmwareIndex): an MSX2 main ROM before an MSX
    /// one (an MSX2 runs MSX games too), the SUB-ROM of the same model, and the disk ROM; null without a main ROM.</summary>
    public static MsxRoms? LibraryRoms()
    {
        var lib = NesCore.Firmware.FirmwareIndex.Current;
        var main = lib.Pick("msx", "main", "MSX2", "MSX", "MSX2+");
        if (main == null || NesCore.Firmware.FirmwareIndex.Read(main) is not { } m) return null;
        var sub = main.Variant == "MSX" ? null : lib.ReadPick("msx", "sub", main.Variant);
        return new MsxRoms(m, sub, lib.ReadPick("msx", "disk"));
    }

    /// <summary>The user's original ROMs: the main ROM (32 KB), the MSX2 SUB-ROM (16 KB) and a disk ROM (16 KB), each a file or a
    /// zip holding one file of that size; null without a valid main ROM.</summary>
    public static MsxRoms? ReadRoms(string? main, string? sub, string? disk)
    {
        static byte[]? One(string? path, int size)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                var b = File.ReadAllBytes(path);
                if (RomFiles.IsArchive(b))
                {
                    b = RomFiles.AsZip(b);
                    using var za = new ZipArchive(new MemoryStream(b, false), ZipArchiveMode.Read);
                    var e = za.Entries.FirstOrDefault(x => x.Length == size);
                    return e == null ? null : ZipLimits.ReadAll(e, size);
                }
                return b.Length == size ? b : null;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
        }
        var m = One(main, 0x8000);
        return m == null ? null : new MsxRoms(m, One(sub, 0x4000), One(disk, 0x4000));
    }

    /// <summary>The region a No-Intro name says: Europe-only games 50 Hz with the international keyboard, the USA's 60 Hz with it,
    /// the rest (most MSX games) Japanese, 60 Hz.</summary>
    public static (MsxRegion region, bool pal) RegionOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        bool jp = name.Contains("Japan", StringComparison.OrdinalIgnoreCase);
        if (!jp && name.Contains("(Europe", StringComparison.OrdinalIgnoreCase)) return (MsxRegion.Europe, true);
        if (!jp && (name.Contains("USA", StringComparison.OrdinalIgnoreCase) || name.Contains("Brazil", StringComparison.OrdinalIgnoreCase))) return (MsxRegion.Usa, false);
        if (!jp && name.Contains("Europe", StringComparison.OrdinalIgnoreCase)) return (MsxRegion.Europe, false);
        return (MsxRegion.Japan, false);
    }

    /// <summary>Loads it into a machine.</summary>
    public void LoadInto(Msx m)
    {
        ArgumentNullException.ThrowIfNull(m);
        m.Load(FileName, Data, Media);
    }
}
