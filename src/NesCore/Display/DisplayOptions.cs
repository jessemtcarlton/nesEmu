using System.Globalization;
using NesCore.Systems;

namespace NesCore.Display;

public enum AspectMode { Square = 0, Ntsc87 = 1, Stretch43 = 2 }
/// <summary>
/// The screen stage: how the picture (the console's RGB, or the decoded TV signal of <see cref="SignalMode"/>) is drawn on the
/// screen. SharpBilinear (integer prescale + bilinear) is drawn by the GPU renderers; CPU paths approximate it. <see cref="FilterMode.Ntsc"/>
/// is the old composite choice of settings made before the signal stage: <see cref="DisplayOptions.Normalize"/> turns it into
/// <see cref="SignalMode.Composite"/> with <see cref="FilterMode.Nearest"/>, and no renderer sees it.
/// </summary>
public enum FilterMode { Nearest = 0, Smooth = 1, Scanlines = 2, Crt = 3, Ntsc = 4, SharpBilinear = 5 }
/// <summary>
/// The signal stage: the cable between the console and the TV, run before the screen stage (<see cref="FilterMode"/>). Rgb is
/// the console's pixels untouched; S-Video carries luma and chroma on separate wires (soft colour, no crosstalk); Composite
/// puts both on one wire (colour bleed, rainbow fringes, dot crawl); RF adds the aerial's noise and softness on top.
/// </summary>
public enum SignalMode { Rgb = 0, SVideo = 1, Composite = 2, Rf = 3 }
/// <summary>
/// Retro TV set (or handheld console) drawn around the picture, with any filter (see <see cref="TvFrame"/>). The handhelds
/// (5..7) are our own designs that evoke the portable consoles of the late 80s to early 2000s; see TvFrame.Handheld.cs.
/// <see cref="PlatformFrame"/> is a plugin platform's own frame (TvFrame.Platform.cs): picked by <see cref="SystemFrames.For"/>, never a
/// setting.
/// </summary>
public enum TvFrameStyle { None = 0, WoodConsole = 1, SilverPortable = 2, BlackTv = 3, Arcade = 4, HandheldBrick = 5, HandheldPocket = 6, HandheldWide = 7, PlatformFrame = 8, HandheldTiny = 9 }
/// <summary>
/// The frame around a handheld system's game (Game Boy, Color, Advance, Pokémon Mini): Auto is the handheld that matches the system
/// (<see cref="SystemFrames.For"/>), SameAsTv follows <see cref="DisplayOptions.TvFrame"/> as a home console does.
/// </summary>
public enum HandheldFrameChoice { Auto = 0, None = 1, SameAsTv = 2, Brick = 3, Pocket = 4, Wide = 5, Tiny = 6 }
/// <summary>Plastic of the pocket and wide handheld frames (the grey brick keeps its grey). The clear ones show the insides.</summary>
public enum HandheldShell { Indigo = 0, Red = 1, SeaBlue = 2, Yellow = 3, Lime = 4, ClearPurple = 5, ClearSmoke = 6 }
/// <summary>
/// Phosphor mask of the CRT filter. A TV frame picks the one its set would have had (<see cref="DisplayGeometry.CrtMaskOf"/>);
/// without a frame it is the aperture grille. The values are the shader's mask parameter.
/// </summary>
public enum CrtMask { ApertureGrille = 0, SlotMask = 1, ShadowMask = 2 }
/// <summary>The CRT filter's mask setting: Auto follows the TV frame's era (<see cref="DisplayGeometry.CrtMaskOf"/>), the others force one.</summary>
public enum CrtMaskChoice { Auto = 0, ApertureGrille = 1, SlotMask = 2, ShadowMask = 3, None = 4 }
/// <summary>
/// Turn of the picture on the screen, clockwise. Arcade games made for a monitor mounted on its side ("tate") draw their
/// picture lying down: turning it a quarter shows it upright. The values are quarter turns.
/// </summary>
public enum PictureRotation { None = 0, Cw90 = 1, Cw180 = 2, Cw270 = 3 }
/// <summary>
/// How the emulated CRT is mounted (Scanlines and CRT filters): Horizontal is a TV or monitor standing normally, its scanlines
/// running across the screen; Vertical is a monitor on its side, as in a vertical arcade cabinet, its scanlines, phosphor mask
/// and curvature turned a quarter, so the beam sweeps up and down the screen.
/// </summary>
public enum TubeOrientation { Horizontal = 0, Vertical = 1 }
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
    /// <summary>The signal stage (<see cref="SignalMode"/>): RGB, S-Video, composite or RF, decoded before the screen stage draws it.</summary>
    public SignalMode Signal { get; set; } = SignalMode.Rgb;
    /// <summary>Signal stage: blend the two alternating carrier phases as a CRT viewer perceives them (off = single raw field, stronger dot crawl).</summary>
    public bool NtscMergeFields { get; set; } = true;
    /// <summary>Signal stage (S-Video, composite, RF): the TV's tint knob, degrees -45..45 (0 = as decoded).</summary>
    public int SignalHue { get; set; }
    /// <summary>Signal stage: the TV's colour knob, percent 0..200 (100 = as decoded).</summary>
    public int SignalSaturation { get; set; } = 100;
    /// <summary>Signal stage: the TV's sharpness knob, percent 0..100: how much fine luma detail (and with it the carrier, the dot
    /// crawl) passes the luma notch. 50 is the original composite look.</summary>
    public int SignalSharpness { get; set; } = 50;
    /// <summary>The signal stage changes the picture (any signal but RGB).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool SignalActive => Signal != SignalMode.Rgb;
    /// <summary>The NES's own composite signal is decoded from the PPU's palette indices (composite and RF of the NES picture).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool WantsNesIndices => Signal is SignalMode.Composite or SignalMode.Rf && System == ConsoleSystem.Nes && NesSource;
    /// <summary>The screen stage draws scanlines (Scanlines or CRT).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool ScanlineScreen => Filter is FilterMode.Scanlines or FilterMode.Crt;
    /// <summary>The picture needs a CPU pass before a plain scaler can draw it (<see cref="FrameFilter.Apply"/>): a TV signal, the
    /// scanline screens, sharp bilinear's prescale or a turn.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool NeedsCpuPass =>
        SignalActive || Filter is FilterMode.Scanlines or FilterMode.Crt or FilterMode.Ntsc or FilterMode.SharpBilinear || QuarterTurns != 0;
    /// <summary>
    /// These options with the old composite screen choice (<see cref="FilterMode.Ntsc"/>, settings made before the signal stage)
    /// read as <see cref="Normalize"/> reads it: the composite signal on the plain screen. Itself when it is not that choice.
    /// </summary>
    public DisplayOptions WithSignalStage()
    {
        if (Filter != FilterMode.Ntsc) return this;
        var o = Clone();
        o.Filter = FilterMode.Nearest;
        o.Signal = SignalMode.Composite;
        return o;
    }
    /// <summary>CRT filter: barrel curvature of the tube (GPU renderers only; pointer aiming follows it, see <see cref="DisplayGeometry.ViewToNes"/>).</summary>
    public bool CrtCurvature { get; set; } = true;
    /// <summary>The TV set drawn around the picture (<see cref="TvFrameStyle.None"/> = picture only), with any filter.</summary>
    public TvFrameStyle TvFrame { get; set; } = TvFrameStyle.None;
    /// <summary>TV frame: the glass over the picture (reflections, the inner shadow along the rim). Off = the picture's pixels
    /// untouched inside the opening; the rim around it stays.</summary>
    public bool TvGlass { get; set; } = true;
    /// <summary>Turn of the picture, clockwise (before scaling: aspect, integer scaling, TV frame, pointer aiming and screenshots
    /// follow it). A quarter turn shows a game made for a vertical arcade monitor upright.</summary>
    public PictureRotation Rotation { get; set; } = PictureRotation.None;
    /// <summary>The emulated tube's mounting (Scanlines and CRT filters): Vertical turns the scanlines, the phosphor mask and the
    /// curvature a quarter. With <see cref="Rotation"/> a quarter turn too, a tate game looks as on a vertical arcade monitor:
    /// one scanline per emulated line, running along the picture's long side.</summary>
    public TubeOrientation Tube { get; set; } = TubeOrientation.Horizontal;
    /// <summary>The frame around handheld systems' games (<see cref="SystemFrames.For"/>; home consoles use <see cref="TvFrame"/>).</summary>
    public HandheldFrameChoice HandheldFrame { get; set; } = HandheldFrameChoice.Auto;
    /// <summary>Colour of the pocket and wide handheld frames' plastic.</summary>
    public HandheldShell HandheldShell { get; set; } = HandheldShell.Indigo;
    /// <summary>Handheld frames: a backlit colour LCD (brighter, finer grid) instead of the unlit reflective one. The grey brick's
    /// screen is always the unlit reflective kind.</summary>
    public bool HandheldBacklight { get; set; }
    /// <summary>Shades of monochrome Game Boy games (on the original Game Boy model; Color games and the Color's compatibility
    /// mode have their own colours).</summary>
    public GameBoyPalette GameBoyPalette { get; set; } = GameBoyPalette.Greyscale;
    public int CropTop { get; set; }
    public int CropBottom { get; set; }
    public int CropLeft { get; set; }
    public int CropRight { get; set; }

    public const int MaxCrop = 16;

    /// <summary>
    /// Size of the console's picture (not a setting: the host's <see cref="ForSource(int, int, ConsoleSystem)"/> sets it). Every frame buffer the renderers
    /// get is 256x240 with rows of 256 pixels; a smaller console picture (the Game Boy's 160x144) sits in its top-left corner, so
    /// the crop rectangle (<see cref="CropLeft"/>, <see cref="CroppedWidth"/>...) is what tells a renderer which part to show.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore] public int SourceWidth { get; set; } = Ppu.Width;
    [System.Text.Json.Serialization.JsonIgnore] public int SourceHeight { get; set; } = Ppu.Height;
    /// <summary>The console whose picture this is (not a setting: <see cref="ForSource(int, int, ConsoleSystem)"/> sets it): picks
    /// the frame (<see cref="SystemFrames.For"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public ConsoleSystem System { get; set; } = ConsoleSystem.Nes;
    /// <summary>The picture is the NES's 256x240 (NES-only parts apply: crop, 8:7 pixels, the composite signal from palette indices).</summary>
    public bool NesSource => SourceWidth == Ppu.Width && SourceHeight == Ppu.Height && SourceStretch == 1;
    /// <summary>Console pixels per front-buffer pixel across (not a setting: <see cref="ForSystem"/> sets it). 1, except for a
    /// picture wider than the 256-pixel front buffer (the Virtual Boy's 384 or 768): it is squeezed into it
    /// (<see cref="FrontFrame.SqueezeWide"/>) and drawn this much wider again (<see cref="DisplayGeometry.PixelAspect"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public double SourceStretch { get; set; } = 1;

    /// <summary>
    /// These options for a console picture of <paramref name="width"/> x <paramref name="height"/> (top-left of the 256x240 frame),
    /// the system guessed from the size when it changed (160x144 Game Boy, 240x160 Game Boy Advance, else the NES); hosts that
    /// know the running system call <see cref="ForSource(int, int, ConsoleSystem)"/>.
    /// </summary>
    public DisplayOptions ForSource(int width, int height) =>
        ForSource(width, height, width == SourceWidth && height == SourceHeight ? System : SystemFrames.GuessSystem(width, height));

    /// <summary>
    /// These options for <paramref name="system"/>'s picture of <paramref name="width"/> x <paramref name="height"/> (top-left of
    /// the 256x240 frame). The NES's own options return this instance. Another size gets a copy without crop, with square pixels
    /// instead of the NES's 8:7 or its 4:3 TV stretch (a Game Boy's LCD is 10:9); its TV signal goes through the RGB encoder
    /// (<see cref="RgbSignal"/>). Under a handheld frame the LCD replaces the tube and its cable: the Scanlines and CRT filters
    /// draw as Nearest and the signal is RGB (the frame lays the LCD's pixel grid over the picture instead).
    /// </summary>
    public DisplayOptions ForSource(int width, int height, ConsoleSystem system)
    {
        if (Filter == FilterMode.Ntsc) return WithSignalStage().ForSource(width, height, system);
        width = Math.Clamp(width, 1, Ppu.Width); height = Math.Clamp(height, 1, Ppu.Height);
        bool nes = width == Ppu.Width && height == Ppu.Height;
        if (nes && NesSource && System == system && !LcdReplacesFilter(this)) return this;
        var o = Clone();
        o.SourceWidth = width; o.SourceHeight = height; o.System = system; o.SourceStretch = 1;
        if (!nes)
        {
            o.CropTop = o.CropBottom = o.CropLeft = o.CropRight = 0;
            o.Aspect = AspectMode.Square;
        }
        if (LcdReplacesFilter(o)) LcdReplaces(o);
        return o;
    }

    /// <summary>Under a handheld frame the LCD replaces the tube and its cable: no scanlines, CRT or TV signal.</summary>
    static bool LcdReplacesFilter(DisplayOptions o) =>
        Display.TvFrame.IsHandheld(o.ActiveTvFrame) && (o.Filter is FilterMode.Scanlines or FilterMode.Crt || o.SignalActive);

    static void LcdReplaces(DisplayOptions o)
    {
        if (o.Filter is FilterMode.Scanlines or FilterMode.Crt) o.Filter = FilterMode.Nearest;
        o.Signal = SignalMode.Rgb;
    }

    /// <summary>These options with the picture shown <paramref name="widen"/> times as wide (a core's widescreen picture,
    /// <see cref="Systems.IWidePictureCore"/>); this instance itself when <paramref name="widen"/> is 1 or less.</summary>
    public DisplayOptions Widened(double widen)
    {
        if (!(widen > 1)) return this;
        var o = Clone();
        o.SourceStretch *= Math.Min(widen, 2);
        return o;
    }

    /// <summary>A copy that draws no frame at all (TV or handheld): captures of the picture alone, recordings of the console's pixels.</summary>
    public DisplayOptions WithoutFrame()
    {
        var o = Clone();
        o.TvFrame = TvFrameStyle.None; o.HandheldFrame = HandheldFrameChoice.None;
        return o;
    }

    /// <summary>
    /// These options for the running console's picture of <paramref name="width"/> x <paramref name="height"/>. The NES and the
    /// Game Boy as <see cref="ForSource(int, int, ConsoleSystem)"/>. The Super NES is shown at its low-resolution size (256 x 224 or 239; a hi-res or
    /// interlaced frame is a 2x picture of it, see <see cref="FrontFrame.CopyHalf"/>) with the user's aspect choice, which means for
    /// it what it means for the NES (both draw 256-pixel lines with 8:7 pixels for a 4:3 TV), but no crop (its 224 lines are the
    /// picture already); its TV signal goes through the RGB encoder. The Game Boy family, the Advance included, gets the
    /// handheld frame <see cref="SystemFrames.For"/> picks for it. The Virtual Boy's 384 / 768-pixel lines and the Game &amp; Watch's
    /// 288 are squeezed into the 256-pixel front (<see cref="SourceStretch"/>).
    /// </summary>
    public DisplayOptions ForSystem(Systems.ConsoleSystem system, int width, int height)
    {
        if (Filter == FilterMode.Ntsc) return WithSignalStage().ForSystem(system, width, height);
        if (width > Ppu.Width && system is Systems.ConsoleSystem.Nes or Systems.ConsoleSystem.MasterSystem)
        {
            // a 3-D glasses game's two eyes side by side (StereoComposer): squeezed into the front like the Virtual Boy's, each
            // eye keeping the console's pixel shape; no crop (it would cut one eye only); the signal through the RGB encoder
            var o = Clone();
            o.System = system;
            o.SourceWidth = Ppu.Width;
            o.SourceHeight = Math.Clamp(height, 1, Ppu.Height);
            o.SourceStretch = Math.Min(width, FrontFrame.MaxWideWidth) / (double)Ppu.Width;
            o.CropTop = o.CropBottom = o.CropLeft = o.CropRight = 0;
            return o;
        }
        switch (system)
        {
            case Systems.ConsoleSystem.Sg1000:
            case Systems.ConsoleSystem.MasterSystem:
            {
                // 256-pixel lines with 8:7 pixels like the NES: the user's aspect choice, no crop (192, 224 or 240 lines of picture)
                var o = Clone();
                o.System = system;
                o.SourceWidth = Math.Clamp(width, 1, Ppu.Width);
                o.SourceHeight = Math.Clamp(height, 1, Ppu.Height);
                o.SourceStretch = 1;
                o.CropTop = o.CropBottom = o.CropLeft = o.CropRight = 0;
                return o;
            }
            case Systems.ConsoleSystem.VirtualBoy:
            case Systems.ConsoleSystem.GameAndWatch:
            {
                // 384x224 (one eye, square pixels) or 768x224 (both eyes side by side), the Game & Watch's 288x152 segment grid:
                // squeezed into the 256-pixel front buffer (FrontFrame.SqueezeWide) and drawn wide again; the host shows the exact
                // pixels from its 3x HD picture. The Virtual Boy is a tabletop console: the TV frame setting applies; the Game &
                // Watch a handheld without a frame of its own (SystemFrames). No crop, no NTSC filter (that decodes NES palette
                // indices).
                var o = Clone();
                o.System = system;
                o.SourceWidth = Math.Clamp(width, 1, Ppu.Width);
                o.SourceHeight = Math.Clamp(height, 1, Ppu.Height);
                o.SourceStretch = width > Ppu.Width ? Math.Min(width, FrontFrame.MaxWideWidth) / (double)Ppu.Width : 1;
                o.CropTop = o.CropBottom = o.CropLeft = o.CropRight = 0;
                o.Aspect = AspectMode.Square;
                return o;
            }
            case Systems.ConsoleSystem.SuperNes:
            case Systems.ConsoleSystem.MegaDrive:
            case Systems.ConsoleSystem.Sega32X:
            case Systems.ConsoleSystem.SegaCd:
            case Systems.ConsoleSystem.PcEngine:
            case Systems.ConsoleSystem.SuperGrafx:
            case Systems.ConsoleSystem.PcEngineCd:
            case Systems.ConsoleSystem.Vic20:
            case Systems.ConsoleSystem.Commodore64:
            case Systems.ConsoleSystem.Atari8Bit:
            case Systems.ConsoleSystem.Msx:
            case Systems.ConsoleSystem.Msx2:
            case Systems.ConsoleSystem.FmTowns:
            case Systems.ConsoleSystem.PlayStation:
            case Systems.ConsoleSystem.Nintendo64:
            case Systems.ConsoleSystem.Saturn:
            {
                // the Mega Drive's 320-pixel lines are shown as 256 front pixels (FrontFrame.CopyNarrow; the same width on a
                // TV as its 256-pixel mode), so both keep the user's aspect choice; the sharp picture is the HD one
                var o = Clone();
                o.System = system;
                o.SourceWidth = Ppu.Width;
                o.SourceHeight = Math.Clamp(height > Ppu.Height ? height / 2 : height, 1, Ppu.Height);
                o.SourceStretch = 1;
                o.CropTop = o.CropBottom = o.CropLeft = o.CropRight = 0;
                return o;
            }
            default:
                if (Platforms.Find(system)?.Info?.Display is { } plugin) return ForPlugin(plugin, system, width, height);
                // the frame follows the system (SystemFrames.For): the Game Boy family gets its handheld, never a 4:3 TV's glass
                // unless the user picked "Same as the TV frame"
                return ForSource(width, height, system);
        }
    }


    /// <summary>
    /// A plugin platform's picture (docs/PLUGINS.md, Display): a picture wider than 256 or taller than 240 is shown as the Super NES's
    /// and the Mega Drive's are (256 front pixels across, double-resolution lines halved; the sharp picture through the HD path) with
    /// the user's aspect choice; a smaller one with square pixels, or with the aspect choice for <see cref="BeamRacer.Sdk.PixelShape.Television"/>.
    /// Never the NES's crop; no scanlines, CRT or TV signal on a platform that says its picture is not for a tube.
    /// </summary>
    DisplayOptions ForPlugin(BeamRacer.Sdk.DisplayInfo d, Systems.ConsoleSystem system, int width, int height)
    {
        var o = Clone();
        o.System = system;
        o.CropTop = o.CropBottom = o.CropLeft = o.CropRight = 0;
        if (width > Ppu.Width || height > Ppu.Height)
        {
            o.SourceWidth = Ppu.Width;
            o.SourceHeight = Math.Clamp(height > Ppu.Height ? height / 2 : height, 1, Ppu.Height);
        }
        else
        {
            o.SourceWidth = Math.Clamp(width, 1, Ppu.Width);
            o.SourceHeight = Math.Clamp(height, 1, Ppu.Height);
            if (d.Pixels == BeamRacer.Sdk.PixelShape.Square) o.Aspect = AspectMode.Square;
        }
        if (!d.CrtFilters) LcdReplaces(o); // not a tube's picture: no scanlines, CRT or TV signal
        if (LcdReplacesFilter(o)) LcdReplaces(o);
        return o;
    }
    public DisplayOptions Clone() => (DisplayOptions)MemberwiseClone();

    /// <summary>Clamps every field into its valid range (call after deserializing).</summary>
    public DisplayOptions Normalize()
    {
        Aspect = Enum.IsDefined(Aspect) ? Aspect : AspectMode.Square;
        Filter = Enum.IsDefined(Filter) ? Filter : FilterMode.Nearest;
        Signal = Enum.IsDefined(Signal) ? Signal : SignalMode.Rgb;
        // settings made before the signal stage: the composite filter was a screen choice of its own, drawn sharp bilinear
        // without scanlines; it becomes the composite signal on the plain screen, so the picture looks as it did
        if (Filter == FilterMode.Ntsc) { Signal = SignalMode.Composite; Filter = FilterMode.Nearest; }
        SignalHue = Math.Clamp(SignalHue, -45, 45);
        SignalSaturation = Math.Clamp(SignalSaturation, 0, 200);
        SignalSharpness = Math.Clamp(SignalSharpness, 0, 100);
        TvFrame = Enum.IsDefined(TvFrame) && TvFrame != TvFrameStyle.PlatformFrame ? TvFrame : TvFrameStyle.None;
        HandheldFrame = Enum.IsDefined(HandheldFrame) ? HandheldFrame : HandheldFrameChoice.Auto;
        HandheldShell = Enum.IsDefined(HandheldShell) ? HandheldShell : HandheldShell.Indigo;
        CrtMaskType = Enum.IsDefined(CrtMaskType) ? CrtMaskType : CrtMaskChoice.Auto;
        GameBoyPalette = Enum.IsDefined(GameBoyPalette) ? GameBoyPalette : GameBoyPalette.Greyscale;
        Rotation = Enum.IsDefined(Rotation) ? Rotation : PictureRotation.None;
        Tube = Enum.IsDefined(Tube) ? Tube : TubeOrientation.Horizontal;
        ScanlineStrength = Math.Clamp(ScanlineStrength, 0, 100);
        CrtBloom = Math.Clamp(CrtBloom, 0, 100);
        CrtMaskStrength = Math.Clamp(CrtMaskStrength, 0, 100);
        CropTop = Math.Clamp(CropTop, 0, MaxCrop); CropBottom = Math.Clamp(CropBottom, 0, MaxCrop);
        CropLeft = Math.Clamp(CropLeft, 0, MaxCrop); CropRight = Math.Clamp(CropRight, 0, MaxCrop);
        return this;
    }

    public int CroppedWidth => SourceWidth - CropLeft - CropRight;
    public int CroppedHeight => SourceHeight - CropTop - CropBottom;

    /// <summary>Quarter turns of the picture, clockwise (0..3).</summary>
    public int QuarterTurns => (int)Rotation & 3;
    /// <summary>The picture is turned a quarter (90 or 270 degrees): its width on screen is the console's height.</summary>
    public bool Sideways => (QuarterTurns & 1) != 0;
    /// <summary>Width of the turned (cropped) picture in console pixels.</summary>
    public int TurnedWidth => Sideways ? CroppedHeight : CroppedWidth;
    /// <summary>Height of the turned (cropped) picture in console pixels.</summary>
    public int TurnedHeight => Sideways ? CroppedWidth : CroppedHeight;
    /// <summary>The scanlines run down the screen: a vertical tube under a filter that draws scanlines (Scanlines, CRT).</summary>
    public bool VerticalScan => Tube == TubeOrientation.Vertical && Filter is FilterMode.Scanlines or FilterMode.Crt;

    /// <summary>The frame drawn for the running system (<see cref="SystemFrames.For"/>), whatever the filter (renderers ask this one).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public TvFrameStyle ActiveTvFrame => SystemFrames.For(this, System);

    /// <summary>Compact "key=value;..." form (Android SharedPreferences).</summary>
    public string Serialize() => string.Create(CultureInfo.InvariantCulture,
        $"a={(int)Aspect};i={(IntegerScaling ? 1 : 0)};f={(int)Filter};s={ScanlineStrength};t={CropTop};b={CropBottom};l={CropLeft};r={CropRight};m={(NtscMergeFields ? 1 : 0)};c={(CrtCurvature ? 1 : 0)};v={(int)TvFrame};g={(TvGlass ? 1 : 0)};cb={CrtBloom};cm={CrtMaskStrength};ct={(int)CrtMaskType};gp={(int)GameBoyPalette};ro={(int)Rotation};tu={(int)Tube};hf={(int)HandheldFrame};hs={(int)HandheldShell};hl={(HandheldBacklight ? 1 : 0)};sg={(int)Signal};sh={SignalHue};ss={SignalSaturation};sp={SignalSharpness}");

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
                case "ro": o.Rotation = (PictureRotation)v; break;
                case "tu": o.Tube = (TubeOrientation)v; break;
                case "hf": o.HandheldFrame = (HandheldFrameChoice)v; break;
                case "hs": o.HandheldShell = (HandheldShell)v; break;
                case "hl": o.HandheldBacklight = v != 0; break;
                case "sg": o.Signal = (SignalMode)v; break;
                case "sh": o.SignalHue = v; break;
                case "ss": o.SignalSaturation = v; break;
                case "sp": o.SignalSharpness = v; break;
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
    /// <summary>Width of one front-buffer pixel relative to its height (a squeezed wide picture's pixels are
    /// <see cref="DisplayOptions.SourceStretch"/> times wider).</summary>
    public static double PixelAspect(DisplayOptions o) => o.SourceStretch * o.Aspect switch
    {
        AspectMode.Ntsc87 => 8.0 / 7.0,
        AspectMode.Stretch43 => 4.0 / 3.0 * o.SourceHeight / o.SourceWidth, // NES 1.25: the full 256x240 frame fills 4:3
        _ => 1.0,
    };

    /// <summary>Width / height of the displayed (cropped, turned) picture.</summary>
    public static double DisplayAspect(DisplayOptions o)
    {
        double a = o.CroppedWidth * PixelAspect(o) / o.CroppedHeight;
        return o.Sideways ? 1 / a : a;
    }

    /// <summary>
    /// Destination rectangle of the cropped picture inside a viewW x viewH view (centred, black bars around). With a TV frame
    /// (<see cref="DisplayOptions.ActiveTvFrame"/>) the picture sits in the frame's screen opening (<see cref="TvFrame.Layout"/>); without one, room
    /// a script reserved beside the picture (gui.reserve, <see cref="Scripting.ScriptMargins"/>) is left out of the view first.
    /// </summary>
    public static IntRect ComputeDestRect(DisplayOptions o, int viewW, int viewH)
    {
        if (o.ActiveTvFrame != TvFrameStyle.None && TvFrame.Layout(o.ActiveTvFrame, o, viewW, viewH) is { Valid: true } tv) return tv.Picture;
        if (Scripting.ScriptMargins.Any)
        {   // a script made room beside the picture (gui.reserve): fit it into the rest of the view
            var (l, t, r, b) = Scripting.ScriptMargins.Reserve;
            int w = viewW - l - r, h = viewH - t - b;
            if (w >= 16 && h >= 16) { var f = FitRect(o, w, h); return f with { X = f.X + l, Y = f.Y + t }; }
        }
        return FitRect(o, viewW, viewH);
    }

    /// <summary>
    /// The picture fitted into a viewW x viewH box (aspect, integer scaling, rotation), centred, ignoring any TV frame. Integer
    /// scaling keeps a whole number of screen pixels per console line, across the screen for a picture turned a quarter.
    /// </summary>
    public static IntRect FitRect(DisplayOptions o, int viewW, int viewH)
    {
        if (viewW <= 0 || viewH <= 0) return default;
        double lw = o.CroppedWidth * PixelAspect(o), lh = o.CroppedHeight;
        if (o.Sideways) (lw, lh) = (lh, lw);
        double fit = Math.Min(viewW / lw, viewH / lh);
        double s = fit;
        if (o.IntegerScaling && fit >= 1) s = Math.Floor(fit);
        int w = Math.Min(viewW, (int)Math.Round(lw * s)), hh = Math.Min(viewH, (int)Math.Round(lh * s));
        return new IntRect((viewW - w) / 2, (viewH - hh) / 2, w, hh);
    }

    /// <summary>The picture's size at <paramref name="scale"/> screen pixels per console line (window sizing), turned.</summary>
    public static (int W, int H) ScaledSize(DisplayOptions o, int scale)
    {
        int w = (int)Math.Round(o.CroppedWidth * PixelAspect(o) * scale), h = o.CroppedHeight * scale;
        return o.Sideways ? (h, w) : (w, h);
    }

    /// <summary>Screen pixels per console line a window's "Nx" size means for a system, per N: 1, but 2 for the Pokémon Mini,
    /// whose 96x64 picture would be a stamp at the sizes made for 224-240 lines (its 3x is a 576x384 picture).</summary>
    public static int WindowScaleFactor(Systems.ConsoleSystem system) => system == Systems.ConsoleSystem.PokemonMini ? 2 : 1;

    /// <summary>Console pixels down the screen: the picture's height turned (its cropped width for a quarter turn). A drawn
    /// picture <c>H</c> pixels high shows <c>H / ScreenRows</c> screen pixels per console pixel vertically.</summary>
    public static int ScreenRows(DisplayOptions o) => o.Sideways ? o.CroppedWidth : o.CroppedHeight;

    /// <summary>
    /// Scanlines across the tube (Scanlines and CRT filters): the turned picture's console pixels across the tube's scan
    /// direction. One per emulated line when the picture stands in the tube as the console made it (no turn on a normal tube,
    /// a quarter turn on a tube on its side); else one per console pixel column, as on a monitor showing a turned picture.
    /// </summary>
    public static int ScanLines(DisplayOptions o) => o.VerticalScan ? o.TurnedWidth : o.TurnedHeight;

    /// <summary>The size of the picture's console lines on a drawn picture <paramref name="dest"/>: screen pixels per console
    /// line, measured across the lines (the integer factor the CPU filters render at).</summary>
    public static double LineScale(DisplayOptions o, IntRect dest) => (o.Sideways ? dest.W : dest.H) / (double)Math.Max(1, o.CroppedHeight);

    /// <summary>
    /// A position on the turned picture (0..1 each way, as drawn) to the same point of the console's (cropped) picture, 0..1:
    /// undoes <paramref name="quarterTurns"/> clockwise quarter turns.
    /// </summary>
    public static (double U, double V) Unturn(int quarterTurns, double u, double v) => (quarterTurns & 3) switch
    {
        1 => (v, 1 - u),
        2 => (1 - u, 1 - v),
        3 => (1 - v, u),
        _ => (u, v),
    };

    /// <summary>The inverse of <see cref="Unturn"/>: a point of the console's picture (0..1) to where the turned picture shows it.</summary>
    public static (double U, double V) Turn(int quarterTurns, double u, double v) => Unturn(4 - (quarterTurns & 3), u, v);

    /// <summary>
    /// Maps a view position to NES frame coordinates (0..255, 0..239, cropping included). Returns false if outside the picture.
    /// <paramref name="crtWarp"/>: the picture is drawn by a GPU renderer with the curved CRT filter; the position goes through
    /// the same barrel warp as the shader (filters.fxh Warp, turned with a vertical tube), so a light gun hits what is drawn
    /// under the pointer. A turned picture (<see cref="DisplayOptions.Rotation"/>) is turned back.
    /// </summary>
    public static bool ViewToNes(DisplayOptions o, int viewW, int viewH, double vx, double vy, out int nx, out int ny, bool crtWarp = false)
    {
        var r = ComputeDestRect(o, viewW, viewH);
        nx = ny = 0;
        if (r.W <= 0 || r.H <= 0 || vx < r.X || vy < r.Y || vx >= r.Right || vy >= r.Bottom) return false;
        double u = (vx - r.X) / r.W, v = (vy - r.Y) / r.H;
        if (crtWarp)
        {
            (u, v) = CrtWarp(u, v, CrtWarpAmount, o.VerticalScan);
            if (u < 0 || v < 0 || u >= 1 || v >= 1) return false;
        }
        (u, v) = Unturn(o.QuarterTurns, u, v);
        nx = o.CropLeft + Math.Clamp((int)(u * o.CroppedWidth), 0, o.CroppedWidth - 1);
        ny = o.CropTop + Math.Clamp((int)(v * o.CroppedHeight), 0, o.CroppedHeight - 1);
        return true;
    }

    /// <summary>
    /// The CRT shader's barrel warp (screen 0..1 -> picture 0..1), kept identical to Warp() in Shaders/filters.fxh. The tube's
    /// own axes bend differently (more along its scanlines' neighbours); <paramref name="verticalTube"/>: the tube is on its
    /// side, so the two strengths trade places on the screen.
    /// </summary>
    public static (double U, double V) CrtWarp(double u, double v, double amount, bool verticalTube = false)
    {
        double kx = verticalTube ? WarpY : WarpX, ky = verticalTube ? WarpX : WarpY;
        double x = u * 2 - 1, y = v * 2 - 1;
        double wx = x * (1 + y * y * kx * amount), wy = y * (1 + x * x * ky * amount);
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
