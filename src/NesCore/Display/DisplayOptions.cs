using System.Globalization;

namespace NesCore.Display;

public enum AspectMode { Square = 0, Ntsc87 = 1, Stretch43 = 2 }
/// <summary>Picture filter. SharpBilinear (integer prescale + bilinear) is drawn by the GPU renderers; CPU paths approximate it.</summary>
public enum FilterMode { Nearest = 0, Smooth = 1, Scanlines = 2, Crt = 3, Ntsc = 4, SharpBilinear = 5 }
/// <summary>Retro TV set drawn around the picture, with any filter (see <see cref="TvFrame"/>).</summary>
public enum TvFrameStyle { None = 0, WoodConsole = 1, SilverPortable = 2, BlackTv = 3, Arcade = 4 }
/// <summary>
/// Phosphor mask of the CRT filter. A TV frame picks the one its set would have had (<see cref="DisplayGeometry.CrtMaskOf"/>);
/// without a frame it is the aperture grille. The values are the shader's mask parameter.
/// </summary>
public enum CrtMask { ApertureGrille = 0, SlotMask = 1, ShadowMask = 2 }
/// <summary>The CRT filter's mask setting: Auto follows the TV frame's era (<see cref="DisplayGeometry.CrtMaskOf"/>), the others force one.</summary>
public enum CrtMaskChoice { Auto = 0, ApertureGrille = 1, SlotMask = 2, ShadowMask = 3, None = 4 }
/// <summary>The four shades of a monochrome Game Boy picture (the Color's colours come from the game).</summary>
public enum GameBoyPalette { Greyscale = 0, ClassicGreen = 1 }

/// <summary>User-facing display settings (shared by desktop and Android). Treat instances as immutable once handed to a renderer: Clone, edit, replace.</summary>
public sealed class DisplayOptions
{
    public AspectMode Aspect { get; set; } = AspectMode.Square;
    public bool IntegerScaling { get; set; } = true;
    public FilterMode Filter { get; set; } = FilterMode.Nearest;
    /// <summary>Darkness of the darkest part of a scanline, percent 0..100 (Scanlines and CRT filters; 0 = no scanlines).</summary>
    public int ScanlineStrength { get; set; } = 40;
    /// <summary>CRT filter: the glow around bright pixels, percent 0..100 (0 = none; the default 50 is the original look).</summary>
    public int CrtBloom { get; set; } = 50;
    /// <summary>CRT filter: strength of the phosphor mask, percent 0..100 (0 = none; the default 100 is the original look).</summary>
    public int CrtMaskStrength { get; set; } = 100;
    /// <summary>CRT filter: which phosphor mask (Auto = the TV frame's era, the aperture grille without a frame).</summary>
    public CrtMaskChoice CrtMaskType { get; set; } = CrtMaskChoice.Auto;
    /// <summary>NTSC filter: blend the two alternating carrier phases as a CRT viewer perceives them (off = single raw field, stronger dot crawl).</summary>
    public bool NtscMergeFields { get; set; } = true;
    /// <summary>CRT filter: barrel curvature of the tube (GPU renderers only; pointer aiming follows it, see <see cref="DisplayGeometry.ViewToNes"/>).</summary>
    public bool CrtCurvature { get; set; } = true;
    /// <summary>The TV set drawn around the picture (<see cref="TvFrameStyle.None"/> = picture only), with any filter.</summary>
    public TvFrameStyle TvFrame { get; set; } = TvFrameStyle.None;
    /// <summary>TV frame: the glass over the picture (reflections, the inner shadow along the rim). Off = the picture's pixels
    /// untouched inside the opening; the rim around it stays.</summary>
    public bool TvGlass { get; set; } = true;
    /// <summary>Shades of monochrome Game Boy games (on the original Game Boy model; Color games and the Color's compatibility
    /// mode have their own colours).</summary>
    public GameBoyPalette GameBoyPalette { get; set; } = GameBoyPalette.Greyscale;
    public int CropTop { get; set; }
    public int CropBottom { get; set; }
    public int CropLeft { get; set; }
    public int CropRight { get; set; }

    public const int MaxCrop = 16;

    /// <summary>
    /// Size of the console's picture (not a setting: the host's <see cref="ForSource"/> sets it). Every frame buffer the renderers
    /// get is 256x240 with rows of 256 pixels; a smaller console picture (the Game Boy's 160x144) sits in its top-left corner, so
    /// the crop rectangle (<see cref="CropLeft"/>, <see cref="CroppedWidth"/>...) is what tells a renderer which part to show.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore] public int SourceWidth { get; set; } = Ppu.Width;
    [System.Text.Json.Serialization.JsonIgnore] public int SourceHeight { get; set; } = Ppu.Height;
    /// <summary>The picture is the NES's 256x240 (NES-only parts apply: crop, 8:7 pixels, NTSC composite filter).</summary>
    public bool NesSource => SourceWidth == Ppu.Width && SourceHeight == Ppu.Height;

    /// <summary>
    /// These options for a console picture of <paramref name="width"/> x <paramref name="height"/> (top-left of the 256x240 frame).
    /// The NES size returns this instance. Another size gets a copy without crop, with square pixels instead of the NES's 8:7 or
    /// its 4:3 TV stretch (a Game Boy's LCD is 10:9), and the nearest filter instead of the NES composite one (it decodes NES
    /// palette indices).
    /// </summary>
    public DisplayOptions ForSource(int width, int height)
    {
        if (width == Ppu.Width && height == Ppu.Height && NesSource) return this;
        var o = Clone();
        o.SourceWidth = Math.Clamp(width, 1, Ppu.Width); o.SourceHeight = Math.Clamp(height, 1, Ppu.Height);
        if (o.NesSource) return o;
        o.CropTop = o.CropBottom = o.CropLeft = o.CropRight = 0;
        o.Aspect = AspectMode.Square;
        if (o.Filter == FilterMode.Ntsc) o.Filter = FilterMode.Nearest;
        return o;
    }

    public DisplayOptions Clone() => (DisplayOptions)MemberwiseClone();

    /// <summary>Clamps every field into its valid range (call after deserializing).</summary>
    public DisplayOptions Normalize()
    {
        Aspect = Enum.IsDefined(Aspect) ? Aspect : AspectMode.Square;
        Filter = Enum.IsDefined(Filter) ? Filter : FilterMode.Nearest;
        TvFrame = Enum.IsDefined(TvFrame) ? TvFrame : TvFrameStyle.None;
        CrtMaskType = Enum.IsDefined(CrtMaskType) ? CrtMaskType : CrtMaskChoice.Auto;
        GameBoyPalette = Enum.IsDefined(GameBoyPalette) ? GameBoyPalette : GameBoyPalette.Greyscale;
        ScanlineStrength = Math.Clamp(ScanlineStrength, 0, 100);
        CrtBloom = Math.Clamp(CrtBloom, 0, 100);
        CrtMaskStrength = Math.Clamp(CrtMaskStrength, 0, 100);
        CropTop = Math.Clamp(CropTop, 0, MaxCrop); CropBottom = Math.Clamp(CropBottom, 0, MaxCrop);
        CropLeft = Math.Clamp(CropLeft, 0, MaxCrop); CropRight = Math.Clamp(CropRight, 0, MaxCrop);
        return this;
    }

    public int CroppedWidth => SourceWidth - CropLeft - CropRight;
    public int CroppedHeight => SourceHeight - CropTop - CropBottom;

    /// <summary>The TV frame drawn: <see cref="TvFrame"/>, whatever the filter (renderers ask this one).</summary>
    public TvFrameStyle ActiveTvFrame => TvFrame;

    /// <summary>Compact "key=value;..." form (Android SharedPreferences).</summary>
    public string Serialize() => string.Create(CultureInfo.InvariantCulture,
        $"a={(int)Aspect};i={(IntegerScaling ? 1 : 0)};f={(int)Filter};s={ScanlineStrength};t={CropTop};b={CropBottom};l={CropLeft};r={CropRight};m={(NtscMergeFields ? 1 : 0)};c={(CrtCurvature ? 1 : 0)};v={(int)TvFrame};g={(TvGlass ? 1 : 0)};cb={CrtBloom};cm={CrtMaskStrength};ct={(int)CrtMaskType};gp={(int)GameBoyPalette}");

    public static DisplayOptions Parse(string? s, DisplayOptions defaults)
    {
        var o = defaults.Clone();
        if (string.IsNullOrEmpty(s)) return o;
        foreach (var part in s.Split(';'))
        {
            int eq = part.IndexOf('=');
            if (eq < 1 || !int.TryParse(part.AsSpan(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) continue;
            switch (part[..eq])
            {
                case "a": o.Aspect = (AspectMode)v; break;
                case "i": o.IntegerScaling = v != 0; break;
                case "f": o.Filter = (FilterMode)v; break;
                case "s": o.ScanlineStrength = v; break;
                case "t": o.CropTop = v; break;
                case "b": o.CropBottom = v; break;
                case "l": o.CropLeft = v; break;
                case "r": o.CropRight = v; break;
                case "m": o.NtscMergeFields = v != 0; break;
                case "c": o.CrtCurvature = v != 0; break;
                case "v": o.TvFrame = (TvFrameStyle)v; break;
                case "g": o.TvGlass = v != 0; break;
                case "cb": o.CrtBloom = v; break;
                case "cm": o.CrtMaskStrength = v; break;
                case "ct": o.CrtMaskType = (CrtMaskChoice)v; break;
                case "gp": o.GameBoyPalette = (GameBoyPalette)v; break;
            }
        }
        return o.Normalize();
    }
}

public readonly record struct IntRect(int X, int Y, int W, int H)
{
    public int Right => X + W;
    public int Bottom => Y + H;
}

/// <summary>Where the NES image goes inside a view. This is the single source of truth for drawing AND for mapping pointer coordinates back to NES pixels.</summary>
public static class DisplayGeometry
{
    /// <summary>Width of one console pixel relative to its height.</summary>
    public static double PixelAspect(DisplayOptions o) => o.Aspect switch
    {
        AspectMode.Ntsc87 => 8.0 / 7.0,
        AspectMode.Stretch43 => 4.0 / 3.0 * o.SourceHeight / o.SourceWidth, // NES 1.25: the full 256x240 frame fills 4:3
        _ => 1.0,
    };

    /// <summary>Width / height of the displayed (cropped) picture.</summary>
    public static double DisplayAspect(DisplayOptions o) => o.CroppedWidth * PixelAspect(o) / o.CroppedHeight;

    /// <summary>
    /// Destination rectangle of the cropped picture inside a viewW x viewH view (centred, black bars around). With a TV frame
    /// (<see cref="DisplayOptions.ActiveTvFrame"/>) the picture sits in the frame's screen opening (<see cref="TvFrame.Layout"/>).
    /// </summary>
    public static IntRect ComputeDestRect(DisplayOptions o, int viewW, int viewH)
    {
        if (o.ActiveTvFrame != TvFrameStyle.None && TvFrame.Layout(o.ActiveTvFrame, o, viewW, viewH) is { Valid: true } tv) return tv.Picture;
        return FitRect(o, viewW, viewH);
    }

    /// <summary>The picture fitted into a viewW x viewH box (aspect, integer scaling), centred, ignoring any TV frame.</summary>
    public static IntRect FitRect(DisplayOptions o, int viewW, int viewH)
    {
        if (viewW <= 0 || viewH <= 0) return default;
        int h = o.CroppedHeight;
        double lw = o.CroppedWidth * PixelAspect(o);
        double fit = Math.Min(viewW / lw, viewH / (double)h);
        double s = fit;
        if (o.IntegerScaling && fit >= 1) s = Math.Floor(fit);
        int w = Math.Min(viewW, (int)Math.Round(lw * s)), hh = Math.Min(viewH, (int)Math.Round(h * s));
        return new IntRect((viewW - w) / 2, (viewH - hh) / 2, w, hh);
    }

    /// <summary>
    /// Maps a view position to NES frame coordinates (0..255, 0..239, cropping included). Returns false if outside the picture.
    /// <paramref name="crtWarp"/>: the picture is drawn by a GPU renderer with the curved CRT filter; the position goes through
    /// the same barrel warp as the shader (filters.fxh Warp), so a light gun hits what is drawn under the pointer.
    /// </summary>
    public static bool ViewToNes(DisplayOptions o, int viewW, int viewH, double vx, double vy, out int nx, out int ny, bool crtWarp = false)
    {
        var r = ComputeDestRect(o, viewW, viewH);
        nx = ny = 0;
        if (r.W <= 0 || r.H <= 0 || vx < r.X || vy < r.Y || vx >= r.Right || vy >= r.Bottom) return false;
        double u = (vx - r.X) / r.W, v = (vy - r.Y) / r.H;
        if (crtWarp)
        {
            (u, v) = CrtWarp(u, v, CrtWarpAmount);
            if (u < 0 || v < 0 || u >= 1 || v >= 1) return false;
        }
        nx = o.CropLeft + Math.Min(o.CroppedWidth - 1, (int)(u * o.CroppedWidth));
        ny = o.CropTop + Math.Min(o.CroppedHeight - 1, (int)(v * o.CroppedHeight));
        return true;
    }

    /// <summary>The CRT shader's barrel warp (screen 0..1 -> picture 0..1), kept identical to Warp() in Shaders/filters.fxh.</summary>
    public static (double U, double V) CrtWarp(double u, double v, double amount)
    {
        double x = u * 2 - 1, y = v * 2 - 1;
        double wx = x * (1 + y * y * WarpX * amount), wy = y * (1 + x * x * WarpY * amount);
        return (wx * 0.5 + 0.5, wy * 0.5 + 0.5);
    }

    /// <summary>The warp's strength along x (times y squared) and y (times x squared): WARP_X / WARP_Y in filters.fxh.</summary>
    public const double WarpX = 0.031, WarpY = 0.041;

    /// <summary>The curvature the renderers draw the curved CRT picture with (the shader's uParams.y). A TV frame's screen
    /// opening follows the same curve (<see cref="TvFrameLayout.Warp"/>).</summary>
    public const float CrtWarpAmount = 1f;

    /// <summary>True when the picture is drawn curved: the CRT filter with curvature on (GPU renderers).</summary>
    public static bool Curved(DisplayOptions o) => o.Filter == FilterMode.Crt && o.CrtCurvature;

    /// <summary>
    /// The CRT filter's phosphor mask: the one chosen, or for Auto the one of the TV frame's era (70s console: delta-gun shadow
    /// mask; 80s portable: in-line slot mask; 90s TV: Trinitron-style aperture grille; arcade monitor: shadow mask), the
    /// aperture grille without a frame.
    /// </summary>
    public static CrtMask CrtMaskOf(DisplayOptions o) => o.CrtMaskType switch
    {
        CrtMaskChoice.ApertureGrille => CrtMask.ApertureGrille,
        CrtMaskChoice.SlotMask => CrtMask.SlotMask,
        CrtMaskChoice.ShadowMask => CrtMask.ShadowMask,
        _ => o.ActiveTvFrame switch
        {
            TvFrameStyle.WoodConsole or TvFrameStyle.Arcade => CrtMask.ShadowMask,
            TvFrameStyle.SilverPortable => CrtMask.SlotMask,
            _ => CrtMask.ApertureGrille,
        },
    };

    /// <summary>The mask's strength 0..1 (0 for the None choice).</summary>
    public static float CrtMaskAmount(DisplayOptions o) => o.CrtMaskType == CrtMaskChoice.None ? 0 : o.CrtMaskStrength / 100f;
}
