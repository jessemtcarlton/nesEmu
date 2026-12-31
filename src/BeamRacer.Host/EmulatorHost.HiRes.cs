using NesCore;
using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

// High-resolution Mode 7 and rotation (Enhancements.HiResAffine, NesCore.Systems.IHiResPictureCore): the core's own picture at
// 2-4 times its resolution, shown through the HD picture in place of the console's (the front keeps the console's picture:
// filters that draw it, thumbnails, the video recorder).
public sealed partial class EmulatorHost
{
    /// <summary>Under FrontLock, from <see cref="CopyShownFrame"/>: the running core's high-resolution picture of the last frame
    /// (<paramref name="w"/> x <paramref name="h"/> at the console's resolution) into the HD picture. False when it has none.</summary>
    bool PublishHiRes(IConsoleCore c, int w, int h)
    {
        if (c is not IHiResPictureCore hr || hr.HiResFrame is not { } picture) return false;
        int s = hr.HiResScale, hw = Ppu.Width * s, hh = Ppu.Height * s;
        if (hr.HiResWidth != w * s || hr.HiResHeight != h * s) return false;
        if (HdFront.Length != hw * hh) HdFront = new uint[hw * hh];
        if (!FrontFrame.PlaceHiRes(picture, hr.HiResWidth, hr.HiResHeight, s, HdFront)) return false;
        HdW = hw; HdH = hh; HdScale = s; HdValid = true; HdIsConsolePicture = true;
        HdShownNarrow = w < Ppu.Width || h < Ppu.Height ? (hr.HiResWidth, hr.HiResHeight) : (0, 0);
        return true;
    }
}
