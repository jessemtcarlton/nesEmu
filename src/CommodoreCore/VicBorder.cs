namespace CommodoreCore;

/// <summary>How much of the VIC's raster <see cref="Vic6560.FrameBuffer"/> holds.</summary>
public enum VicBorder
{
    /// <summary>Every cycle of every line, blanking included (shown black): 65 x 4 by 261 (6560) or 71 x 4 by 312 (6561).</summary>
    Full,
    /// <summary>The part of the picture a television shows: 210 x 233 (6560) or 233 x 284 (6561), border included.</summary>
    Normal,
    /// <summary>Only the default 22 x 23 character screen the KERNAL sets up (176 x 184), at the default origin of the model.</summary>
    Cropped,
}
