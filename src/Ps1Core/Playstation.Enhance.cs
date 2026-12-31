namespace Ps1Core;

// The picture enhancements (Psx.Enhance.cs) as the hosts set them: Settings > PlayStation, the libretro core options.
public sealed partial class Playstation
{
    [NonState] bool _precise, _perspective, _subpixel;

    /// <summary>Precise geometry: the GTE's vertices kept in floating point and used by the GPU (less wobble and jitter).
    /// Picture only; off by default.</summary>
    public bool PreciseGeometry
    {
        get => _precise;
        set { _precise = value; Apply(); }
    }

    /// <summary>Perspective-correct texture mapping and shading on polygons with a precise depth (needs precise geometry).</summary>
    public bool PerspectiveCorrect
    {
        get => _perspective;
        set { _perspective = value; Apply(); }
    }

    /// <summary>Subpixel rasterising: precise vertices keep their fractions instead of snapping to whole pixels (needs
    /// precise geometry).</summary>
    public bool SubpixelRaster
    {
        get => _subpixel;
        set { _subpixel = value; Apply(); }
    }

    void Apply() => Machine.SetEnhancements(_precise, _perspective, _subpixel);
}
