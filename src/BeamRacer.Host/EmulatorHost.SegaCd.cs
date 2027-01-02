using MdCore;
using NesCore.Media;
using NesCore.Systems;

namespace NesEmu;

/// <summary>The Sega CD / Mega-CD: opening a disc (a .cue with its tracks, an .iso, a .chd; the other discs of a multi-disc game come
/// with it as media), the BIOS and RAM cartridge settings. The disc runs on the Mega Drive core (<see cref="Md.LoadDiscs"/>).</summary>
public sealed partial class EmulatorHost
{
    /// <summary>The RAM cartridge for the next disc, in KB (0 = none; 8 to 512).</summary>
    public int McdCartRamSetting;

    /// <summary>The disc set of <paramref name="path"/>: an .m3u's discs, a PSP eboot's discs, or the disc and its "(Disc n)" siblings (in order),
    /// with the index of the one opened. The caller owns the opened images.</summary>
    public static (List<CdImage> Discs, List<(string Name, string FileName)> Names, int First) OpenDiscSet(string path)
    {
        if (CdImage.IsPbpName(path))
        {
            // a PSP eboot holds all of a game's discs (CdImage.Pbp.cs)
            var all = CdImage.OpenPbp(path);
            string title = CdImage.PbpTitle(path) ?? Path.GetFileNameWithoutExtension(path);
            var pbpNames = all.Select((d, i) => (all.Count > 1 ? $"{title} (Disc {i + 1})" : title, Path.GetFileName(path))).ToList();
            return (all, pbpNames, 0);
        }
        var files = new List<string>();
        string full = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(full) ?? ".";
        if (Path.GetExtension(path).Equals(".m3u", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var raw in File.ReadLines(path).Take(MediaSet.MaxImages))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                files.Add(MediaSet.PlaylistFile(dir, line, RomFiles.CdExtensions)); // a bare name or a relative path in the list's folder (see MediaSet)
            }
        }
        else
        {
            files.Add(full);
            if (MediaSet.SiblingPattern(Path.GetFileName(full)) is { } pat)
                try
                {
                    foreach (var f in Directory.EnumerateFiles(dir))
                        if (RomFiles.IsCdName(f) && !string.Equals(Path.GetFullPath(f), full, StringComparison.OrdinalIgnoreCase)
                            && MediaSet.SiblingPattern(Path.GetFileName(f)) == pat) files.Add(f);
                }
                catch (IOException) { } // an unreadable folder: just the one disc
                catch (UnauthorizedAccessException) { }
            files.Sort(MediaSet.CompareNames);
        }
        var discs = new List<CdImage>();
        var names = new List<(string, string)>();
        int first = 0;
        try
        {
            foreach (var f in files)
            {
                CdImage d;
                try { d = CdImage.Open(f); }
                catch (Exception e) when (e is IOException or InvalidDataException) { if (string.Equals(f, full, StringComparison.OrdinalIgnoreCase)) throw; continue; } // a bad sibling is left out
                if (string.Equals(f, full, StringComparison.OrdinalIgnoreCase)) first = discs.Count;
                discs.Add(d);
                names.Add((MediaSet.DisplayName(Path.GetFileName(f)), Path.GetFileName(f)));
            }
        }
        catch { foreach (var d in discs) d.Dispose(); throw; }
        if (discs.Count == 0) throw new InvalidDataException($"{Path.GetFileName(path)} names no disc image that could be opened.");
        return (discs, names, first);
    }

    /// <summary>Starts a Sega CD game from its disc (the drive gets the one opened; the set's other discs are in the Media menu).
    /// Throws (<see cref="InvalidDataException"/> for a disc of another console, <see cref="McdBiosMissingException"/>) with
    /// the running game untouched.</summary>
    void InstallMcd(string path, string? ephemeralName = null)
    {
        var (discs, names, first) = OpenDiscSet(path);
        var region = MdRegionSetting;
        bool six = MdSixButtonSetting;
        int cartKb = McdCartRamSetting;
        try
        {
            var identity = discs[0].Identity(); // the game's image: what RetroAchievements and netplay identify it by
            InstallCartCore(Md, () =>
            {
                Md.RegionOverride = region;
                Md.LowPass = MdLowPassSetting;
                Md.Ym.Ladder = MdLadderSetting;
                Md.McdBiosOverride = null; // by the BIOS setting (McdBiosFile.Mode)
                Md.McdCartRamSize = Math.Clamp(cartKb, 0, 512) * 1024;
                Md.LoadDiscs(discs, names, first, path);
                Md.SixButton[0] = Md.SixButton[1] = six;
            }, identity, ephemeralName == null ? path : null, null, ephemeralName, null);
        }
        catch
        {
            if (!ReferenceEquals(Md.Mcd is { Discs.Count: > 0 } running ? running.Discs[0] : null, discs[0])) foreach (var d in discs) d.Dispose();
            throw;
        }
    }

    /// <summary>The running Sega CD, or null.</summary>
    public MegaCd? Mcd => MdActive ? Md.Mcd : null;
}
