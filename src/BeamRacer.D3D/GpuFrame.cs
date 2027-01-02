using NesCore;
using NesCore.Display;

namespace NesEmu.Controls;

/// <summary>What one draw needs: options, the frame and (optionally) the CPU-decoded NTSC image, overlay and HUD.</summary>
public sealed class GpuFrame
{
    public DisplayOptions Options = new();
    /// <summary>256x240 0x00RRGGBB.</summary>
    public uint[] Frame = new uint[Ppu.Width * Ppu.Height];
    /// <summary>HD pack picture (0xFFRRGGBB, HdW x HdH = 256*HdScale x 240*HdScale; HdW 320 for a Mega Drive 320-pixel picture) replacing <see cref="Frame"/>, or null.</summary>
    public uint[]? Hd;
    public int HdW, HdH, HdScale;
    /// <summary>The signal stage's picture (0xFFRRGGBB, SignalW x SignalH: the cropped picture, about 2.7 columns per console pixel
    /// and one row per line, not turned) when Options.Signal is not RGB, or null.</summary>
    public uint[]? Signal;
    public int SignalW, SignalH;
    /// <summary>Premultiplied overlay at view resolution (OverlayW x OverlayH = the view size), or null.</summary>
    public uint[]? Overlay;
    public int OverlayW, OverlayH;
    public bool OverlayChanged;
    /// <summary>Premultiplied HUD image drawn at (4, 4), or null.</summary>
    public uint[]? Hud;
    public int HudW, HudH;
    /// <summary>HUD position in view pixels (4, 4 at 96 DPI, scaled with the view's DPI).</summary>
    public int HudX = 4, HudY = 4;
    public bool HudChanged;
    /// <summary>TV frame (premultiplied, TvFrameW x TvFrameH = the view size) blended over the picture, or null (NesCore TvFrame).</summary>
    public uint[]? TvFrame;
    public int TvFrameW, TvFrameH;
    /// <summary>Identifies the TV frame's pixels: the texture is uploaded again only when this changes.</summary>
    public int TvFrameVersion;
    /// <summary>The slowdown indicator drawn over the TV frame (view pixels), or W = 0 (without a frame it is painted into the picture).</summary>
    public IntRect Alert;
}
