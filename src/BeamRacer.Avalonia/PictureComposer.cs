using NesCore;
using NesCore.Display;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The CPU picture path (no window types, so the headless selftest runs it too): the host's last frame copied out under
/// <see cref="EmulatorHost.FrontLock"/>, the HD picture when one is shown (Super NES hi-res, HD packs, wide Mega Drive modes),
/// the shared CPU filters (<see cref="FrameFilter"/>: scanlines, CRT, NTSC, sharp bilinear, rotation) and the destination
/// rectangle from <see cref="DisplayGeometry"/> (integer scaling, the console's pixel aspect). The drawing API scales the
/// result: nearest unless <see cref="Smooth"/>.
/// </summary>
sealed class PictureComposer
{
    readonly FrameFilter _filter = new();
    readonly uint[] _frame = new uint[Ppu.Width * Ppu.Height];
    readonly ushort[] _idx = new ushort[Ppu.Width * Ppu.Height];
    uint[] _hd = [];
    uint[] _hdTurned = [];
    int _phase;
    bool _idxValid;

    /// <summary>The pixels to draw (0xFFRRGGBB), <see cref="Stride"/> per row.</summary>
    public uint[] Pixels { get; private set; } = [];
    public int Stride { get; private set; }
    /// <summary>Rows in <see cref="Pixels"/>.</summary>
    public int Rows { get; private set; }
    /// <summary>The part of <see cref="Pixels"/> to show.</summary>
    public IntRect Source { get; private set; }
    /// <summary>Where it goes in the view, in device pixels.</summary>
    public IntRect Dest { get; private set; }
    /// <summary>Scale smoothly (bilinear) instead of nearest.</summary>
    public bool Smooth { get; private set; }

    /// <summary>Composes the running game's picture for a view of <paramref name="viewW"/> x <paramref name="viewH"/> device pixels.
    /// False when no game is loaded or the view is empty.</summary>
    public bool Compose(EmulatorHost host, DisplayOptions o, int viewW, int viewH)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(o);
        if (!host.IsLoaded || viewW <= 0 || viewH <= 0) return false;
        bool ntsc = o.WantsNesIndices;
        if (host.NesActive) host.Nes.Ppu.CaptureIndices = ntsc || host.VideoWantsIndices; // zero cost for every other signal
        int hdScale, hdW = 0, hdH = 0;
        lock (host.FrontLock)
        {
            Buffer.BlockCopy(host.Front, 0, _frame, 0, _frame.Length * 4);
            hdScale = host.HdShownWith(o) ? host.HdScale : 0;
            if (hdScale > 0)
            {
                hdW = host.HdW; hdH = host.HdH;
                if (_hd.Length != hdW * hdH) _hd = new uint[hdW * hdH];
                Buffer.BlockCopy(host.HdFront, 0, _hd, 0, _hd.Length * 4);
            }
            _idxValid = ntsc && hdScale == 0 && host.FrontIdxValid;
            if (_idxValid) { Buffer.BlockCopy(host.FrontIdx, 0, _idx, 0, _idx.Length * 2); _phase = host.FrontPhase; }
            _filter.Frame = host.FrontFrameNumber;
        }
        _filter.Timing = host.SignalTiming;
        var dest = DisplayGeometry.ComputeDestRect(o, viewW, viewH);
        Dest = dest;
        if (hdScale > 0)
        {
            // the HD picture: HdW / 256 texels per front pixel across, the HD scale down
            var (hx, hy, hw, hh) = (o.CropLeft * hdW / Ppu.Width, o.CropTop * hdScale, o.CroppedWidth * hdW / Ppu.Width, o.CroppedHeight * hdScale);
            uint[] hpx = _hd;
            int bw = hdW, bh = hdH;
            if (o.QuarterTurns != 0)
            {
                if (_hdTurned.Length < hw * hh) _hdTurned = new uint[hw * hh];
                (bw, bh) = FrameFilter.Turn(_hd, hdW, hx, hy, hw, hh, o.QuarterTurns, _hdTurned);
                hpx = _hdTurned; (hx, hy, hw, hh) = (0, 0, bw, bh);
            }
            bool exact = dest.W == hw && dest.H == hh;
            Set(hpx, bw, bh, new IntRect(hx, hy, hw, hh), !(exact || o.Filter == FilterMode.Nearest && dest.H % hh == 0 && dest.W % hw == 0));
            return true;
        }
        int k = Math.Max(o.Filter == FilterMode.SharpBilinear ? 1 : 2, (int)DisplayGeometry.LineScale(o, dest));
        if (o.NeedsCpuPass && _filter.Apply(o, _frame, _idxValid ? _idx : null, _phase, k))
        {
            bool exact = dest.W == _filter.OutW && dest.H == _filter.OutH;
            // a decoded signal's columns are scaled smoothly on the plain screen too
            Set(_filter.Output, _filter.OutW, _filter.OutH, new IntRect(0, 0, _filter.OutW, _filter.OutH), !exact && (o.Filter != FilterMode.Nearest || o.SignalActive));
            return true;
        }
        Set(_frame, Ppu.Width, Ppu.Height, new IntRect(o.CropLeft, o.CropTop, o.CroppedWidth, o.CroppedHeight), o.Filter == FilterMode.Smooth);
        return true;
    }

    void Set(uint[] px, int stride, int rows, IntRect src, bool smooth)
    {
        Pixels = px; Stride = stride; Rows = rows; Source = src; Smooth = smooth;
    }

    /// <summary>FNV-1a of the shown part of the picture (the selftest's frame hash).</summary>
    public ulong SourceHash()
    {
        ulong h = 14695981039346656037UL;
        var s = Source;
        for (int y = s.Y; y < s.Y + s.H; y++)
            for (int x = s.X; x < s.X + s.W; x++)
            {
                h ^= Pixels[y * Stride + x] & 0xFFFFFFu;
                h *= 1099511628211UL;
            }
        return h;
    }
}
