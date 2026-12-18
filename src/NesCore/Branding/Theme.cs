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
    /// <summary>Hairlines and borders.</summary>
    public const uint Rim = 0xFF2E2B55;
    /// <summary>Primary text.</summary>
    public const uint Ink = 0xFFF3F1FF;
    /// <summary>Secondary text.</summary>
    public const uint Dim = 0xFF8F8BB8;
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
