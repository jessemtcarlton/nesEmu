using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.Views;
using NesCore.Branding;

namespace NesAndroid;

/// <summary>
/// Android TV / Google TV on the Android side (TvMode.cs holds the decisions): finding out whether the app runs on a TV,
/// larger text there (<see cref="Wrap"/>, from each activity's AttachBaseContext), landscape and overscan-safe margins
/// (<see cref="Setup"/>), and the focus ring every screen shows for D-pad and controller navigation (<see cref="FocusRing"/>).
/// </summary>
public static class Tv
{
    static bool? _is, _touch;

    /// <summary>The app runs on a TV (television UI mode or the leanback feature). Asked once per run.</summary>
    public static bool Is(Context c)
    {
        if (_is is { } v) return v;
        // the UI mode type from the configuration, not UiModeManager: on some Android versions UiModeManager.CurrentModeType asks the
        // context for its display id, and an activity's context passed to AttachBaseContext has none yet (it threw at startup)
        int mode = 0;
        try { mode = (int)(c.Resources?.Configuration?.UiMode ?? 0) & (int)Android.Content.Res.UiMode.TypeMask; }
        catch (Java.Lang.Exception) { }
        bool leanback = c.PackageManager?.HasSystemFeature(PackageManager.FeatureLeanback) == true;
        _is = TvMode.IsTv(mode, leanback);
        return _is.Value;
    }

    /// <summary>The device has a touch screen (TVs and TV boxes do not).</summary>
    public static bool HasTouchscreen(Context c) => _touch ??= c.PackageManager?.HasSystemFeature(PackageManager.FeatureTouchscreen) == true;

    /// <summary>An activity's base context, with the text scaled up by <see cref="TvMode.TextScale"/> on a TV (10-foot reading).</summary>
    public static Context Wrap(Context? b)
    {
        ArgumentNullException.ThrowIfNull(b);
        if (!Is(b)) return b;
        var cfg = new Android.Content.Res.Configuration(b.Resources!.Configuration);
        cfg.FontScale *= TvMode.TextScale;
        return b.CreateConfigurationContext(cfg) ?? b;
    }

    /// <summary>After SetContentView: the focus ring for D-pad navigation (everywhere); on a TV also landscape and, except on
    /// the game screen (which places its own overlays), margins that keep the screen clear of the TV's overscan.</summary>
    public static void Setup(Activity a, bool gameScreen = false)
    {
        if (a.Window is { } w) FocusRing.Attach(w);
        if (!Is(a)) return;
        a.RequestedOrientation = ScreenOrientation.SensorLandscape;
        if (!gameScreen) Overscan(a.FindViewById(Android.Resource.Id.Content), a);
    }

    /// <summary>Overscan-safe padding (<see cref="TvMode.OverscanXDp"/>, <see cref="TvMode.OverscanYDp"/>) on a view, on a TV.</summary>
    public static void Overscan(View? v, Context c)
    {
        if (v == null || !Is(c)) return;
        float d = c.Resources!.DisplayMetrics!.Density;
        int x = (int)(TvMode.OverscanXDp * d), y = (int)(TvMode.OverscanYDp * d);
        v.SetPadding(x, y, x, y);
    }

    /// <summary>
    /// The intent to start for a document picker: itself when the device has the picker; for opening a file, a file manager's
    /// "get content" instead when it does not (most Google TV / Android TV devices leave the system picker out); null, after
    /// saying why, when nothing can. Any other intent is returned as it is.
    /// </summary>
    public static Intent? Picker(Activity a, Intent? i)
    {
        if (i?.Action is not (Intent.ActionOpenDocument or Intent.ActionCreateDocument or Intent.ActionOpenDocumentTree) || CanPick(a, i))
            return i;
        if (i.Action == Intent.ActionOpenDocument)
        {
            var get = new Intent(i);
            get.SetAction(Intent.ActionGetContent);
            if (CanPick(a, get)) return get;
        }
        string what = i.Action switch
        {
            Intent.ActionOpenDocumentTree => "This device has no folder picker. Games still open one at a time with \"Open file…\" or from a file manager (\"Open with\" BeamRacer).",
            Intent.ActionCreateDocument => "This device has no file picker to save with. Install a file manager app, then try again.",
            _ => "This device has no file picker. Install a file manager app, then try again.",
        };
        Android.Widget.Toast.MakeText(a, what, Android.Widget.ToastLength.Long)!.Show();
        return null;
    }

    /// <summary>Whether a real app handles the picker intent. Android TV answers the document pickers it leaves out with a
    /// stub that only says "You don't have an app that can do this", and its photo picker takes "get content" for any file
    /// type only to hand everything but pictures and videos on to that stub.</summary>
    public static bool CanPick(Context c, Intent i)
    {
        var pkg = i.ResolveActivity(c.PackageManager!)?.PackageName;
        return pkg != null && pkg != "com.android.tv.frameworkpackagestubs" && !pkg.Contains("photopicker", StringComparison.Ordinal);
    }
}

/// <summary>
/// The focus ring: when a view takes the focus outside touch mode (D-pad, remote, controller, keyboard), a cut-corner ring in
/// the theme's focus colour is drawn over it (its foreground), unless its background already draws one (the theme's chips and
/// buttons, UiUtil.Chip) or it is a list (lists draw their own selector, styles.xml). Touching the screen hides it again.
/// </summary>
public static class FocusRing
{
    /// <summary>Watches a window's focus (an activity's or a dialog's).</summary>
    public static void Attach(Window w)
    {
        var decor = w.DecorView;
        var vto = decor.ViewTreeObserver;
        if (vto == null) return;
        vto.GlobalFocusChange += (_, e) => { Clear(e.OldFocus); if (!IntoContent(e.NewFocus)) Show(e.NewFocus); };
        vto.TouchModeChange += (_, e) => { if (e.IsInTouchMode) Clear(decor.FindFocus()); else Show(decor.FindFocus()); };
        decor.Post(() => { var f = decor.FindFocus(); if (!IntoContent(f)) Show(f); }); // focused before this was attached
    }

    /// <summary>A dialog with views of its own (buttons, fields, lists): its window gets the ring too. Returns the dialog.</summary>
    public static T Attach<T>(T d) where T : Dialog
    {
        if (d.Window is { } w) Attach(w);
        return d;
    }

    /// <summary>A scroll container that took the focus itself (a screen opened from a remote before anything had the focus):
    /// the focus goes on to its first control, so the first press of OK does something and the ring marks a control.</summary>
    static bool IntoContent(View? v)
    {
        if (v is not (ScrollView or HorizontalScrollView) || v.IsInTouchMode) return false;
        foreach (var f in v.GetFocusables(FocusSearchDirection.Forward) ?? [])
            if (f != v && f.IsShown) { f.Post(() => { if (v.IsFocused) f.RequestFocus(); }); return true; }
        return false;
    }

    /// <summary>Marks the drawable the ring is, so only it is ever removed.</summary>
    sealed class Ring(uint outer, uint inner, float w, float cut) : LayerDrawable(Layers(outer, inner, w, cut))
    {
        static Drawable[] Layers(uint outer, uint inner, float w, float cut) => inner == 0
            ? new Drawable[] { new CutDrawable(0, outer, w, cut) }
            : new Drawable[] { new CutDrawable(0, outer, w, cut), new CutDrawable(0, inner, w * 0.8f, cut) { Inset = w } };
    }

    /// <summary>Whether a view gets the ring: not lists (their selector), not views whose background has its own focused
    /// state (the theme's StateListDrawables), not the game surface.</summary>
    static bool Needs(View v) => v is not AbsListView && v is not SurfaceView && v.Background is not StateListDrawable;

    static void Show(View? v)
    {
        if (v == null || v.IsInTouchMode || !Needs(v)) return;
        float d = v.Resources!.DisplayMetrics!.Density;
        var (outer, inner) = TvMode.FocusRing((uint)UiUtil.Panel.ToArgb(), gradient: false);
        v.Foreground = new Ring(outer, inner, 3 * d, Theme.Cut * d);
    }

    static void Clear(View? v)
    {
        if (v?.Foreground is Ring) v.Foreground = null;
    }
}
