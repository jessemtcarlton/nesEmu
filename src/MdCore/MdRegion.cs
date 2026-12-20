namespace MdCore;

/// <summary>The three Mega Drive consoles a game can find itself on: Japanese NTSC, American NTSC (Genesis), European PAL.</summary>
public enum MdRegion
{
    Japan,
    Usa,
    Europe,
}

/// <summary>Picks the console for a game ("Auto" region): the region its file name names when the header allows it (a No-Intro
/// "(Europe)" release gets the PAL console), else the header's first of USA, Japan, Europe. A game whose header allows only one
/// region always gets that one, so region-locked games start.</summary>
public static class MdRegions
{
    public static MdRegion Pick(int headerBits, string? fileName)
    {
        bool j = headerBits == 0 || (headerBits & MdCartridge.RegionJapan) != 0;
        bool u = headerBits == 0 || (headerBits & MdCartridge.RegionAmericas) != 0;
        bool e = headerBits == 0 || (headerBits & (MdCartridge.RegionEurope | MdCartridge.RegionAsia)) != 0;
        string n = fileName == null ? "" : Path.GetFileNameWithoutExtension(fileName);
        bool Named(string tag) => n.Contains(tag, StringComparison.OrdinalIgnoreCase);
        if (n.Length > 0)
        {
            bool nu = Named("USA") || Named("(U)") || Named("Brazil"), nj = Named("Japan") || Named("(J)"),
                ne = Named("Europe") || Named("(E)") || Named("Australia");
            if (nu && u) return MdRegion.Usa;
            if (nj && j && !nu) return MdRegion.Japan;
            if (ne && e && !nu && !nj) return MdRegion.Europe;
        }
        if (u) return MdRegion.Usa;
        if (j) return MdRegion.Japan;
        return MdRegion.Europe;
    }

    /// <summary>The name shown in settings and the OSD.</summary>
    public static string Name(MdRegion r) => r switch
    {
        MdRegion.Japan => "Japan",
        MdRegion.Usa => "USA",
        _ => "Europe",
    };
}
