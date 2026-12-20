namespace BeamRacer.Sdk;

/// <summary>
/// How a platform's picture is shown. The core hands over plain 0xAARRGGBB pixels (<see cref="IPlatformCore.VideoBuffer"/>);
/// the app scales, filters and frames them like a built-in system's.
/// <para>Picture sizes the app shows: up to 256 x 240 as they are; 320 wide (shown in the width of 256, as the Mega Drive's wide
/// mode); 512 wide (a double-resolution line, as the Super NES's hi-res); up to 480 lines (double-resolution, interlaced). Any
/// other size stops the game with a message naming it. The size may change from frame to frame.</para>
/// </summary>
public sealed record DisplayInfo
{
    /// <summary>The shape of a pixel.</summary>
    public PixelShape Pixels { get; init; } = PixelShape.Square;

    /// <summary>Which kind of frame goes around the picture.</summary>
    public FrameFamily Frame { get; init; } = FrameFamily.Television;

    /// <summary>The picture was made for a cathode-ray tube: the Scanlines and CRT filters apply. False (an LCD platform): they
    /// show as the nearest-neighbour filter.</summary>
    public bool CrtFilters { get; init; } = true;

    /// <summary>The games were made for a screen turned on its side (a vertical arcade monitor); a hint for the user, who turns
    /// the picture with View &gt; Rotation. The app does not turn it by itself.</summary>
    public bool Vertical { get; init; }
}
