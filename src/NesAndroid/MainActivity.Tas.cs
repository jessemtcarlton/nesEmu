using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using NesCore;

namespace NesAndroid;

// TAS basics: on-screen frame counter / lag counter / input display / rerecords / movie mode (NesCore.Osd: the same text as the
// desktop HUD), pause + frame advance in the menu and on an optional on-screen bar (so a touch d-pad / pad button can be held
// while advancing). Movies (record / play .nesmov / .fm2) are in the "Movie & netplay" section (MainActivity.Movie.cs).
// Also: the preferred display mode for the game's region on Android 6-10 (11+ uses Surface.setFrameRate, EmulatorHost.Pacing.cs).
public partial class MainActivity
{
    const string PrefOsd = "osd_items", PrefTasBar = "tas_bar";
    LinearLayout? _tasBar;
    Button? _tasPause;

    void LoadTasPrefs()
    {
        _host.Osd = (OsdItems)Store.GetInt(PrefOsd, 0);
        SetTasBar(Store.GetBoolean(PrefTasBar, false), persist: false);
    }

    void BuildTasRows()
    {
        Section("TAS tools");
        foreach (var (item, text) in new[] { (OsdItems.FrameCounter, "Frame counter"), (OsdItems.LagCounter, "Lag counter (red on a lag frame)"),
                     (OsdItems.InputDisplay, "Input display"), (OsdItems.Rerecords, "Rerecord count"), (OsdItems.MovieMode, "Movie mode (REC / PLAY)") })
        {
            var it = item;
            Toggle(text, () => (_host.Osd & it) != 0, on => SetOsd(on ? _host.Osd | it : _host.Osd & ~it));
        }
        var pause = PanelButton("Pause", TogglePause, () => _host.IsLoaded);
        _panelRefresh.Add(() => pause.Text = _host.UserPaused ? "Resume" : "Pause");
        Row(pause, PanelButton("Frame advance", DoFrameAdvance, () => _host.IsLoaded && !_host.NetplayActive),
            PanelButton("Reset lag count", () => { lock (_host.EmuLock) _host.Nes.ResetLagCount(); }, () => _host.IsLoaded));
        Toggle("Pause / frame-advance bar on screen", () => _tasBar?.Visibility == ViewStates.Visible, on => SetTasBar(on, persist: true));
    }

    void SetOsd(OsdItems items)
    {
        _host.Osd = items;
        Store.Edit()!.PutInt(PrefOsd, (int)items)!.Apply();
    }

    void DoFrameAdvance()
    {
        if (!_host.FrameAdvance()) Toast.MakeText(this, "Frame advance is not available now", ToastLength.Short)!.Show();
        UpdateTasBar();
    }

    // ------------------------------------------------------------ on-screen bar
    void CreateTasBar(GameLayout root)
    {
        float d = Resources!.DisplayMetrics!.Density;
        _tasBar = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal, Visibility = ViewStates.Gone };
        Button B(string text, Action a)
        {
            var b = new Button(this) { Text = text, TextSize = 16, Focusable = false };
            b.SetAllCaps(false);
            b.SetTextColor(Color.White);
            b.SetBackgroundColor(Color.Argb(110, 0, 0, 0));
            b.SetMinWidth(0); b.SetMinimumWidth(0); b.SetMinHeight(0); b.SetMinimumHeight(0);
            b.SetPadding((int)(14 * d), (int)(6 * d), (int)(14 * d), (int)(6 * d));
            b.Click += (_, _) => a();
            _tasBar.AddView(b, new LinearLayout.LayoutParams(-2, -2) { RightMargin = (int)(6 * d) });
            return b;
        }
        _tasPause = B("⏸", () => { if (_host.IsLoaded) TogglePause(); UpdateTasBar(); });
        B("▶|", DoFrameAdvance);
        root.TasBar = _tasBar;
        root.AddView(_tasBar);
    }

    void SetTasBar(bool on, bool persist)
    {
        if (_tasBar == null) return;
        _tasBar.Visibility = on ? ViewStates.Visible : ViewStates.Gone;
        if (persist) Store.Edit()!.PutBoolean(PrefTasBar, on)!.Apply();
        UpdateTasBar();
    }

    void UpdateTasBar()
    {
        if (_tasPause == null) return;
        string t = _host.UserPaused ? "▶" : "⏸";
        if (_tasPause.Text != t) _tasPause.Text = t;
    }

    // ------------------------------------------------------------ OSD text (drawn by the info overlay, MainActivity.Movie.cs)
    static Color OsdAndroidColor(OsdColor c) => c switch
    {
        OsdColor.Red => Color.Rgb(255, 80, 80), OsdColor.Green => Color.Rgb(110, 255, 110), OsdColor.Cyan => Color.Rgb(120, 220, 255), _ => Color.White,
    };

    /// <summary>The info overlay's text: <paramref name="info"/> (netplay / movie status) followed by the OSD lines in their colours.
    /// <paramref name="key"/> changes whenever the text or a colour does.</summary>
    Java.Lang.ICharSequence InfoWithOsd(string info, out string key)
    {
        var items = _host.Osd;
        if (items == OsdItems.None || !_host.IsLoaded) { key = info; return new Java.Lang.String(info); }
        var lines = Osd.Lines(items, _host.GetOsd());
        var sb = new SpannableStringBuilder(info);
        var k = new System.Text.StringBuilder(info);
        foreach (var l in lines)
        {
            if (sb.Length() > 0) sb.Append("\n");
            int start = sb.Length();
            sb.Append(l.Text);
            sb.SetSpan(new ForegroundColorSpan(OsdAndroidColor(l.Color)), start, sb.Length(), SpanTypes.ExclusiveExclusive);
            k.Append('\n').Append(l.Text).Append((int)l.Color);
        }
        key = k.ToString();
        return sb;
    }

    /// <summary>Info overlay refresh period: fast enough for a running frame counter while the OSD is on.</summary>
    int InfoIntervalMs => _host.Osd != OsdItems.None ? 50 : 250;

    // ------------------------------------------------------------ display mode (Android 6-10)
    /// <summary>
    /// Android 11+ gets the game's rate through Surface.setFrameRate (EmulatorHost.RequestFrameRate: 60 Hz NTSC, 50 Hz PAL, or a
    /// multiple). Older versions have no such call: there the window asks for the display mode (same resolution) whose refresh is
    /// a whole multiple of the game's frame rate, if the display has one (e.g. 50 Hz on a TV for a PAL game); otherwise the
    /// system default is left alone.
    /// </summary>
    void ApplyPreferredDisplayMode()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30) || !OperatingSystem.IsAndroidVersionAtLeast(23)) return;
        try
        {
            var disp = WindowManager!.DefaultDisplay!;
            var cur = disp.GetMode()!;
            double fps = _host.Nes.Region == NesCore.Region.Pal ? EmulatorHost.PalFps : EmulatorHost.NtscFps;
            int best = 0;
            float bestHz = 0;
            double bestErr = 0.005; // within 0.5%: the vsync pacing's audio resampling absorbs the rest
            foreach (var m in disp.GetSupportedModes() ?? [])
            {
                if (m.PhysicalWidth != cur.PhysicalWidth || m.PhysicalHeight != cur.PhysicalHeight) continue;
                double n = Math.Round(m.RefreshRate / fps);
                if (n < 1) continue;
                double err = Math.Abs(m.RefreshRate / n - fps) / fps;
                if (err < bestErr - 1e-9 || (best != 0 && Math.Abs(err - bestErr) <= 1e-9 && m.RefreshRate < bestHz)) // equal fit: the lower rate
                { bestErr = err; best = m.ModeId; bestHz = m.RefreshRate; }
            }
            var lp = Window!.Attributes!;
            if (lp.PreferredDisplayModeId == best) return;
            lp.PreferredDisplayModeId = best; // 0 = no preference
            Window.Attributes = lp;
        }
        catch { }
    }
}
