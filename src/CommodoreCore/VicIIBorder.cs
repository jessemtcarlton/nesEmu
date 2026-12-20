namespace CommodoreCore;

/// <summary>How much of the VIC-II's picture <see cref="VicII.FrameBuffer"/> holds.</summary>
public enum VicIIBorder
{
    /// <summary>Everything the chip shows outside the blanking intervals (404 x 284 on the 6569, 412 x 234 on the 6567R56A,
    /// 420 x 235 on the 6567R8).</summary>
    Full,
    /// <summary>The part a television of the day showed: 384 pixels wide (32 pixels of border each side of the 320-pixel
    /// display window), 272 lines on PAL, all 234 / 235 unblanked lines on NTSC.</summary>
    Normal,
    /// <summary>The 320 x 200 display window only.</summary>
    Cropped,
}
