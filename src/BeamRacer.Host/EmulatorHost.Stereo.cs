using System.Runtime.InteropServices;
using NesCore;
using NesCore.Display;
using NesCore.Systems;
using NesCore.Vr;

namespace NesEmu;

// Stereo 3-D in the window and in the VR headset. A Famicom 3D System or Master System 3-D glasses game shows its eyes on
// alternate frames; with a 3-D view chosen (Emulation > 3-D glasses) the window shows the two eyes the core kept
// (IStereoCore) composed like the Virtual Boy's (anaglyph, one eye, side by side, cross-eye), else the console's frames as they
// come. Recordings, movies and netplay always carry the console's own frames. The VR headset gets each eye's picture of any
// stereo core (the Virtual Boy, a glasses game while it drives them) and the shown picture of everything else (VrFeed).
public sealed partial class EmulatorHost
{
    /// <summary>How a 3-D glasses game's eyes show in the window (null: as the console sends them, eyes on alternate frames).</summary>
    public StereoView? GlassesViewSetting { get; private set; }
    /// <summary>The composed eyes of a glasses game (EmuLock / FrontLock).</summary>
    uint[] _glassesPicture = new uint[2 * Ppu.Width * Ppu.Height];
    /// <summary>Size of the composed picture now shown (0 when the console's own frame is shown); written under FrontLock.</summary>
    (int W, int H) _glassesShown;

    /// <summary>The feed of a running VR session (null without one); the emulation thread publishes into it.</summary>
    public volatile VrFeed? VrFeed;
    /// <summary>How the picture is shown, for the headset (written by the VR session from the window's display options).</summary>
    public volatile VrViewInfo? VrView;
    uint[] _vrMono = [];

    /// <summary>Emulation &gt; 3-D glasses: the view of glasses games (null = off). The picture is composed again at once.</summary>
    public void SetGlassesView(StereoView? view)
    {
        lock (EmuLock)
        {
            GlassesViewSetting = view;
            if (_core.IsLoaded) lock (FrontLock) CopyCoreFrame();
        }
    }

    /// <summary>A 3-D glasses game drives its glasses now (Famicom 3D System, Master System 3-D glasses).</summary>
    public bool GlassesActive => (NesActive || SmsActive) && _core is IStereoCore { StereoActive: true };

    /// <summary>Copies the composed eyes into <see cref="Front"/> when a glasses game drives its glasses and a 3-D view is chosen
    /// (call under FrontLock); false otherwise. Side by side goes through the wide path (squeezed into the front, exact in the HD
    /// picture), like the Virtual Boy's.</summary>
    bool CopyGlassesFrame()
    {
        if (GlassesViewSetting is not { } view || !GlassesActive || _core is not IStereoCore s)
        {
            _glassesShown = default;
            return false;
        }
        int h = s.EyeHeight, w = StereoComposer.Width(view, s.EyeWidth);
        if (_glassesPicture.Length < w * h) _glassesPicture = new uint[w * h];
        StereoComposer.Compose(s, view, _glassesPicture);
        _glassesShown = (w, h);
        FrontIdxValid = false;
        if (w > Ppu.Width)
        {
            const int Hw = FrontFrame.MaxWideWidth, Hh = Ppu.Height * FrontFrame.WideScale;
            if (HdFront.Length != Hw * Hh) HdFront = new uint[Hw * Hh];
            FrontFrame.SqueezeWide(_glassesPicture, w, h, MemoryMarshal.Cast<int, uint>(Front.AsSpan()), HdFront);
            HdW = Hw; HdH = Hh; HdScale = FrontFrame.WideScale; HdValid = true; HdIsConsolePicture = true;
        }
        else
        {
            HdValid = false;
            FrontFrame.Copy(_glassesPicture, w, h, Front);
        }
        return true;
    }

    /// <summary>Hands the frame to a running VR session (under FrontLock, after the front was filled): each eye's picture of a
    /// stereo core, else the shown picture, cropped as the window shows it (from the exact HD copy when there is one).</summary>
    void PublishVr()
    {
        var feed = VrFeed;
        if (feed is not { Wanted: true } || !_core.IsLoaded) return;
        var view = VrView ?? VrViewInfo.Default;
        if (_core is IStereoCore { StereoActive: true } s)
        {
            double eyeAspect = s.EyeWidth * view.StereoPixelAspect / Math.Max(1, s.EyeHeight);
            feed.Publish(s.EyePicture(StereoEye.Left), s.EyePicture(StereoEye.Right), s.EyeWidth, s.EyeHeight, eyeAspect);
            return;
        }
        bool hd = HdValid && HdIsConsolePicture && HdW > 0 && HdH > 0;
        // the HD copy is the front's area at its own scale (3x for the Virtual Boy, 320 / 256 across for the Mega Drive)
        int stride = hd ? HdW : Ppu.Width, rows = hd ? HdH : Ppu.Height;
        double sx = stride / (double)Ppu.Width, sy = rows / (double)Ppu.Height;
        int x0 = (int)(view.CropX * sx), y0 = (int)(view.CropY * sy), w = (int)(view.CropW * sx), h = (int)(view.CropH * sy);
        if (w <= 0 || h <= 0 || x0 < 0 || y0 < 0 || x0 + w > stride || y0 + h > rows) return;
        if (_vrMono.Length < w * h) _vrMono = new uint[w * h];
        ReadOnlySpan<uint> src = hd ? HdFront : MemoryMarshal.Cast<int, uint>(Front.AsSpan());
        for (int y = 0; y < h; y++) src.Slice((y0 + y) * stride + x0, w).CopyTo(_vrMono.AsSpan(y * w, w));
        feed.Publish(_vrMono.AsSpan(0, w * h), default, w, h, view.MonoAspect);
    }
}
