using NesCore.Systems;

namespace Ps1Core;

// The picture enhancements (Psx.Enhance.cs) as the hosts set them: Settings > PlayStation, the libretro core options. The
// larger picture of a higher internal resolution is shown through the hosts' HD picture (IHiResPictureCore), and widescreen
// asks them to show the picture 4/3 as wide (IWidePictureCore).
public sealed partial class Playstation : IHiResPictureCore, IWidePictureCore
{
    [NonState] PictureOptions _picture = new();
    [NonState] int _scaleLimit = PictureOptions.MaxScale;

    /// <summary>All the enhancements at once (each property below sets one of them).</summary>
    public PictureOptions Picture
    {
        get => _picture;
        set { _picture = value ?? new PictureOptions(); Apply(); }
    }

    /// <summary>The highest internal resolution this host allows (Android: 4); a higher <see cref="RenderScale"/> is held to it.</summary>
    public int ScaleLimit
    {
        get => _scaleLimit;
        set { _scaleLimit = Math.Clamp(value, 1, PictureOptions.MaxScale); Apply(); }
    }

    /// <summary>Precise geometry: the GTE's vertices kept in floating point and used by the GPU (less wobble and jitter).
    /// Picture only; off by default.</summary>
    public bool PreciseGeometry
    {
        get => _picture.PreciseGeometry;
        set => Picture = _picture with { PreciseGeometry = value };
    }

    /// <summary>Perspective-correct texture mapping and shading on polygons with a precise depth (needs precise geometry).</summary>
    public bool PerspectiveCorrect
    {
        get => _picture.PerspectiveCorrect;
        set => Picture = _picture with { PerspectiveCorrect = value };
    }

    /// <summary>Subpixel rasterising: precise vertices keep their fractions instead of snapping to whole pixels (needs
    /// precise geometry).</summary>
    public bool SubpixelRaster
    {
        get => _picture.SubpixelRaster;
        set => Picture = _picture with { SubpixelRaster = value };
    }

    /// <summary>The internal resolution asked for, 1-8 (the one drawn may be lower: <see cref="ScaleLimit"/>, memory;
    /// <see cref="HiResScale"/> is the one drawn).</summary>
    public int RenderScale
    {
        get => _picture.Scale;
        set => Picture = _picture with { Scale = Math.Clamp(value, 1, PictureOptions.MaxScale) };
    }

    /// <summary>True colour: no dithering, 8 bits per colour channel in the enhanced picture.</summary>
    public bool TrueColour
    {
        get => _picture.TrueColour;
        set => Picture = _picture with { TrueColour = value };
    }

    /// <summary>Widescreen (16:9) from precise vertices (needs precise geometry).</summary>
    public bool Widescreen
    {
        get => _picture.Widescreen;
        set => Picture = _picture with { Widescreen = value };
    }

    /// <summary>Bilinear texture filtering in the enhanced picture.</summary>
    public bool TextureFilter
    {
        get => _picture.TextureFilter;
        set => Picture = _picture with { TextureFilter = value };
    }

    /// <summary>With texture filtering: 2D sprites keep the console's nearest sampling.</summary>
    public bool Sharp2D
    {
        get => _picture.Sharp2D;
        set => Picture = _picture with { Sharp2D = value };
    }

    void Apply() => Machine.SetEnhancements(_picture, _scaleLimit);

    /// <inheritdoc/>
    public uint[]? HiResFrame => Machine.Gpu.HdFrame;

    /// <inheritdoc/>
    public int HiResWidth => Machine.Gpu.FrameWidth * Machine.Gpu.Scale;

    /// <inheritdoc/>
    public int HiResHeight => Machine.Gpu.FrameHeight * Machine.Gpu.Scale;

    /// <inheritdoc/>
    public int HiResScale => Machine.Gpu.Scale;

    /// <inheritdoc/>
    public double PictureWiden => Machine.Gpu.WidescreenOn ? 4.0 / 3.0 : 1;
}
