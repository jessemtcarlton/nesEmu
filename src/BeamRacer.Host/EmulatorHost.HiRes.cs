using NesCore;
using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

// High-resolution Mode 7 and rotation (Enhancements.HiResAffine, NesCore.Systems.IHiResPictureCore) and the PlayStation's
// internal resolution: the core's own picture at 2-8 times its resolution, shown through the HD picture in place of the
// console's (the front keeps the console's picture: filters that draw it, thumbnails, the video recorder); and a core's
// widescreen picture (IWidePictureCore), shown wider.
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

    /// <summary>Under FrontLock: a wide-picture core's (the PlayStation's) high-resolution picture of the last frame
    /// (<paramref name="w"/> x <paramref name="h"/> at the console's resolution) into the HD picture, laid out as
    /// <see cref="FrontFrame.CopyWide"/> lays out its own picture at the scale. False when it has none.</summary>
    bool PublishHiResWide(IConsoleCore c, int w, int h)
    {
        if (c is not IHiResPictureCore hr || hr.HiResFrame is not { } picture) return false;
        int s = hr.HiResScale, hw = hr.HiResWidth, hh = FrontFrame.HdRows(h) * s;
        if (s < 2 || hw != w * s || hr.HiResHeight != h * s) return false;
        if (HdFront.Length != hw * hh) HdFront = new uint[hw * hh];
        if (FrontFrame.CopyHiResWide(picture, hw, h * s, s, HdFront) != hh) return false;
        HdW = hw; HdH = hh; HdScale = hh / Ppu.Height; HdValid = true; HdIsConsolePicture = true;
        return true;
    }

    /// <summary>How many times as wide as the console's the running picture is shown (a PlayStation game in widescreen: 4/3).</summary>
    public double PictureWiden => _core is IWidePictureCore wc && !NesActive ? wc.PictureWiden : 1;
}
