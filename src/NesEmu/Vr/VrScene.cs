using NesCore.Display;
using NesCore.Vr;

namespace NesEmu.Vr;

/// <summary>What the headset shows: the game's pictures (<see cref="Feed"/>), the placement settings and the TV frame image with
/// where its picture goes. Written and read on the VR thread (the feed is the emulation thread's way in).</summary>
sealed class VrScene
{
    public VrFeed Feed { get; } = new();
    public VrSettings Settings { get; set; } = new();
    /// <summary>The TV or handheld frame around the picture (premultiplied 0xAARRGGBB), or null.</summary>
    public TvFrameImage? FrameImage { get; set; }
    /// <summary>The picture's rectangle inside <see cref="FrameImage"/>.</summary>
    public IntRect FramePicture { get; set; }
    /// <summary>Changes when <see cref="FrameImage"/> does (the frame is uploaded once per version).</summary>
    public long FrameVersion { get; set; }
}
