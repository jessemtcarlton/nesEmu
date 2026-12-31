using Android.Graphics;
using Android.Runtime;
using Java.Nio;
using NesCore;
using NesCore.Display;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>
/// High-resolution Mode 7 and rotation (Enhancements.HiResAffine, NesCore.Systems.IHiResPictureCore), as the desktop host shows
/// them (BeamRacer.Host/EmulatorHost.HiRes.cs): the core's own picture at 2-4 times its resolution into the HD picture buffer,
/// drawn in place of the console's picture (the picture buffer keeps the console's: filters, the video recorder).
/// </summary>
public sealed unsafe partial class EmulatorHost
{
    /// <summary>ConvertCoreFrame (under EmuLock): the running core's high-resolution picture of the last frame
    /// (<paramref name="w"/> x <paramref name="h"/> at the console's resolution) into the HD picture buffer. False when it has none.</summary>
    bool ConvertHiRes(int w, int h)
    {
        if (_core is not IHiResPictureCore hr || hr.HiResFrame is not { } picture) return false;
        int s = hr.HiResScale, hw = Ppu.Width * s, hh = Ppu.Height * s, n = hw * hh;
        if (hr.HiResWidth != w * s || hr.HiResHeight != h * s) return false;
        if (_hdTmp.Length != n) _hdTmp = new uint[n];
        if (!FrontFrame.PlaceHiRes(picture, hr.HiResWidth, hr.HiResHeight, s, _hdTmp)) return false;
        if (_hdBuf == null || _hdW != hw || _hdH != hh)
        {
            _hdBuf = ByteBuffer.AllocateDirect(n * 4)!;
            _hdBuf.Order(ByteOrder.NativeOrder()!);
            _hdPix = (uint*)JNIEnv.GetDirectBufferAddress(_hdBuf.Handle);
            var old = _hdBmp;
            _hdBmp = Bitmap.CreateBitmap(hw, hh, Bitmap.Config.Argb8888!)!;
            old?.Recycle();
            _hdW = hw; _hdH = hh;
        }
        _hdScale = s;
        uint* d = _hdPix;
        for (int i = 0; i < n; i++) d[i] = Swap(_hdTmp[i]);
        _hdNarrow = w < Ppu.Width || h < Ppu.Height ? (hr.HiResWidth, hr.HiResHeight) : (0, 0);
        _hdIsConsole = true;
        _hdValid = true;
        return true;
    }

    /// <summary>ConvertCoreFrame (under EmuLock): a wide-picture core's (the PlayStation's) high-resolution picture of the last
    /// frame (<paramref name="w"/> x <paramref name="h"/> at the console's resolution) into the HD picture buffer, laid out as
    /// ConvertConsoleHd lays out the console's own at the scale. False when it has none.</summary>
    bool ConvertHiResWide(int w, int h)
    {
        if (_core is not IHiResPictureCore hr || hr.HiResFrame is not { } picture) return false;
        int s = hr.HiResScale, hw = hr.HiResWidth, hh = FrontFrame.HdRows(h) * s, n = hw * hh;
        if (s < 2 || hw != w * s || hr.HiResHeight != h * s) return false;
        if (_hdTmp.Length != n) _hdTmp = new uint[n];
        if (FrontFrame.CopyHiResWide(picture, hw, h * s, s, _hdTmp) != hh) return false;
        if (_hdBuf == null || _hdW != hw || _hdH != hh)
        {
            _hdBuf = ByteBuffer.AllocateDirect(n * 4)!;
            _hdBuf.Order(ByteOrder.NativeOrder()!);
            _hdPix = (uint*)JNIEnv.GetDirectBufferAddress(_hdBuf.Handle);
            var old = _hdBmp;
            _hdBmp = Bitmap.CreateBitmap(hw, hh, Bitmap.Config.Argb8888!)!;
            old?.Recycle();
            _hdW = hw; _hdH = hh;
        }
        _hdScale = hh / Ppu.Height;
        uint* d = _hdPix;
        for (int i = 0; i < n; i++) d[i] = Swap(_hdTmp[i]);
        _hdIsConsole = true;
        _hdValid = true;
        return true;
    }

    /// <summary>How many times as wide as the console's the running picture is shown (a PlayStation game in widescreen: 4/3).</summary>
    public double PictureWiden => _core is IWidePictureCore wc && !NesActive ? wc.PictureWiden : 1;
}
