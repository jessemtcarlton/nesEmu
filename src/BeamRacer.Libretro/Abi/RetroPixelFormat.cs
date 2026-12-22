namespace BeamRacer.Libretro.Abi;

/// <summary>Pixel formats of the video callback (libretro.h <c>enum retro_pixel_format</c>).</summary>
public enum RetroPixelFormat
{
    /// <summary>0RGB1555, the default until a core asks for another.</summary>
    Rgb1555 = 0,
    Xrgb8888 = 1,
    Rgb565 = 2,
}
