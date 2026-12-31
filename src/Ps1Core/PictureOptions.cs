namespace Ps1Core;

/// <summary>
/// The PlayStation's optional picture enhancements (Psx.Enhance.cs; all off by default: off is the console's picture). Every one
/// changes only the picture: the CPU, the GTE, RAM, the real VRAM and the registers are the same with them on or off.
/// </summary>
public sealed record PictureOptions
{
    /// <summary>The highest internal resolution (8 times the console's: an enhanced VRAM of 8192 x 4096).</summary>
    public const int MaxScale = 8;

    /// <summary>The GTE's vertices kept in floating point and followed to the GPU (Pgxp.cs).</summary>
    public bool PreciseGeometry { get; init; }

    /// <summary>Textures and shading of polygons whose vertices have a precise depth interpolated perspective-correctly (needs
    /// <see cref="PreciseGeometry"/>).</summary>
    public bool PerspectiveCorrect { get; init; }

    /// <summary>Precise vertices keep their fractions instead of snapping to the console's pixels (needs <see cref="PreciseGeometry"/>).</summary>
    public bool SubpixelRaster { get; init; }

    /// <summary>The internal resolution: 1 (the console's) to <see cref="MaxScale"/> times the console's in each direction.</summary>
    public int Scale { get; init; } = 1;

    /// <summary>True colour: no dithering, and 8 bits per colour channel kept in the enhanced picture (else the console's
    /// 15-bit look, dithered as the game asks).</summary>
    public bool TrueColour { get; init; }

    /// <summary>Widescreen (16:9): 3D drawn from precise vertices is narrowed by 3/4 about the projection's centre, and the
    /// picture is shown 4/3 as wide (needs <see cref="PreciseGeometry"/>).</summary>
    public bool Widescreen { get; init; }

    /// <summary>Bilinear texture filtering in the enhanced picture.</summary>
    public bool TextureFilter { get; init; }

    /// <summary>With <see cref="TextureFilter"/>: 2D sprites and screen-aligned 2D textures keep the console's nearest sampling.</summary>
    public bool Sharp2D { get; init; } = true;

    /// <summary>Whether any enhancement needs the enhanced VRAM.</summary>
    public bool Any => PreciseGeometry || Scale > 1 || TrueColour || TextureFilter;
}
