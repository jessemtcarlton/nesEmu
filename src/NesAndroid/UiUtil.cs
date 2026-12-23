using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using NesCore.Branding;

namespace NesAndroid;

/// <summary>
/// The Android side of the "Night Drive" theme (NesCore.Branding.Theme): its colours as Android colours, the bundled
/// fonts (Assets/fonts, loaded once) and small builders for text, buttons and cut-corner backgrounds that every screen
/// uses, so a palette change in Theme.cs reaches the whole app.
/// </summary>
public static class UiUtil
{
    /// <summary>A Theme colour (0xAARRGGBB) as an Android colour.</summary>
    public static Color Col(uint argb) => new(unchecked((int)argb));

    /// <summary>App background (Theme.Void).</summary>
    public static readonly Color Bg = Col(Theme.Void);
    /// <summary>Cards and panels (Theme.Night).</summary>
    public static readonly Color Surface = Col(Theme.Night);
    /// <summary>Buttons, chips, rows and inputs (Theme.Raised).</summary>
    public static readonly Color Panel = Col(Theme.Raised);
    /// <summary>Hairlines and borders.</summary>
    public static readonly Color Rim = Col(Theme.Rim);
    /// <summary>Primary text.</summary>
    public static readonly Color Fg = Col(Theme.Ink);
    /// <summary>Secondary text.</summary>
    public static readonly Color Dim = Col(Theme.Dim);
    /// <summary>What can be touched: focus, toggles, selection (cyan).</summary>
    public static readonly Color Accent = Col(Theme.Cyan);
    /// <summary>Warnings.</summary>
    public static readonly Color Warn = Col(Theme.Amber);
    /// <summary>Success and achievements.</summary>
    public static readonly Color Good = Col(Theme.Green);
    /// <summary>Errors and the slowdown mark only.</summary>
    public static readonly Color Bad = Col(Theme.Red);

    static readonly Dictionary<string, Typeface> _fonts = new();

    /// <summary>A bundled font (Theme.Font* file name), loaded once; the system font if the asset is missing.</summary>
    public static Typeface Font(Context c, string file)
    {
        if (_fonts.TryGetValue(file, out var t)) return t;
        try { t = Typeface.CreateFromAsset(c.ApplicationContext!.Assets, "fonts/" + file)!; }
        catch (Java.Lang.RuntimeException) { t = file == Theme.FontMono ? Typeface.Monospace! : Typeface.Default!; } // asset missing: still readable
        _fonts[file] = t;
        return t;
    }

    /// <summary>Body text (Chakra Petch Medium).</summary>
    public static Typeface Body(Context c) => Font(c, Theme.FontBody);
    /// <summary>Buttons and emphasised labels (Chakra Petch SemiBold).</summary>
    public static Typeface Semi(Context c) => Font(c, Theme.FontSemi);
    /// <summary>Titles (Chakra Petch Bold).</summary>
    public static Typeface Title(Context c) => Font(c, Theme.FontTitle);
    /// <summary>The wordmark (Chakra Petch Bold Italic).</summary>
    public static Typeface Display(Context c) => Font(c, Theme.FontDisplay);
    /// <summary>Pixel captions, caps only (Silkscreen).</summary>
    public static Typeface Pixel(Context c) => Font(c, Theme.FontPixel);
    /// <summary>Numbers and data (JetBrains Mono).</summary>
    public static Typeface MonoFace(Context c) => Font(c, Theme.FontMono);

    static TextView Text(Context c, Typeface face, float sp, Color color)
    {
        var t = new TextView(c) { Typeface = face, TextSize = sp };
        t.SetTextColor(color);
        return t;
    }

    /// <summary>Data text in JetBrains Mono (values, addresses, logs).</summary>
    public static TextView Mono(Context c, float sp = 12) => Text(c, MonoFace(c), sp, Fg);

    /// <summary>A label or body text in Chakra Petch.</summary>
    public static TextView Label(Context c, float sp = 14) => Text(c, Body(c), sp, Fg);

    /// <summary>A screen or dialog title in Chakra Petch Bold.</summary>
    public static TextView TitleText(Context c, string text, float sp = 22)
    {
        var t = Text(c, Title(c), sp, Fg);
        t.Text = text;
        return t;
    }

    /// <summary>A section header: Silkscreen caps in cyan, letter-spaced.</summary>
    public static TextView Header(Context c, string text, float sp = 12)
    {
        var t = Text(c, Pixel(c), sp, Accent);
        t.Text = text.ToUpperInvariant();
        t.LetterSpacing = 0.12f;
        return t;
    }

    // ------------------------------------------------------------ control tokens (NesCore.Branding.ControlTokens)
    /// <summary>Density-independent pixels to pixels.</summary>
    public static int Px(Context c, float dp) => (int)Math.Round(dp * Dp(c));

    /// <summary>The smallest touch target (48 dp): every button, chip, input, check box and slider is at least this high.</summary>
    public static int Target(Context c) => Px(c, ControlTokens.AndroidTarget);

    /// <summary>Layout parameters of a control in a row: wrap or a weight, centred on the row's line, the token gap after it.</summary>
    public static LinearLayout.LayoutParams RowParams(Context c, float weight = 0, bool last = false) =>
        new(weight > 0 ? 0 : -2, -2, weight) { Gravity = Android.Views.GravityFlags.CenterVertical, RightMargin = last ? 0 : Px(c, ControlTokens.AndroidGap) };

    /// <summary>A cut-corner button (raised fill, Edge outline, cyan focus ring, lighter when pressed), at least 48 dp high.</summary>
    public static Button Btn(Context c, string text) => StyleBtn(c, new Button(c) { Text = text });

    /// <summary>Gives a button made elsewhere the look of <see cref="Btn"/> (the control tokens).</summary>
    public static T StyleBtn<T>(Context c, T b) where T : Button
    {
        b.Typeface = Semi(c);
        b.TextSize = ControlTokens.AndroidTextSp;
        b.SetAllCaps(false);
        b.SetTextColor(TextColors(Fg));
        b.Background = Chip(c, Panel);
        b.StateListAnimator = null; // no Material lift shadow: it is drawn as a rounded rectangle under the cut shape
        b.SetMinWidth(0); b.SetMinimumWidth(Target(c));
        b.SetMinHeight(Target(c)); b.SetMinimumHeight(Target(c)); // a touch target, also on screens that set no height
        b.SetPadding(Px(c, ControlTokens.AndroidPadX), Px(c, 8), Px(c, ControlTokens.AndroidPadX), Px(c, 8));
        b.Gravity = Android.Views.GravityFlags.Center;
        return b;
    }

    /// <summary>
    /// A filter chip (category, region, system): Semi, cyan when chosen. 48 dp of touch target with a slimmer visible
    /// shape (the background is inset top and bottom), so a row of chips stays compact on a phone.
    /// </summary>
    public static TextView FilterChip(Context c, string text, bool on, Action click)
    {
        var t = Label(c, ControlTokens.AndroidTextSp - 1);
        t.Typeface = Semi(c);
        t.Text = text; // sentence case, like the buttons beside it
        t.Gravity = Android.Views.GravityFlags.Center;
        t.SetMinHeight(Target(c)); t.SetMinimumHeight(Target(c));
        t.SetPadding(Px(c, ControlTokens.AndroidPadX), Px(c, 4), Px(c, ControlTokens.AndroidPadX), Px(c, 4));
        SetChipState(c, t, on);
        t.Focusable = true;
        t.Clickable = true;
        t.Click += (_, _) => click();
        t.LayoutParameters = new LinearLayout.LayoutParams(-2, -2) { RightMargin = Px(c, 6) };
        return t;
    }

    /// <summary>A filter chip's chosen / not chosen look (the inset shape of <see cref="FilterChip"/>).</summary>
    public static void SetChipState(Context c, TextView v, bool on)
    {
        int inset = Px(c, 5);
        // a new background takes its drawable's padding (the inset's), so the chip's own padding is put back after it
        int l = v.PaddingLeft, t = v.PaddingTop, r = v.PaddingRight, b = v.PaddingBottom;
        v.Background = new InsetDrawable(Chip(c, on ? Accent : Panel), 0, inset, 0, inset);
        v.SetPadding(l, t, r, b);
        v.SetTextColor(on ? Bg : Fg);
    }

    /// <summary>
    /// A text box in the theme: Chakra Petch at the controls' size, Ink text and Dim hint on the raised fill with the Edge outline
    /// (cyan ring with the focus), one row high (48 dp, text centred) unless it is a multi-line text area.
    /// </summary>
    public static T StyleInput<T>(Context c, T e, bool multiLine = false, bool mono = false) where T : EditText
    {
        e.Typeface = mono ? MonoFace(c) : Body(c);
        e.TextSize = ControlTokens.AndroidTextSp;
        e.SetTextColor(Fg);
        e.SetHintTextColor(Dim);
        e.Background = Chip(c, Panel);
        e.SetMinHeight(Target(c)); e.SetMinimumHeight(Target(c));
        int px = Px(c, ControlTokens.AndroidPadX), py = Px(c, multiLine ? 10 : 6);
        e.SetPadding(px, py, px, py);
        if (!multiLine) e.Gravity = Android.Views.GravityFlags.CenterVertical | Android.Views.GravityFlags.Start;
        return e;
    }

    /// <summary>A slider in the theme: cyan progress and thumb on an Edge track, 48 dp of touch height.</summary>
    public static SeekBar StyleSeek(Context c, SeekBar s)
    {
        s.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(Accent);
        s.ThumbTintList = Android.Content.Res.ColorStateList.ValueOf(Accent);
        s.ProgressBackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Col(ControlTokens.Edge));
        s.SetMinimumHeight(Target(c));
        return s;
    }

    /// <summary>A check box (or switch) in the theme: Chakra Petch, Ink text, cyan mark, 48 dp high.</summary>
    public static T StyleCheck<T>(Context c, T b) where T : CompoundButton
    {
        b.Typeface = Body(c);
        b.TextSize = ControlTokens.AndroidTextSp;
        b.SetTextColor(Fg);
        b.ButtonTintList = new Android.Content.Res.ColorStateList(
            new[] { new[] { Android.Resource.Attribute.StateChecked }, Array.Empty<int>() },
            new[] { Accent.ToArgb(), Col(ControlTokens.Edge).ToArgb() });
        b.SetMinHeight(Target(c)); b.SetMinimumHeight(Target(c));
        return b;
    }

    /// <summary>A drop-down (spinner) in the theme: the raised cut shape with the Edge outline, 48 dp high.</summary>
    public static Spinner StyleSpinner(Context c, Spinner s)
    {
        s.Background = Chip(c, Panel);
        s.SetMinimumHeight(Target(c));
        s.SetPadding(Px(c, ControlTokens.AndroidPadX - 4), 0, Px(c, 8), 0);
        s.SetPopupBackgroundDrawable(new CutDrawable(Theme.Raised, ControlTokens.Edge, Dp(c), Theme.Cut * Dp(c)));
        return s;
    }

    /// <summary>The primary action: beam gradient with dark text. Use once per screen.</summary>
    public static Button PrimaryBtn(Context c, string text)
    {
        var b = Btn(c, text);
        b.Background = Primary(c);
        b.SetTextColor(Bg);
        b.LetterSpacing = 0.06f;
        return b;
    }

    /// <summary>A control's text colour with the disabled state (TextDisabled, 4.5:1 on the disabled fill).</summary>
    public static Android.Content.Res.ColorStateList TextColors(Color normal) => new(
        new[] { new[] { -Android.Resource.Attribute.StateEnabled }, Array.Empty<int>() },
        new[] { Col(ControlTokens.TextDisabled).ToArgb(), normal.ToArgb() });

    /// <summary>Marks a button (or chip) as the selected one of a group: cyan fill, dark text; or back to normal.</summary>
    public static void Select(Context c, TextView v, bool on)
    {
        v.Background = Chip(c, on ? Accent : Panel);
        v.SetTextColor(on ? Bg : Fg);
    }

    static float Dp(Context c) => c.Resources!.DisplayMetrics!.Density;

    /// <summary>Cut-corner background with pressed and focused states. transparent: no fill until pressed or focused.</summary>
    public static Drawable Chip(Context c, Color fill, bool transparent = false, bool outline = true)
    {
        float d = Dp(c), cut = Theme.Cut * d;
        int idle = transparent ? 0 : fill.ToArgb();
        // a control's outline: Edge (3:1 on the background and panels: WCAG 1.4.11); Rim was too faint to show where a button is
        uint rim = transparent || !outline ? 0u : (fill.ToArgb() == Panel.ToArgb() ? ControlTokens.Edge : 0u);
        var s = new StateListDrawable();
        // disabled first (a state list takes the first match): the disabled fill and outline, the same for every control
        s.AddState(new[] { -Android.Resource.Attribute.StateEnabled },
            new CutDrawable(transparent ? 0u : ControlTokens.FillDisabled, transparent || !outline ? 0u : ControlTokens.EdgeDisabled, d, cut));
        uint focusFill = (uint)(transparent ? Panel.ToArgb() : idle);
        s.AddState(new[] { Android.Resource.Attribute.StateFocused }, Focused(new CutDrawable(focusFill, Theme.Cyan, 2.5f * d, cut), focusFill, false, d, cut));
        s.AddState(new[] { Android.Resource.Attribute.StatePressed },
            new CutDrawable(Lighter(transparent ? (uint)Panel.ToArgb() : (uint)idle), ControlTokens.Edge, d, cut));
        s.AddState(Array.Empty<int>(), new CutDrawable((uint)idle, rim, d, cut));
        return s;
    }

    /// <summary>A focused background: the cyan ring, plus a dark inner ring where cyan would not stand out from the fill (a
    /// selected cyan chip, the beam gradient), so the focus always changes the control by 3:1 or more (TvMode.FocusRing).</summary>
    static Drawable Focused(CutDrawable ringed, uint fill, bool gradient, float d, float cut)
    {
        var (_, inner) = TvMode.FocusRing(fill, gradient);
        if (inner == 0) return ringed;
        return new LayerDrawable(new Drawable[] { ringed, new CutDrawable(0, inner, 2f * d, cut) { Inset = 2.5f * d } });
    }

    /// <summary>The beam-gradient background of the primary action, with pressed and focused states.</summary>
    public static Drawable Primary(Context c)
    {
        float d = Dp(c), cut = Theme.Cut * d;
        var s = new StateListDrawable();
        s.AddState(new[] { Android.Resource.Attribute.StateFocused }, Focused(new CutDrawable(0, Theme.Cyan, 2.5f * d, cut) { Gradient = true }, 0, true, d, cut));
        s.AddState(new[] { Android.Resource.Attribute.StatePressed }, new CutDrawable(0, Theme.Hot, 2f * d, cut) { Gradient = true });
        s.AddState(Array.Empty<int>(), new CutDrawable(0, 0, 0, cut) { Gradient = true });
        return s;
    }

    /// <summary>A card or panel background: Night fill, rim hairline, larger cut.</summary>
    public static Drawable Card(Context c, uint stroke = Theme.Rim)
    {
        float d = Dp(c);
        return new CutDrawable(Theme.Night, stroke, d, Theme.CardCut * d);
    }

    /// <summary>Slanted switch thumb and cut track: cyan track when on, raised when off (the Switch keeps its behaviour).</summary>
    public static void StyleSwitch(Context c, Switch sw)
    {
        float d = Dp(c);
        var thumb = new StateListDrawable();
        thumb.AddState(new[] { Android.Resource.Attribute.StateChecked },
            new CutDrawable(Theme.Void, 0, 0, 0) { Slant = Theme.Slant * 1.6f, IntrinsicW = (int)(22 * d), IntrinsicH = (int)(28 * d), Inset = 5 * d });
        thumb.AddState(Array.Empty<int>(),
            new CutDrawable(Theme.Dim, 0, 0, 0) { Slant = Theme.Slant * 1.6f, IntrinsicW = (int)(22 * d), IntrinsicH = (int)(28 * d), Inset = 5 * d });
        var track = new StateListDrawable();
        track.AddState(new[] { Android.Resource.Attribute.StateChecked }, new CutDrawable(Theme.Cyan, 0, 0, Theme.Cut * d) { IntrinsicH = (int)(28 * d) });
        track.AddState(Array.Empty<int>(), new CutDrawable(Theme.Raised, Theme.Rim, d, Theme.Cut * d) { IntrinsicH = (int)(28 * d) });
        sw.ThumbDrawable = thumb;
        sw.TrackDrawable = track;
        sw.SwitchMinWidth = (int)(52 * d);
        sw.Typeface = Body(c);
        sw.SetTextColor(Fg);
    }

    /// <summary>Applies the theme's text colours and fonts to a dialog that was just shown (title, message and buttons).</summary>
    public static void StyleDialog(Context c, AlertDialog dlg)
    {
        foreach (var which in new[] { DialogButtonType.Positive, DialogButtonType.Negative, DialogButtonType.Neutral })
            if (dlg.GetButton((int)which) is { } b) { b.SetTextColor(Accent); b.Typeface = Semi(c); }
        if (dlg.FindViewById<TextView>(Android.Resource.Id.Message) is { } m) m.Typeface = Body(c);
    }

    static uint Lighter(uint argb)
    {
        if ((argb >> 24) == 0) return argb;
        return Theme.Mix(argb, 0xFFFFFFFF, 0.12f);
    }
}

/// <summary>
/// The theme's shape: a rectangle with the top-left and bottom-right corners cut at 45° (Cut), or a parallelogram
/// (Slant), filled with a colour or the beam gradient and optionally outlined. Paths are rebuilt only when the bounds
/// change.
/// </summary>
public sealed class CutDrawable : Drawable
{
    readonly Paint _fill = new(PaintFlags.AntiAlias);
    readonly Paint _stroke = new(PaintFlags.AntiAlias);
    readonly Android.Graphics.Path _path = new();
    readonly Android.Graphics.Path _strokePath = new();
    readonly uint _fillColor, _strokeColor;
    readonly float _strokeW, _cut;
    int _alpha = 255;

    /// <summary>Fill with the beam gradient (left to right) instead of the fill colour.</summary>
    public bool Gradient { get; init; }
    /// <summary>Parallelogram instead of cut corners: horizontal offset of the top edge per unit of height.</summary>
    public float Slant { get; init; }
    /// <summary>Space around the shape inside the bounds (px).</summary>
    public float Inset { get; init; }
    /// <summary>Intrinsic width (px), -1 = none.</summary>
    public int IntrinsicW { get; init; } = -1;
    /// <summary>Intrinsic height (px), -1 = none.</summary>
    public int IntrinsicH { get; init; } = -1;

    /// <summary>fill / stroke: 0xAARRGGBB (0 = none); strokeW and cut in px.</summary>
    public CutDrawable(uint fill, uint stroke, float strokeW, float cut)
    {
        _fillColor = fill; _strokeColor = stroke; _strokeW = strokeW; _cut = cut;
        _stroke.SetStyle(Paint.Style.Stroke);
        _stroke.StrokeWidth = strokeW;
    }

    public override int IntrinsicWidth => IntrinsicW;
    public override int IntrinsicHeight => IntrinsicH;

    /// <summary>Builds the shape for a rectangle (also used by views that draw it straight on a canvas).</summary>
    public static void Shape(Android.Graphics.Path p, float l, float t, float r, float b, float cut, float slant)
    {
        p.Reset();
        if (slant > 0)
        {
            float s = (b - t) * slant;
            p.MoveTo(l + s, t); p.LineTo(r, t); p.LineTo(r - s, b); p.LineTo(l, b);
        }
        else
        {
            float c = Math.Min(cut, Math.Min(r - l, b - t) / 2);
            p.MoveTo(l + c, t); p.LineTo(r, t); p.LineTo(r, b - c); p.LineTo(r - c, b); p.LineTo(l, b); p.LineTo(l, t + c);
        }
        p.Close();
    }

    protected override void OnBoundsChange(Rect bounds)
    {
        base.OnBoundsChange(bounds);
        float l = bounds.Left + Inset, t = bounds.Top + Inset, r = bounds.Right - Inset, b = bounds.Bottom - Inset;
        Shape(_path, l, t, r, b, _cut, Slant);
        float h = _strokeW / 2;
        Shape(_strokePath, l + h, t + h, r - h, b - h, Math.Max(0, _cut - h * 0.6f), Slant);
        if (Gradient)
        {
            var stops = Theme.Beam;
            // magenta to amber (the head's near-white is kept for the beam itself: dark text needs the saturated part)
            int[] cols = { unchecked((int)stops[0].Color), unchecked((int)stops[1].Color), unchecked((int)stops[2].Color) };
            _fill.SetShader(new LinearGradient(l, 0, r, 0, cols, new[] { 0f, 0.55f, 1f }, Shader.TileMode.Clamp!));
        }
    }

    public override void Draw(Canvas canvas)
    {
        if (Gradient || (_fillColor >> 24) != 0)
        {
            if (!Gradient) _fill.Color = UiUtil.Col(_fillColor);
            _fill.Alpha = _alpha * (Gradient ? 255 : (int)(_fillColor >> 24)) / 255;
            canvas.DrawPath(_path, _fill);
        }
        if (_strokeW > 0 && (_strokeColor >> 24) != 0)
        {
            _stroke.Color = UiUtil.Col(_strokeColor);
            _stroke.Alpha = _alpha * (int)(_strokeColor >> 24) / 255;
            canvas.DrawPath(_strokePath, _stroke);
        }
    }

    public override void SetAlpha(int alpha) { _alpha = alpha; InvalidateSelf(); }
    public override void SetColorFilter(ColorFilter? colorFilter) { _fill.SetColorFilter(colorFilter); _stroke.SetColorFilter(colorFilter); InvalidateSelf(); }
#pragma warning disable CS0672, CA1422 // Opacity is obsolete on API 29+ but still called by older framework code
    public override int Opacity => (int)Format.Translucent;
#pragma warning restore CS0672, CA1422

    /// <summary>The shape's outline for elevation shadows and clipping.</summary>
    public override void GetOutline(Outline outline)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30)) outline.SetPath(_path);
        else base.GetOutline(outline);
    }
}

/// <summary>
/// The beam as a line: a horizontal gradient bar (magenta to hot) along the bottom of its bounds, or filling them when
/// <see cref="Height"/> is 0. Used under the open section tab, next to the PIT STOP label and on the library wordmark.
/// No red head: red is kept for the slowdown mark.
/// </summary>
public sealed class BeamLine : Drawable
{
    readonly Paint _p = new(PaintFlags.AntiAlias);
    readonly Android.Graphics.Path _path = new();
    int _alpha = 255;

    /// <summary>Bar height in px (0 = the whole bounds).</summary>
    public float Height { get; init; }
    /// <summary>Slant of the bar's ends (0 = square).</summary>
    public float Slant { get; init; } = 1f;
    /// <summary>Fade the tail in from transparent (a motion streak) instead of a solid magenta start.</summary>
    public bool Streak { get; init; } = true;

    protected override void OnBoundsChange(Rect bounds)
    {
        base.OnBoundsChange(bounds);
        float h = Height > 0 ? Height : bounds.Height();
        float t = bounds.Bottom - h, b = bounds.Bottom;
        CutDrawable.Shape(_path, bounds.Left, t, bounds.Right, b, 0, Slant);
        var stops = Theme.Beam;
        int[] cols = new int[stops.Length];
        float[] pos = new float[stops.Length];
        for (int i = 0; i < stops.Length; i++)
        {
            uint c = stops[i].Color;
            if (Streak && i == 0) c = Theme.WithAlpha(c, 0);
            cols[i] = unchecked((int)c);
            pos[i] = stops[i].At;
        }
        _p.SetShader(new LinearGradient(bounds.Left, 0, bounds.Right, 0, cols, pos, Shader.TileMode.Clamp!));
    }

    public override void Draw(Canvas canvas) { _p.Alpha = _alpha; canvas.DrawPath(_path, _p); }
    public override void SetAlpha(int alpha) { _alpha = alpha; InvalidateSelf(); }
    public override void SetColorFilter(ColorFilter? colorFilter) { _p.SetColorFilter(colorFilter); InvalidateSelf(); }
#pragma warning disable CS0672, CA1422 // Opacity is obsolete on API 29+ but still called by older framework code
    public override int Opacity => (int)Format.Translucent;
#pragma warning restore CS0672, CA1422
}

/// <summary>
/// The in-game menu panel's background: Night, its leading corner cut, and a glowing beam rim along the edge that faces
/// the game (the left edge in landscape, the top edge in portrait).
/// </summary>
public sealed class PanelRim : Drawable
{
    readonly Paint _fill = new(PaintFlags.AntiAlias) { Color = UiUtil.Surface };
    readonly Paint _rim = new(PaintFlags.AntiAlias);
    readonly Paint _glow = new(PaintFlags.AntiAlias);
    readonly Android.Graphics.Path _shape = new(), _edge = new();
    readonly bool _portrait;
    readonly float _cut, _w;

    /// <summary>portrait: the panel is a sheet under the game (rim on top); otherwise a column on the right.</summary>
    public PanelRim(bool portrait, float density)
    {
        _portrait = portrait;
        _cut = 28 * density;
        _w = 2 * density;
        _rim.SetStyle(Paint.Style.Stroke);
        _rim.StrokeWidth = _w;
        _glow.SetStyle(Paint.Style.Stroke);
        _glow.StrokeWidth = _w * 4;
        _glow.Alpha = 60;
    }

    protected override void OnBoundsChange(Rect b)
    {
        base.OnBoundsChange(b);
        float l = b.Left, t = b.Top, r = b.Right, bt = b.Bottom, h = _w / 2;
        _shape.Reset(); _edge.Reset();
        if (_portrait)
        {
            _shape.MoveTo(l + _cut, t); _shape.LineTo(r, t); _shape.LineTo(r, bt); _shape.LineTo(l, bt); _shape.LineTo(l, t + _cut); _shape.Close();
            _edge.MoveTo(l + h, t + _cut); _edge.LineTo(l + _cut, t + h); _edge.LineTo(r, t + h);
        }
        else
        {
            _shape.MoveTo(l + _cut, t); _shape.LineTo(r, t); _shape.LineTo(r, bt); _shape.LineTo(l, bt); _shape.LineTo(l, t + _cut); _shape.Close();
            _edge.MoveTo(l + _cut, t + h); _edge.LineTo(l + h, t + _cut); _edge.LineTo(l + h, bt);
        }
        // the rim runs magenta (far end) to hot (the cut corner, where the beam "enters")
        int mag = unchecked((int)Theme.Magenta), hot = unchecked((int)Theme.Amber);
        var shader = _portrait
            ? new LinearGradient(r, t, l, t, new[] { mag, mag, hot }, new[] { 0f, 0.6f, 1f }, Shader.TileMode.Clamp!)
            : new LinearGradient(l, bt, l, t, new[] { mag, mag, hot }, new[] { 0f, 0.6f, 1f }, Shader.TileMode.Clamp!);
        _rim.SetShader(shader);
        _glow.SetShader(shader);
    }

    public override void Draw(Canvas canvas)
    {
        canvas.DrawPath(_shape, _fill);
        canvas.DrawPath(_edge, _glow);
        canvas.DrawPath(_edge, _rim);
    }

    public override void SetAlpha(int alpha) { _fill.Alpha = alpha; InvalidateSelf(); }
    public override void SetColorFilter(ColorFilter? colorFilter) { _fill.SetColorFilter(colorFilter); InvalidateSelf(); }
#pragma warning disable CS0672, CA1422 // Opacity is obsolete on API 29+ but still called by older framework code
    public override int Opacity => (int)Format.Translucent;
#pragma warning restore CS0672, CA1422
}
