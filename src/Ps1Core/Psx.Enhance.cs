namespace Ps1Core;

// The optional picture enhancements (all off by default: off is the real console). They change only what is shown: the
// CPU, the GTE, RAM and the VRAM the CPU can read back stay exactly as on the console (Gpu.Enhance.cs keeps the enhanced
// picture in a VRAM of its own), so netplay, movies and RetroAchievements hardcore are not affected by them.
public sealed partial class Psx
{
    /// <summary>The precise-geometry tables (null while that enhancement is off).</summary>
    [NonState] public Pgxp? Pgxp;

    /// <summary>The enhancements as last set (<see cref="SetEnhancements(PictureOptions, int)"/>).</summary>
    [NonState] public PictureOptions Picture = new();

    /// <summary>Precise geometry is on.</summary>
    public bool PreciseGeometry => Pgxp != null;

    /// <summary>Turns precise geometry, perspective correction and subpixel rasterising on or off (the rest as they are).</summary>
    public void SetEnhancements(bool precise, bool perspective, bool subpixel) =>
        SetEnhancements(Picture with { PreciseGeometry = precise, PerspectiveCorrect = perspective, SubpixelRaster = subpixel });

    /// <summary>Turns the enhancements on or off (any time between instructions). The scale is held to
    /// <paramref name="scaleLimit"/> (Android: 4) and to what this process's memory allows (<see cref="Gpu.AllowedScale"/>);
    /// perspective correction, subpixel rasterising and widescreen need precise geometry.</summary>
    public void SetEnhancements(PictureOptions o, int scaleLimit = PictureOptions.MaxScale)
    {
        ArgumentNullException.ThrowIfNull(o);
        Picture = o;
        bool precise = o.PreciseGeometry;
        if (precise && Pgxp == null) Pgxp = new Pgxp();
        else if (!precise) Pgxp = null;
        Cpu.Pg = Pgxp;
        Cpu.Gte.Pg = Pgxp;
        int scale = Gpu.AllowedScale(Math.Clamp(o.Scale, 1, Math.Clamp(scaleLimit, 1, PictureOptions.MaxScale)));
        Gpu.SetEnhancements(Pgxp, o.Any, precise && o.PerspectiveCorrect, precise && o.SubpixelRaster, scale, o.TrueColour,
            precise && o.Widescreen, o.TextureFilter, o.Sharp2D);
    }
}
