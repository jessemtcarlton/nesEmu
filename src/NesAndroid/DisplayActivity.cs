using Android.Content;
using Android.Content.PM;
using Android.Views;
using NesCore.Display;

namespace NesAndroid;

/// <summary>Persistence of <see cref="DisplayOptions"/> in the app's SharedPreferences.</summary>
public static class DisplayPrefs
{
    const string Prefs = "nesemu", Key = "display";

    /// <summary>The look the app had before display options existed: 4:3 letterbox, no integer scaling, nearest.</summary>
    public static DisplayOptions Default => new() { Aspect = AspectMode.Stretch43, IntegerScaling = false, Filter = FilterMode.Nearest };

    public static DisplayOptions Load(Context c) =>
        DisplayOptions.Parse(c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetString(Key, null), Default);

    /// <summary>Renderer: OpenGL ES 3 shaders (default) or the Canvas fallback.</summary>
    public static bool LoadGl(Context c) => c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean("renderer_gl", true);
    public static void SaveGl(Context c, bool v) => c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutBoolean("renderer_gl", v)!.Apply();
    /// <summary>Lock emulation to the display refresh (vsync + audio rate control).</summary>
    public static bool LoadVsync(Context c) => c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean("vsync_lock", true);
    public static void SaveVsync(Context c, bool v) => c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutBoolean("vsync_lock", v)!.Apply();

    public static void Save(Context c, DisplayOptions o) =>
        c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutString(Key, o.Serialize())!.Apply();
}

/// <summary>Aspect ratio, integer scaling, rotation and the CRT's mounting, overscan crop, filter, scanline strength and the monochrome Game Boy colours. Every
/// change is saved immediately; MainActivity reloads on resume.</summary>
[Activity(Label = "Display", Theme = "@style/BeamRacer",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class DisplayActivity : Activity
{
    DisplayOptions _o = null!;
    readonly List<Action> _refresh = new();
    int _p4, _p8;

    protected override void AttachBaseContext(Android.Content.Context? @base) => base.AttachBaseContext(Tv.Wrap(@base)); // larger text on a TV

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _o = DisplayPrefs.Load(this);
        float d = Resources!.DisplayMetrics!.Density;
        _p4 = (int)(4 * d); _p8 = (int)(8 * d);
        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetPadding(_p8, _p8, _p8, _p8);
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        frame.AddView(root, new FrameLayout.LayoutParams(-1, -1));

        var title = UiUtil.TitleText(this, "", 22);
        title.Text = "Display";
        root.AddView(HelpActivity.TitleRow(this, title, NesCore.Help.HelpTopics.AndroidDisplay)); // context help

        var list = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        var sv = new ScrollView(this);
        sv.AddView(list);
        root.AddView(sv, new LinearLayout.LayoutParams(-1, 0, 1f) { TopMargin = _p8 });

        AddHeader(list, "Aspect ratio");
        AddChoice(list, new[] { "Square 1:1", "NTSC 8:7", "4:3 stretch" }, () => (int)_o.Aspect, i => _o.Aspect = (AspectMode)i);
        var integer = UiUtil.Btn(this, "");
        integer.Click += (_, _) => { _o.IntegerScaling = !_o.IntegerScaling; Changed(); };
        _refresh.Add(() => integer.Text = "Integer scaling: " + (_o.IntegerScaling ? "ON" : "off"));
        list.AddView(integer, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });

        AddHeader(list, "Rotation (90\u00b0: vertical arcade games upright)");
        AddChoice(list, new[] { "None", "90\u00b0", "180\u00b0", "270\u00b0" }, () => (int)_o.Rotation, i => _o.Rotation = (PictureRotation)i);
        AddHeader(list, "CRT mounting (Scanlines and CRT filters)");
        AddChoice(list, new[] { "Standing", "On its side" }, () => (int)_o.Tube, i => _o.Tube = (TubeOrientation)i);
        var tubeNote = UiUtil.Mono(this, 11);
        tubeNote.SetTextColor(UiUtil.Dim);
        tubeNote.Text = "On its side, the scanlines and the phosphor mask run down the screen, as on the monitor of a vertical arcade cabinet. With the picture turned 90\u00b0 too, a vertical game gets one scanline per line it draws.";
        list.AddView(tubeNote);

        AddHeader(list, "Video signal (with any filter)");
        AddChoice(list, new[] { "RGB", "S-Video", "Composite", "RF" }, () => (int)_o.Signal, i => _o.Signal = (SignalMode)i);
        var merge = UiUtil.Btn(this, "");
        merge.Click += (_, _) => { _o.NtscMergeFields = !_o.NtscMergeFields; Changed(); };
        _refresh.Add(() => merge.Text = "Composite: blend alternate fields (CRT look): " + (_o.NtscMergeFields ? "ON" : "off"));
        list.AddView(merge, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });
        AddSlider(list, "TV tint", () => _o.SignalHue, v => _o.SignalHue = v, -45, 45, "\u00b0");
        AddSlider(list, "TV colour", () => _o.SignalSaturation, v => _o.SignalSaturation = v, 0, 200);
        AddSlider(list, "TV sharpness", () => _o.SignalSharpness, v => _o.SignalSharpness = v);
        var note = UiUtil.Mono(this, 11);
        note.SetTextColor(UiUtil.Dim);
        note.Text = "The cable between the console and the TV. S-Video softens the colour; composite adds colour bleed, rainbow fringes and dot crawl; RF adds the aerial's noise. The signal is decoded on the CPU every frame: the heaviest option, best on a fast phone. Any filter draws it, so composite goes with scanlines or CRT.";
        list.AddView(note);

        AddHeader(list, "Filter");
        AddChoice(list, new[] { "Nearest", "Smooth", "Scanlines" }, () => (int)_o.Filter, i => _o.Filter = (FilterMode)i);
        AddChoice(list, new[] { "CRT", "Sharp bilinear" }, () => _o.Filter == FilterMode.Crt ? 0 : _o.Filter == FilterMode.SharpBilinear ? 1 : -1,
            i => _o.Filter = i == 0 ? FilterMode.Crt : FilterMode.SharpBilinear);
        var curve = UiUtil.Btn(this, "");
        curve.Click += (_, _) => { _o.CrtCurvature = !_o.CrtCurvature; Changed(); };
        _refresh.Add(() => curve.Text = "CRT: curved screen (OpenGL): " + (_o.CrtCurvature ? "ON" : "off"));
        list.AddView(curve, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });
        AddHeader(list, "TV frame (with any filter)");
        AddChoice(list, new[] { "None", "70s wood", "80s silver" }, () => (int)_o.TvFrame, i => _o.TvFrame = (TvFrameStyle)i);
        AddChoice(list, new[] { "90s black", "Arcade" }, () => (int)_o.TvFrame - 3, i => _o.TvFrame = (TvFrameStyle)(i + 3));
        AddChoice(list, new[] { "Brick handheld", "Pocket", "Wide", "Tiny" }, // the tiny handheld comes after PlatformFrame in the enum
            () => _o.TvFrame == TvFrameStyle.HandheldTiny ? 3 : (int)_o.TvFrame - 5,
            i => _o.TvFrame = i == 3 ? TvFrameStyle.HandheldTiny : (TvFrameStyle)(i + 5));
        var glass = UiUtil.Btn(this, "");
        glass.Click += (_, _) => { _o.TvGlass = !_o.TvGlass; Changed(); };
        _refresh.Add(() => glass.Text = "Frame: glass over the picture (reflections, LCD grid): " + (_o.TvGlass ? "ON" : "off (pure pixels)"));
        list.AddView(glass, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });

        // handheld systems' games have their own frame (NesCore SystemFrames.For): by default the matching handheld
        AddHeader(list, "Handheld games' frame (Game Boy, Color, Advance, Pokémon Mini)");
        AddChoice(list, new[] { "Auto", "None", "Same as TV" }, () => (int)_o.HandheldFrame, i => _o.HandheldFrame = (HandheldFrameChoice)i);
        AddChoice(list, new[] { "Brick", "Pocket", "Wide", "Tiny" }, () => (int)_o.HandheldFrame - 3, i => _o.HandheldFrame = (HandheldFrameChoice)(i + 3));
        var handNote = UiUtil.Mono(this, 11);
        handNote.SetTextColor(UiUtil.Dim);
        handNote.Text = "Auto: the grey brick for Game Boy games, the pocket handheld for Game Boy Color, the wide one for Game Boy Advance, the tiny one for Pokémon Mini. The handheld's LCD replaces the Scanlines and CRT filters; a rotated picture has no handheld frame.";
        list.AddView(handNote);
        AddHeader(list, "Handheld shell (pocket and wide)");
        AddChoice(list, new[] { "Indigo", "Red", "Sea blue", "Yellow" }, () => (int)_o.HandheldShell, i => _o.HandheldShell = (HandheldShell)i);
        AddChoice(list, new[] { "Lime", "Clear purple", "Clear smoke" }, () => (int)_o.HandheldShell - 4, i => _o.HandheldShell = (HandheldShell)(i + 4));
        var backlight = UiUtil.Btn(this, "");
        backlight.Click += (_, _) => { _o.HandheldBacklight = !_o.HandheldBacklight; Changed(); };
        _refresh.Add(() => backlight.Text = "Handheld: backlit screen: " + (_o.HandheldBacklight ? "ON" : "off (unlit, reflective)"));
        list.AddView(backlight, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });

        var scanLabel = UiUtil.Mono(this, 13);
        scanLabel.SetPadding(0, _p8, 0, 0);
        var seek = new SeekBar(this) { Max = 100 };
        UiUtil.StyleSeek(this, seek); // the control tokens (NesCore.Branding.ControlTokens)
        seek.ProgressChanged += (_, e) => { if (e.FromUser) { _o.ScanlineStrength = e.Progress; Changed(); } };
        _refresh.Add(() => { scanLabel.Text = "Scanline darkness: " + _o.ScanlineStrength + "%"; if (seek.Progress != _o.ScanlineStrength) seek.Progress = _o.ScanlineStrength; });
        list.AddView(scanLabel);
        list.AddView(seek);
        AddSlider(list, "CRT glow (bloom)", () => _o.CrtBloom, v => _o.CrtBloom = v);
        AddSlider(list, "CRT phosphor mask strength", () => _o.CrtMaskStrength, v => _o.CrtMaskStrength = v);
        AddHeader(list, "CRT phosphor mask (Auto: the TV frame's era)");
        AddChoice(list, new[] { "Auto", "Aperture grille", "Slot" }, () => (int)_o.CrtMaskType, i => _o.CrtMaskType = (CrtMaskChoice)i);
        AddChoice(list, new[] { "Dot (shadow mask)", "None" }, () => (int)_o.CrtMaskType - 3, i => _o.CrtMaskType = (CrtMaskChoice)(i + 3));

        AddHeader(list, "Game Boy colours");
        AddChoice(list, new[] { "Greyscale", "Classic green" }, () => (int)_o.GameBoyPalette, i => _o.GameBoyPalette = (GameBoyPalette)i);

        AddHeader(list, "Renderer and timing");
        var gl = UiUtil.Btn(this, "");
        gl.Click += (_, _) => { DisplayPrefs.SaveGl(this, !DisplayPrefs.LoadGl(this)); Refresh(); };
        _refresh.Add(() => gl.Text = "Renderer: " + (DisplayPrefs.LoadGl(this) ? "OpenGL ES (GPU shaders)" : "Canvas (fallback)"));
        list.AddView(gl, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });
        var vs = UiUtil.Btn(this, "");
        vs.Click += (_, _) => { DisplayPrefs.SaveVsync(this, !DisplayPrefs.LoadVsync(this)); Refresh(); };
        _refresh.Add(() => vs.Text = "Lock to display refresh (smooth, audio rate control): " + (DisplayPrefs.LoadVsync(this) ? "ON" : "off"));
        list.AddView(vs, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });

        AddHeader(list, "Overscan crop (pixels)");
        AddStepper(list, "Top", () => _o.CropTop, v => _o.CropTop = v);
        AddStepper(list, "Bottom", () => _o.CropBottom, v => _o.CropBottom = v);
        AddStepper(list, "Left", () => _o.CropLeft, v => _o.CropLeft = v);
        AddStepper(list, "Right", () => _o.CropRight, v => _o.CropRight = v);
        var tv = UiUtil.Btn(this, "TV-like: crop 8 top and bottom");
        tv.Click += (_, _) => { _o.CropTop = _o.CropBottom = 8; _o.CropLeft = _o.CropRight = 0; Changed(); };
        var none = UiUtil.Btn(this, "No crop");
        none.Click += (_, _) => { _o.CropTop = _o.CropBottom = _o.CropLeft = _o.CropRight = 0; Changed(); };
        var pre = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        pre.AddView(tv, new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = _p4 });
        pre.AddView(none, new LinearLayout.LayoutParams(0, -2, 1f));
        list.AddView(pre, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });

        var reset = UiUtil.Btn(this, "Reset to defaults");
        reset.Click += (_, _) => { _o = DisplayPrefs.Default; Changed(); };
        var done = UiUtil.Btn(this, "Done");
        done.Click += (_, _) => Finish();
        var bottom = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        bottom.AddView(reset, new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = _p4 });
        bottom.AddView(done, new LinearLayout.LayoutParams(0, -2, 1f));
        root.AddView(bottom, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p8 });

        SetContentView(frame);
        Tv.Setup(this); // focus ring; on a TV landscape and overscan margins
        Refresh();
    }

    void AddHeader(LinearLayout l, string text)
    {
        var t = UiUtil.Header(this, text);
        t.SetPadding(0, _p8 * 3, 0, _p8);
        l.AddView(t);
    }

    /// <summary>A slider from <paramref name="min"/> to <paramref name="max"/> (0..100 % by default) with its label.</summary>
    void AddSlider(LinearLayout l, string name, Func<int> get, Action<int> set, int min = 0, int max = 100, string unit = "%")
    {
        var label = UiUtil.Mono(this, 13);
        label.SetPadding(0, _p8, 0, 0);
        var bar = new SeekBar(this) { Max = max - min }; // a SeekBar starts at 0: its progress is the value less min
        UiUtil.StyleSeek(this, bar); // the control tokens (NesCore.Branding.ControlTokens)
        bar.ProgressChanged += (_, e) => { if (e.FromUser) { set(e.Progress + min); Changed(); } };
        _refresh.Add(() => { int v = get(); label.Text = name + ": " + (min < 0 && v > 0 ? "+" : "") + v + unit; if (bar.Progress != v - min) bar.Progress = v - min; });
        l.AddView(label);
        l.AddView(bar);
    }

    void AddChoice(LinearLayout l, string[] names, Func<int> get, Action<int> set)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        var btns = new Button[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            int idx = i;
            btns[i] = UiUtil.Btn(this, names[i]);
            btns[i].Click += (_, _) => { set(idx); Changed(); };
            row.AddView(btns[i], new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = i < names.Length - 1 ? _p4 : 0 });
        }
        _refresh.Add(() =>
        {
            int cur = get();
            for (int i = 0; i < btns.Length; i++) UiUtil.Select(this, btns[i], i == cur);
        });
        l.AddView(row, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });
    }

    void AddStepper(LinearLayout l, string name, Func<int> get, Action<int> set)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var label = UiUtil.Mono(this, 13);
        var minus = UiUtil.Btn(this, "  -  "); var plus = UiUtil.Btn(this, "  +  ");
        minus.Click += (_, _) => { set(Math.Max(0, get() - 1)); Changed(); };
        plus.Click += (_, _) => { set(Math.Min(DisplayOptions.MaxCrop, get() + 1)); Changed(); };
        _refresh.Add(() => label.Text = $"{name,-7}{get(),2}");
        row.AddView(label, new LinearLayout.LayoutParams(0, -2, 1f));
        row.AddView(minus, new LinearLayout.LayoutParams(-2, -2) { RightMargin = _p4 });
        row.AddView(plus);
        l.AddView(row, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });
    }

    void Changed()
    {
        _o = _o.Normalize();
        DisplayPrefs.Save(this, _o);
        Refresh();
    }

    void Refresh() { foreach (var r in _refresh) r(); }
}
