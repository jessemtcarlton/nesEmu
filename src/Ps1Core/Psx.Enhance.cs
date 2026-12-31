namespace Ps1Core;

// The optional picture enhancements (all off by default: off is the real console). They change only what is shown: the
// CPU, the GTE, RAM and the VRAM the CPU can read back stay exactly as on the console (Gpu.Enhance.cs keeps the enhanced
// picture in a VRAM of its own), so netplay, movies and RetroAchievements hardcore are not affected by them.
public sealed partial class Psx
{
    /// <summary>The precise-geometry tables (null while that enhancement is off).</summary>
    [NonState] public Pgxp? Pgxp;

    /// <summary>Precise geometry is on.</summary>
    public bool PreciseGeometry => Pgxp != null;

    /// <summary>Turns the enhancements on or off (any time between instructions). <paramref name="precise"/>: the GTE's
    /// vertices kept in floating point and followed to the GPU (Pgxp.cs), snapped to whole pixels unless
    /// <paramref name="subpixel"/>; <paramref name="perspective"/>: textures and shading of polygons whose three vertices have a
    /// precise depth interpolated perspective-correctly. The last two need the first.</summary>
    public void SetEnhancements(bool precise, bool perspective, bool subpixel)
    {
        if (precise && Pgxp == null) Pgxp = new Pgxp();
        else if (!precise) Pgxp = null;
        Cpu.Pg = Pgxp;
        Cpu.Gte.Pg = Pgxp;
        Gpu.SetEnhancements(Pgxp, precise && perspective, precise && subpixel);
    }
}
