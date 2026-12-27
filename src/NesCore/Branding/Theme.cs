namespace NesCore.Branding;

/// <summary>
/// BeamRacer's "Night Drive" look, in one platform-neutral place: the palette (0xAARRGGBB), the shape numbers and the
/// font files. The desktop (src/NesEmu/Theme.cs) and Android (UiUtil) map these to their own colour and font types, and
/// tools/branding/make_brand.py copies the same hex values for the icon and store art.
/// Rules: cyan marks what can be touched; the beam gradient (magenta, orange, amber, hot) is decoration and the one
/// primary action; red only ever means "the emulation lost time" (the slowdown mark), so it is never used as decoration.
/// </summary>
public static class Theme
{
    /// <summary>App background.</summary>
    public const uint Void = 0xFF0A0A14;
    /// <summary>Surfaces: cards, panels, menus.</summary>
    public const uint Night = 0xFF121124;
    /// <summary>Raised surfaces: buttons, chips, inputs.</summary>
    public const uint Raised = 0xFF1C1A36;
    /// <summary>Hairlines and dividers: decoration only, never text or the only outline of a control (too faint for either).</summary>
    public const uint Rim = 0xFF2E2B55;
    /// <summary>The outline of a control that has nothing else marking its edge (text boxes, buttons, list markers): at least
    /// 3:1 against the surfaces (WCAG 1.4.11).</summary>
    public const uint Edge = 0xFF6C68AC;
    /// <summary>Primary text.</summary>
    public const uint Ink = 0xFFF3F1FF;
    /// <summary>Secondary text: at least 4.5:1 on every surface and on the hover fill (WCAG 1.4.3).</summary>
    public const uint Dim = 0xFFA7A3D0;
    /// <summary>Disabled text, shortcuts of disabled items, inactive marks: quieter than Dim, still 4.5:1 on Night and Raised.</summary>
    public const uint Muted = 0xFF8582B0;
    /// <summary>The interactive accent: focus, toggles, selection.</summary>
    public const uint Cyan = 0xFF2EE6FF;
    /// <summary>Beam tail and horizon glow (decoration only, never a state).</summary>
    public const uint Magenta = 0xFFFF2E97;
    /// <summary>Beam body.</summary>
    public const uint Orange = 0xFFFF7A1A;
    /// <summary>Beam, and the warning colour.</summary>
    public const uint Amber = 0xFFFFB800;
    /// <summary>Beam head.</summary>
    public const uint Hot = 0xFFFFF4C2;
    /// <summary>Reserved for the slowdown mark ("time was lost") and errors that lose time or data.</summary>
    public const uint Red = 0xFFFF2B2B;
    /// <summary>Success and achievements.</summary>
    public const uint Green = 0xFF3DFFA2;

    /// <summary>A selected row or item while its list has the focus (Ink text on it).</summary>
    public static uint Selection => Mix(Raised, Cyan, 0.3f);
    /// <summary>A selected row while its list does not have the focus (Ink text; a Dim mark at its start shows it).</summary>
    public static uint SelectionIdle => Mix(Raised, Rim, 0.6f);
    /// <summary>Opacity of a disabled control drawn as a faded copy (Android): Ink text stays above 4.5:1 on Raised.</summary>
    public const float DisabledAlpha = 0.62f;

    /// <summary>
    /// The text / surface pairs the apps draw, with the WCAG 2.2 AA minimum each must meet: 4.5:1 for text, 3:1 for large
    /// text and for the edges and marks that identify controls. frontendtest checks every one, so a palette change that
    /// breaks readability fails the build's tests.
    /// </summary>
    public static IReadOnlyList<(string What, uint Fg, uint Bg, double Min)> ContrastPairs =>
    [
        ("text on the background", Ink, Void, 4.5), ("text on panels", Ink, Night, 4.5), ("text on buttons", Ink, Raised, 4.5),
        ("text on hover", Ink, Mix(Raised, Rim, 0.6f), 4.5), ("text on a selected row", Ink, Selection, 4.5),
        ("text on an idle selected row", Ink, SelectionIdle, 4.5), ("text on a waiting button", Ink, Mix(Raised, Amber, 0.35f), 4.5),
        ("text on a lit row", Ink, Mix(Raised, Green, 0.4f), 4.5), ("text on a toggled button", Ink, Mix(Raised, Cyan, 0.35f), 4.5),
        ("secondary text on the background", Dim, Void, 4.5), ("secondary text on panels", Dim, Night, 4.5),
        ("secondary text on buttons", Dim, Raised, 4.5), ("secondary text on hover", Dim, Mix(Raised, Rim, 0.6f), 4.5),
        ("disabled text on panels", Muted, Night, 4.5), ("disabled text on buttons", Muted, Raised, 4.5),
        ("disabled text on the background", Muted, Void, 4.5),
        ("cyan text on panels", Cyan, Night, 4.5), ("cyan text on hover", Cyan, Mix(Raised, Rim, 0.6f), 4.5),
        ("a menu section's title on its band", Cyan, Raised, 4.5),
        ("the pinned section band's edge on panels", Edge, Night, 3.0),
        ("the letter picker's letters", Ink, Void, 4.5), ("the letter picker's empty letters", Muted, Void, 4.5),
        ("the letter picker's chosen letter", Void, Cyan, 4.5),
        ("cyan text on a selected row", Cyan, Selection, 3.0),
        ("warning text on panels", Amber, Night, 4.5), ("success text on panels", Green, Night, 4.5),
        ("error text on panels", Red, Night, 4.5), ("error text on buttons", Red, Raised, 4.5),
        ("magenta text on panels", Magenta, Night, 4.5), ("orange text on panels", Orange, Night, 4.5),
        ("control edge on panels", Edge, Night, 3.0), ("control edge on the background", Edge, Void, 3.0),
        ("control edge on buttons", Edge, Raised, 3.0),
        ("focus mark on a selected row", Cyan, Selection, 3.0), ("idle selection mark", Dim, SelectionIdle, 3.0),
        ("focus ring on the background", Cyan, Void, 3.0), ("focus ring on panels", Cyan, Night, 3.0), ("focus ring on buttons", Cyan, Raised, 3.0),
        ("focus inner ring in a selected (cyan) chip", Void, Cyan, 3.0), ("focus inner ring on the beam button", Void, Magenta, 3.0),
        ("faded (disabled) text on buttons", Mix(Raised, Ink, DisabledAlpha), Raised, 4.5),
        ("faded (disabled) text on panels", Mix(Night, Ink, DisabledAlpha), Night, 4.5),
        ("help: bold text on the page", Hot, Void, 4.5), ("help: bold text in a table cell", Hot, Night, 4.5),
        ("help: a link on the page", Cyan, Void, 4.5), ("help: a link in a table header", Cyan, Raised, 4.5),
        ("help: a hovered or focused link", Hot, Void, 4.5), ("help: code text on its background", Ink, Raised, 4.5),
        ("help: a picture's caption", Dim, Void, 4.5),
    ];

    /// <summary>WCAG relative luminance of a colour (alpha ignored).</summary>
    public static double Luminance(uint argb)
    {
        static double Lin(uint c) { double v = c / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin((argb >> 16) & 0xFF) + 0.7152 * Lin((argb >> 8) & 0xFF) + 0.0722 * Lin(argb & 0xFF);
    }

    /// <summary>WCAG contrast ratio of two colours, 1 to 21.</summary>
    public static double Contrast(uint a, uint b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>The beam gradient as (position 0..1, colour) stops, tail to head.</summary>
    public static readonly (float At, uint Color)[] Beam = { (0f, Magenta), (0.45f, Orange), (0.8f, Amber), (1f, Hot) };

    /// <summary>Corner cut of chips and buttons (dp / logical px): the top-left and bottom-right corners are cut at 45°.</summary>
    public const float Cut = 6;
    /// <summary>Corner cut of cards and panels.</summary>
    public const float CardCut = 12;
    /// <summary>Horizontal slant of parallelograms (toggle thumbs, gamepad buttons, check marks) per unit of height.</summary>
    public const float Slant = 0.25f;
    /// <summary>Scanline pitch for large dark areas (never over text-heavy lists).</summary>
    public const int ScanlinePitch = 4;

    /// <summary>Wordmark (BEAMRACER) font file.</summary>
    public const string FontDisplay = "ChakraPetch-BoldItalic.ttf";
    /// <summary>Titles.</summary>
    public const string FontTitle = "ChakraPetch-Bold.ttf";
    /// <summary>Buttons and emphasised labels.</summary>
    public const string FontSemi = "ChakraPetch-SemiBold.ttf";
    /// <summary>Body text and labels.</summary>
    public const string FontBody = "ChakraPetch-Medium.ttf";
    /// <summary>Plain body text (long texts).</summary>
    public const string FontRegular = "ChakraPetch-Regular.ttf";
    /// <summary>Pixel captions: section headers, the PIT STOP label, gamepad labels (caps, multiples of 8 px).</summary>
    public const string FontPixel = "Silkscreen-Regular.ttf";
    /// <summary>Bold pixel captions.</summary>
    public const string FontPixelBold = "Silkscreen-Bold.ttf";
    /// <summary>Numbers and data: FPS, slots, shortcuts, the debugger (tabular digits).</summary>
    public const string FontMono = "JetBrainsMono-Regular.ttf";

    /// <summary>Every bundled font file (src/NesCore/Branding/Fonts).</summary>
    public static readonly string[] FontFiles = { FontDisplay, FontTitle, FontSemi, FontBody, FontRegular, FontPixel, FontPixelBold, FontMono };

    /// <summary>The in-game menu's title.</summary>
    public const string MenuTitle = "Pit stop";
    /// <summary>The tagline of the store art and About screens.</summary>
    public const string Tagline = "Race the beam. Every dot on time.";

    /// <summary>A colour with a new alpha (0-255).</summary>
    public static uint WithAlpha(uint argb, int alpha) => (argb & 0x00FFFFFFu) | ((uint)Math.Clamp(alpha, 0, 255) << 24);

    /// <summary>Linear blend of two colours (t = 0 gives a, 1 gives b), alpha included.</summary>
    public static uint Mix(uint a, uint b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        uint result = 0;
        for (int shift = 0; shift < 32; shift += 8)
        {
            float ca = (a >> shift) & 0xFF, cb = (b >> shift) & 0xFF;
            result |= (uint)Math.Round(ca + (cb - ca) * t) << shift;
        }
        return result;
    }

    /// <summary>The beam gradient's colour at t (0 = tail, 1 = head).</summary>
    public static uint BeamAt(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        for (int i = 1; i < Beam.Length; i++)
            if (t <= Beam[i].At) return Mix(Beam[i - 1].Color, Beam[i].Color, (t - Beam[i - 1].At) / Math.Max(1e-6f, Beam[i].At - Beam[i - 1].At));
        return Beam[^1].Color;
    }
}
