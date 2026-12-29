using System.Globalization;
using Android.Content.PM;
using Android.Graphics;
using Android.Views;
using Android.Content;
using NesCore.Display;
using NesCore.Vr;

namespace NesAndroid;

/// <summary>Menu > 3-D: how Famicom 3D System and Master System 3-D glasses games show, and the Cardboard view (the phone in a
/// Google Cardboard-style viewer: landscape, both eyes side by side, pre-warped for the viewer's lenses). The viewer's lens
/// profile comes from its QR code (scanned with the camera; a short link is fetched from the internet only when the user says
/// so), or is typed in; the generic Cardboard v2 profile is the default. Back or a long press on the picture leaves the view.</summary>
public partial class MainActivity
{
    const int RequestCardboardCamera = 101;
    const string PrefGlassesView = "glasses_view", PrefCardboardParams = "cardboard_params", PrefCardboardSize = "cardboard_size", PrefAnaglyph = "anaglyph";
    /// <summary>The glasses views as stored ("off", then the Virtual Boy display keys in StereoView order).</summary>
    static readonly string[] GlassesKeys = ["off", "anaglyph", "left", "sidebyside", "crosseye"];
    /// <summary>The camera picture the QR scanner reads (square: the same either way up).</summary>
    const int ScanSize = 480;
    /// <summary>Most redirects followed when a viewer's short link is fetched.</summary>
    const int MaxRedirects = 5;

    bool _cardboard;
    ScreenOrientation _orientationBefore;

    /// <summary>The viewer profile in the settings (the generic Cardboard v2 one when none was set or it does not decode).</summary>
    CardboardParams ViewerProfile
    {
        get
        {
            string? s = Store.GetString(PrefCardboardParams, null);
            if (string.IsNullOrEmpty(s)) return CardboardParams.Default;
            try { return CardboardParams.Decode(CardboardParams.FromBase64Url(s)); }
            catch (InvalidDataException) { return CardboardParams.Default; }
        }
    }

    void SaveViewerProfile(CardboardParams p)
    {
        Store.Edit()!.PutString(PrefCardboardParams, p.ToBase64Url())!.Apply();
        if (_cardboard) _host.Cardboard = p;
    }

    /// <summary>LoadSnesGbaPrefs: the glasses view and the Cardboard picture size.</summary>
    void LoadStereoPrefs()
    {
        int g = Math.Max(0, Array.IndexOf(GlassesKeys, Store.GetString(PrefGlassesView, "off")));
        _host.SetGlassesView(g == 0 ? null : (StereoView)(g - 1));
        _host.CardboardScreenSize = Math.Clamp(Store.GetInt(PrefCardboardSize, 40), 10, 120) / 100f;
        _host.AnaglyphSetting = (AnaglyphMode)Math.Clamp(Store.GetInt(PrefAnaglyph, (int)AnaglyphMode.Auto), 0, 2);
    }

    /// <summary>Menu > Cardboard &amp; 3-D: the Cardboard view for every system (the button also sits at the top of the menu), the
    /// 3-D glasses games' view (NES and Master System only) and red / blue pictures for the games that draw their own.</summary>
    void BuildStereoRows()
    {
        Section(MenuScope.Cardboard);
        Row(PanelButton("Cardboard view", Leave(EnterCardboard), () => _host.IsLoaded, primary: true), PanelButton("Cardboard viewer…", Leave(ShowCardboardSettings)));
        Caption(CardboardHint);
        if (Shows(MenuScope.Glasses))
        {
            Choice("3-D glasses games", ["Off", "Anaglyph", "Left eye", "Side by side", "Cross-eye"],
                () => Math.Max(0, Array.IndexOf(GlassesKeys, Store.GetString(PrefGlassesView, "off"))), i =>
                {
                    i = Math.Clamp(i, 0, GlassesKeys.Length - 1);
                    Store.Edit()!.PutString(PrefGlassesView, GlassesKeys[i])!.Apply();
                    _host.SetGlassesView(i == 0 ? null : (StereoView)(i - 1));
                }, () => true, 3);
            Caption(() => GlassesHint + (_host.GlassesActive ? " This game is driving its 3-D glasses now." : ""));
        }
        if (Shows(MenuScope.Anaglyph))
        {
            Choice("Red / blue 3-D pictures in Cardboard", ["Off", "Auto", "Split"], () => (int)_host.AnaglyphSetting, i =>
            {
                _host.AnaglyphSetting = (AnaglyphMode)Math.Clamp(i, 0, 2);
                Store.Edit()!.PutInt(PrefAnaglyph, (int)_host.AnaglyphSetting)!.Apply();
            });
            Caption(() => "Some games draw their own 3-D mode for red / blue paper glasses (the US Rad Racer: press Select while racing). "
                + "Split gives each eye its colour's picture in the Cardboard view, in grey, in any game. Auto does it only for the games "
                + "it knows: the US Rad Racer while its 3-D mode is on, The 3-D Battles of WorldRunner always. Any other game is not split by Auto."
                + (_host.AnaglyphShown ? " Splitting now." : ""));
        }
    }

    /// <summary>What the Cardboard view will show for the running game.</summary>
    string CardboardHint()
    {
        string how = !_host.IsLoaded ? "Virtual Boy and 3-D glasses games show in 3-D, everything else on a big flat screen."
            : _host.RunningSystem == NesCore.Systems.ConsoleSystem.VirtualBoy ? "This Virtual Boy game shows in 3-D, each eye its own picture."
            : _host.GlassesActive ? "This game is driving its 3-D glasses: it shows in 3-D."
            : _host.AnaglyphShown ? "This game's red / blue picture is split between the eyes: it shows in 3-D."
            : Shows(MenuScope.Glasses) ? "This game shows on a big flat screen (3-D glasses games show in 3-D while their 3-D mode is on)."
            : "This game shows on a big flat screen.";
        return "Put the phone in a Cardboard-style viewer and play with a controller. " + how
            + " Leave with Back or a long press on the screen. Viewer: " + ViewerName(ViewerProfile) + ".";
    }

    /// <summary>The 3-D glasses row's caption for the running system.</summary>
    string GlassesHint => !_host.IsLoaded
        ? "For Famicom 3D System and Master System 3-D glasses games (each eye's picture on alternate frames): Off shows them as they come; the other views show both eyes at once while the game drives the glasses."
        : _host.SmsActive
        ? "For Master System 3-D glasses games (each eye's picture on alternate frames): Off shows them as they come; the other views show both eyes at once while the game drives the glasses."
        : "For Famicom 3D System games (each eye's picture on alternate frames; Highway Star, Famicom Grand Prix II): Off shows them as they come; the other views show both eyes at once while the game drives the glasses.";

    static string ViewerName(CardboardParams p) =>
        p == CardboardParams.Default ? "generic Cardboard v2" : p == CardboardParams.CardboardV1 ? "Cardboard (2014)"
        : string.Join(" ", new[] { p.Vendor, p.Model }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } n ? n : "custom";

    // ------------------------------------------------------------------ finding it: the 3-D button and the hint

    TextView _vrButton = null!;
    /// <summary>The 3-D hint was given for the running game (once per game).</summary>
    bool _hint3dShown;

    /// <summary>OnCreate: the 3-D button left of the menu button (a cut chip, "3-D"), shown while the running game can show in
    /// 3-D in the Cardboard view (a Virtual Boy game, a 3-D glasses game with its 3-D on, a red / blue picture). A tap opens the
    /// Cardboard view. Touch only: pads and remotes reach the view from the menu's top row.</summary>
    void CreateVrButton(GameLayout root)
    {
        float d = Resources!.DisplayMetrics!.Density;
        _vrButton = new TextView(this) { Text = "3-D", Typeface = UiUtil.Semi(this), TextSize = 15, Focusable = false, Clickable = true, LetterSpacing = 0.06f };
        _vrButton.SetTextColor(UiUtil.Fg);
        _vrButton.Background = UiUtil.Chip(this, UiUtil.Panel);
        _vrButton.SetPadding((int)(12 * d), (int)(6 * d), (int)(12 * d), (int)(6 * d));
        _vrButton.ContentDescription = "Cardboard view: play this game in 3-D in a phone VR viewer";
        _vrButton.Visibility = ViewStates.Gone;
        _vrButton.Click += (_, _) => EnterCardboard();
        root.VrButton = _vrButton;
        root.AddView(_vrButton);
        _host.AnaglyphStarted += () => RunOnUiThread(() => { UpdateVrButton(); Hint3d(); });
    }

    /// <summary>Whether the running game shows in 3-D in the Cardboard view now.</summary>
    bool Game3d => _host.IsLoaded && (_host.RunningSystem == NesCore.Systems.ConsoleSystem.VirtualBoy || _host.GlassesActive
        || _host.AnaglyphSeen || _host.AnaglyphSetting == AnaglyphMode.Auto && _host.AnaglyphShown); // Auto on a listed Split game: always

    /// <summary>Shows or hides the 3-D button (UpdateInfo's tick and the game's start).</summary>
    void UpdateVrButton()
    {
        if (_vrButton == null) return;
        var v = Game3d && !_cardboard && !_menuOpen ? ViewStates.Visible : ViewStates.Gone;
        if (_vrButton.Visibility == v) return;
        _vrButton.Visibility = v;
        if (v == ViewStates.Visible) Hint3d();
    }

    /// <summary>LoadRomFromUri: a new game, a new hint.</summary>
    void GameStarted3D()
    {
        _hint3dShown = false;
        UpdateVrButton();
    }

    /// <summary>Once per game, when it can show in 3-D: where the Cardboard view is.</summary>
    void Hint3d()
    {
        if (_hint3dShown || !Game3d || _cardboard) return;
        _hint3dShown = true;
        // short: Android shows two lines of a toast at most. The 3-D button is touch only, so the words name the menu too (a TV
        // or a controller has no button to tap).
        string what = _host.RunningSystem == NesCore.Systems.ConsoleSystem.VirtualBoy ? "3-D game"
            : _host.GlassesActive ? "3-D glasses mode" : "Red / blue 3-D";
        Toast.MakeText(this, what + ": tap 3-D at the top, or open Menu > Cardboard & 3-D", ToastLength.Long)!.Show();
    }

    // ------------------------------------------------------------------ the menu audit (tools/NesTest menuaudit)

    /// <summary>The test hook behind <c>adb shell am start ... --ez menu_dump true</c> (with a game to open): once the game runs,
    /// opens the menu and logs every row it shows (tag BeamRacerMenu: system, section, text), for NesTest menuaudit. Reads and
    /// writes nothing else.</summary>
    void MenuDumpFromIntent(Intent? i)
    {
        if (i == null || !i.GetBooleanExtra("menu_dump", false)) return;
        i.PutExtra("menu_dump", false); // once
        ScheduleMenuDump(0);
    }

    /// <summary>Waits (up to two minutes) for a game to load, then opens the menu and logs it: the game may be opened from the
    /// library after the launch.</summary>
    void ScheduleMenuDump(int tries)
    {
        _surface.PostDelayed(() =>
        {
            if (_destroyed) return;
            if (!_host.IsLoaded) { if (tries < 60) ScheduleMenuDump(tries + 1); return; }
            OpenMenu();
            _panelList.PostDelayed(DumpMenu, 500);
        }, 2000);
    }

    void DumpMenu()
    {
        string sys = _host.RunningSystem.ToString();
        void Walk(View v, string section)
        {
            if (v.Visibility != ViewStates.Visible) return;
            if (v is Spinner sp) { if (sp.SelectedItem?.ToString() is { Length: > 0 } t) Log(section, t); return; }
            if (v is TextView tv) { if (tv.Text is { Length: > 0 } t) Log(section, t.Replace('\n', ' ')); return; }
            if (v is ViewGroup g) for (int k = 0; k < g.ChildCount; k++) Walk(g.GetChildAt(k)!, section);
        }
        void Log(string section, string text) => Android.Util.Log.Info("BeamRacerMenu", sys + "\t" + section + "\t" + text);
        for (int k = 0; k < _panelList.ChildCount; k++)
        {
            var v = _panelList.GetChildAt(k)!;
            int at = _sections.FindIndex(x => x.body == v || x.header == v);
            if (at < 0) { Walk(v, "(top)"); continue; }
            if (_sections[at].header.Visibility != ViewStates.Visible) continue; // a section with no row showing is hidden (TidySections)
            if (_sections[at].header == v) { Log(_sections[at].name, "(section)"); continue; }
            bool folded = v.Visibility != ViewStates.Visible;
            v.Visibility = ViewStates.Visible; // a folded section's rows count too
            Walk(v, _sections[at].name);
            if (folded) v.Visibility = ViewStates.Gone;
        }
        Android.Util.Log.Info("BeamRacerMenu", sys + "\t(end)\t" + _sections.Count + " sections");
    }

    // ------------------------------------------------------------------ the view

    void EnterCardboard()
    {
        if (_cardboard || !_host.IsLoaded) return;
        _cardboard = true;
        _orientationBefore = RequestedOrientation;
        RequestedOrientation = ScreenOrientation.SensorLandscape;
        var m = Resources!.DisplayMetrics!;
        _host.ScreenXdpi = m.Xdpi > 50 ? m.Xdpi : (float)m.DensityDpi;
        _host.ScreenYdpi = m.Ydpi > 50 ? m.Ydpi : (float)m.DensityDpi;
        _host.Cardboard = ViewerProfile;
        GameLayout.FullScreen = true;
        SetCardboardChrome(false);
        _surface.LongClickable = true;
        ApplyImmersive();
        UpdateBackCallback(); // MainActivity.Tv.cs
        Toast.MakeText(this, "Cardboard view: Back or a long press to leave", ToastLength.Short)!.Show();
    }

    void ExitCardboard()
    {
        if (!_cardboard) return;
        _cardboard = false;
        _host.Cardboard = null;
        GameLayout.FullScreen = false;
        SetCardboardChrome(true);
        _surface.LongClickable = false;
        RequestedOrientation = _orientationBefore;
        UpdateBackCallback();
    }

    /// <summary>Hides (or shows again) everything over the picture: the touch controls, the menu button, the FPS and info text.</summary>
    void SetCardboardChrome(bool show)
    {
        if (_surface.Parent is not GameLayout root) return;
        _controls.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
        root.MenuButton.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
        if (!show) _vrButton.Visibility = ViewStates.Gone; else UpdateVrButton();
        root.FpsText.Visibility = show && _showFps ? ViewStates.Visible : ViewStates.Invisible;
        root.InfoText.Visibility = show ? ViewStates.Visible : ViewStates.Invisible;
        root.RequestLayout();
    }

    /// <summary>OnCreate: a long press on the picture leaves the Cardboard view.</summary>
    void InitCardboard()
    {
        _surface.LongClick += (_, e) => { if (_cardboard) { ExitCardboard(); e.Handled = true; } else e.Handled = false; };
    }

#pragma warning disable CS0672, CA1422 // OnBackPressed: obsolete from Android 13, still called without a back-invoked callback
    public override void OnBackPressed()
    {
        if (_cardboard) { ExitCardboard(); return; }
#pragma warning disable CS0618
        base.OnBackPressed();
#pragma warning restore CS0618
    }
#pragma warning restore CS0672, CA1422

    // ------------------------------------------------------------------ the viewer's profile

    void ShowCardboardSettings()
    {
        var p = ViewerProfile;
        float d = Resources!.DisplayMetrics!.Density;
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        list.SetPadding((int)(20 * d), (int)(8 * d), (int)(20 * d), 0);
        var name = new TextView(this) { Text = "Viewer: " + ViewerName(p) };
        list.AddView(name);
        EditText Field(string label, double value, string format)
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            var l = new TextView(this) { Text = label };
            row.AddView(l, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
            var e = new EditText(this) { Text = value.ToString(format, CultureInfo.InvariantCulture), InputType = Android.Text.InputTypes.ClassNumber | Android.Text.InputTypes.NumberFlagDecimal | Android.Text.InputTypes.NumberFlagSigned };
            UiUtil.StyleInput(this, e); // the control tokens (NesCore.Branding.ControlTokens)
            row.AddView(e, new LinearLayout.LayoutParams((int)(110 * d), ViewGroup.LayoutParams.WrapContent));
            list.AddView(row);
            return e;
        }
        var ild = Field("Distance between the lenses (mm)", p.InterLens * 1000, "0.0");
        var s2l = Field("Screen to lens distance (mm)", p.ScreenToLens * 1000, "0.0");
        var tray = Field("Tray to lens centre (mm)", p.TrayToLens * 1000, "0.0");
        var k1 = Field("Lens distortion k1", p.K1, "0.000");
        var k2 = Field("Lens distortion k2", p.K2, "0.000");
        var size = Field("Picture size (%)", Store.GetInt(PrefCardboardSize, 40) * 2.5, "0");
        var align = new Spinner(this);
        UiUtil.StyleSpinner(this, align); // the control tokens (NesCore.Branding.ControlTokens)
        align.Adapter = new DropAdapter(this, new[] { "Lenses at the bottom (tray)", "Lenses centred", "Lenses at the top" });
        align.SetSelection((int)p.Alignment);
        list.AddView(align);
        var note = new TextView(this)
        {
            Text = "Scanning reads the QR code printed on the viewer. Most codes hold the profile itself; an older code may be a short "
                + "link, which BeamRacer fetches from the internet only if you say so (one request to the link's site, nothing about you "
                + "is sent; old goo.gl links may no longer work). Otherwise type the numbers from the viewer's maker.",
        };
        note.SetPadding(0, (int)(8 * d), 0, 0);
        list.AddView(note);
        var scroll = new ScrollView(this);
        scroll.AddView(list);
        CardboardParams Read()
        {
            static double Num(EditText e, double fallback) =>
                double.TryParse(e.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : fallback;
            return (p with
            {
                InterLens = Math.Clamp(Num(ild, p.InterLens * 1000) / 1000, 0.03, 0.1),
                ScreenToLens = Math.Clamp(Num(s2l, p.ScreenToLens * 1000) / 1000, 0.02, 0.1),
                TrayToLens = Math.Clamp(Num(tray, p.TrayToLens * 1000) / 1000, 0.0, 0.1),
                K1 = Math.Clamp(Num(k1, p.K1), -2, 2),
                K2 = Math.Clamp(Num(k2, p.K2), -2, 2),
                Alignment = (CardboardAlignment)Math.Clamp(align.SelectedItemPosition, 0, 2),
            });
        }
        var dlg = new AlertDialog.Builder(this)!
            .SetTitle("Cardboard viewer")!
            .SetView(scroll)!
            .SetPositiveButton("Save", (_, _) =>
            {
                var np = Read();
                if (np != p) SaveViewerProfile(np with { Vendor = "", Model = "Custom" });
                int pct = (int)Math.Round(Math.Clamp(double.TryParse(size.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double sz) ? sz : 100, 25, 300) / 2.5);
                Store.Edit()!.PutInt(PrefCardboardSize, pct)!.Apply();
                _host.CardboardScreenSize = pct / 100f;
            })!
            .SetNeutralButton("Scan QR code…", (_, _) => StartCardboardScan())!
            .SetNegativeButton("Generic v2", (_, _) => { SaveViewerProfile(CardboardParams.Default); Toast.MakeText(this, "Viewer: generic Cardboard v2", ToastLength.Short)!.Show(); })!
            .Create()!;
        dlg.Show();
        FocusRing.Attach(dlg);
        UiUtil.StyleDialog(this, dlg);
    }

    /// <summary>Asks for the camera first if needed (with the reason), then opens the scanner.</summary>
    void StartCardboardScan()
    {
        if (CheckSelfPermission(Android.Manifest.Permission.Camera) == Permission.Granted) { ShowCardboardScanner(); return; }
        new AlertDialog.Builder(this)!
            .SetTitle("Camera for the viewer's QR code")!
            .SetMessage("BeamRacer uses the camera only while this scanner is open, to read the QR code on your Cardboard viewer. Nothing is saved or uploaded.\n\nWithout it, type the viewer's numbers in Cardboard viewer settings.")!
            .SetPositiveButton("Continue", (_, _) => RequestPermissions([Android.Manifest.Permission.Camera], RequestCardboardCamera))!
            .SetNegativeButton("Not now", (_, _) => { })!
            .Show();
    }

    /// <summary>OnRequestPermissionsResult: the scanner opens once the camera is allowed.</summary>
    bool HandleCardboardPermission(int requestCode, Permission[] grantResults)
    {
        if (requestCode != RequestCardboardCamera) return false;
        if (grantResults.Length > 0 && grantResults[0] == Permission.Granted) ShowCardboardScanner();
        else Toast.MakeText(this, "No camera: type the viewer's numbers in Cardboard viewer settings", ToastLength.Long)!.Show();
        return true;
    }

    /// <summary>The scanner: the back camera's picture, read for a QR code a few times a second on a worker thread.</summary>
    void ShowCardboardScanner()
    {
        var cam = new AndroidCamera(this, ScanSize, ScanSize) { UseFront = false, Mirror = false, DisplayRotation = ScreenRotation };
        float d = Resources!.DisplayMetrics!.Density;
        var preview = new ImageView(this);
        preview.SetScaleType(ImageView.ScaleType.FitCenter);
        var status = new TextView(this) { Text = "Point the camera at the QR code on the viewer" };
        status.SetPadding((int)(16 * d), (int)(8 * d), (int)(16 * d), 0);
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        box.AddView(preview, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, (int)(260 * d)));
        box.AddView(status);
        var cts = new CancellationTokenSource();
        var dlg = new AlertDialog.Builder(this)!
            .SetTitle("Scan the viewer's QR code")!
            .SetView(box)!
            .SetNegativeButton("Cancel", (_, _) => { })!
            .Create()!;
        dlg.DismissEvent += (_, _) => { cts.Cancel(); };
        dlg.Show();
        FocusRing.Attach(dlg);
        UiUtil.StyleDialog(this, dlg);
        var bmp = Bitmap.CreateBitmap(ScanSize, ScanSize, Bitmap.Config.Argb8888!)!;
        var token = cts.Token;
        _ = Task.Run(async () =>
        {
            var luma = new byte[ScanSize * ScanSize];
            var argb = new int[ScanSize * ScanSize];
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(250, token).ConfigureAwait(false);
                    if (!cam.TryCapture(luma, ScanSize, ScanSize))
                    {
                        if (cam.Problem is { } why) RunOnUiThread(() => status.Text = "Camera: " + why);
                        continue;
                    }
                    for (int i = 0; i < luma.Length; i++) argb[i] = unchecked((int)0xFF000000) | luma[i] * 0x010101;
                    string? text = QrDecoder.Decode(luma, ScanSize, ScanSize);
                    RunOnUiThread(() =>
                    {
                        if (token.IsCancellationRequested) return;
                        bmp.SetPixels(argb, 0, ScanSize, 0, 0, ScanSize, ScanSize);
                        preview.SetImageBitmap(bmp);
                    });
                    if (text == null) continue;
                    RunOnUiThread(() => { if (!token.IsCancellationRequested) { dlg.Dismiss(); UseScannedText(text); } });
                    break;
                }
            }
            catch (OperationCanceledException) { }
            finally { cam.Close(); }
        }, token);
    }

    /// <summary>What a scanned code says: a profile (saved), the original Cardboard, a short link (fetched only if the user
    /// agrees), or something else.</summary>
    void UseScannedText(string text)
    {
        CardboardUrlKind kind;
        CardboardParams? p;
        try { kind = CardboardParams.FromUrl(text, out p); }
        catch (InvalidDataException ex) { Toast.MakeText(this, "This viewer profile could not be read: " + ex.Message, ToastLength.Long)!.Show(); return; }
        switch (kind)
        {
            case CardboardUrlKind.Params or CardboardUrlKind.CardboardV1:
                SaveViewerProfile(p!);
                Toast.MakeText(this, "Viewer: " + ViewerName(p!), ToastLength.Long)!.Show();
                break;
            case CardboardUrlKind.NeedsFetch:
                string host = Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out var u) ? u.Host : text;
                new AlertDialog.Builder(this)!
                    .SetTitle("Fetch the viewer's profile?")!
                    .SetMessage($"This QR code is a link ({text}). BeamRacer can look it up on the internet: one request to {host}, following its "
                        + "redirects to the profile. Nothing about you or your games is sent.")!
                    .SetPositiveButton("Fetch", (_, _) => FetchViewerProfile(text))!
                    .SetNegativeButton("Cancel", (_, _) => { })!
                    .Show();
                break;
            default:
                Toast.MakeText(this, "That QR code is not a Cardboard viewer's: " + text, ToastLength.Long)!.Show();
                break;
        }
    }

    /// <summary>Follows a short link's redirects (at most <see cref="MaxRedirects"/>, http and https only) until one names a
    /// viewer profile; the body of a page is never read.</summary>
    void FetchViewerProfile(string link)
    {
        Toast.MakeText(this, "Fetching the viewer's profile…", ToastLength.Short)!.Show();
        _ = Task.Run(async () =>
        {
            string message;
            CardboardParams? found = null;
            try
            {
                using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true }) { Timeout = TimeSpan.FromSeconds(10) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("BeamRacer");
                var url = new Uri(link.Contains("://", StringComparison.Ordinal) ? link : "https://" + link);
                message = "The link did not lead to a viewer profile";
                for (int i = 0; i <= MaxRedirects; i++)
                {
                    if (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp) break;
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                    if (resp.Headers.Location is not { } next) { message = $"The link answered {(int)resp.StatusCode} without a profile"; break; }
                    url = next.IsAbsoluteUri ? next : new Uri(url, next);
                    var kind = CardboardParams.FromUrl(url.ToString(), out var p);
                    if (kind is CardboardUrlKind.Params or CardboardUrlKind.CardboardV1) { found = p; break; }
                    if (kind == CardboardUrlKind.NotCardboard) break;
                }
                if (found != null) message = "Viewer: " + ViewerName(found);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or UriFormatException)
            {
                message = "The profile could not be fetched: " + ex.Message;
            }
            RunOnUiThread(() =>
            {
                if (found != null) SaveViewerProfile(found);
                Toast.MakeText(this, message, ToastLength.Long)!.Show();
            });
        });
    }
}
