using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using NesAndroid.Debug;
using NesCore.MemoryCards;
using NesCore.Systems;
using T = NesCore.MemoryCards.MemoryCardTexts;

namespace NesAndroid;

/// <summary>The Android side of the memory card manager: the saves folder, the running game and its battery save, and the
/// PlayStation card choices kept in the app's preferences.</summary>
sealed class AndroidCardHost(EmulatorHost host, ISharedPreferences prefs) : ICardManagerHost
{
    public const string PrefShared = "ps1_shared_cards", PrefChoice = "ps1_card_choice:";
    public string SaveDir => host.SaveDir;
    public ConsoleSystem? RunningSystem => host.IsLoaded ? host.RunningSystem : null;
    public string? RunningGame => host.IsLoaded ? host.SaveBase : null;
    public string? RunningSaveFile => host.IsLoaded && host.HasBattery ? host.BatteryPath : null;
    public byte[]? RunningSave() => host.IsLoaded ? host.GetBatteryBytes() : null;

    public bool Ps1SharedDefault
    {
        get => prefs.GetBoolean(PrefShared, false);
        set { prefs.Edit()!.PutBoolean(PrefShared, value)!.Apply(); host.Ps1SharedCardsSetting = value; }
    }

    public string Ps1Choice(string game) => prefs.GetString(PrefChoice + game, "") ?? "";

    public void SetPs1Choice(string game, string choice)
    {
        if (choice.Length == 0) prefs.Edit()!.Remove(PrefChoice + game)!.Apply(); else prefs.Edit()!.PutString(PrefChoice + game, choice)!.Apply();
    }

    public bool SaturnInApps => false;

    /// <summary>Puts the saved choices on the host (at start, and after Settings changes them).</summary>
    public static void Apply(EmulatorHost host, ISharedPreferences prefs)
    {
        host.Ps1SharedCardsSetting = prefs.GetBoolean(PrefShared, false);
        host.Ps1CardChoiceOf = game => prefs.GetString(PrefChoice + game, "") ?? "";
    }
}

/// <summary>
/// ☰ &gt; Memory cards: the shared NesCore.MemoryCards.MemoryCardManager on a phone: two panes (side by side on a wide screen,
/// one above the other on a narrow one), each a card with its saves and their animated PlayStation icons; copy and move between
/// them, delete, undelete, format, check, import and export through the document picker. The running game's memory is read-only.
/// </summary>
[Activity(Label = "Memory cards", Theme = "@style/BeamRacer",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class MemoryCardsActivity : Activity
{
    const int ReqOpen = 7201, ReqImportCard = 7202, ReqExportCard = 7203, ReqImportSave = 7204, ReqExportSave = 7205;
    MemoryCardManager _m = null!;
    Spinner _system = null!, _choice = null!;
    CheckBox _shared = null!;
    TextView _choiceLabel = null!, _status = null!;
    Side _left = null!, _right = null!;
    Side? _pending;
    byte[]? _pendingBytes;
    readonly Handler _anim = new(Looper.MainLooper!);
    int _frame;
    bool _filling, _running;

    sealed class Side
    {
        public required CardPane Pane;
        public required Spinner Source;
        public required LinearLayout List;
        public required TextView Summary;
        public readonly List<BackupEntry> Rows = [];
        public readonly List<(ImageView View, Bitmap[] Frames)> Icons = [];
        public IReadOnlyList<CardSource> Sources = [];
        public int Picked = -1;
        public readonly Dictionary<string, Button> Buttons = [];
        public BackupEntry? Entry => Picked >= 0 && Picked < Rows.Count ? Rows[Picked] : null;
    }

    protected override void AttachBaseContext(Context? @base) => base.AttachBaseContext(Tv.Wrap(@base)); // larger text on a TV

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var host = DebugHub.Host;
        if (host == null) { Finish(); return; }
        var prefs = GetSharedPreferences("nesemu", FileCreationMode.Private)!;
        _m = new MemoryCardManager(new AndroidCardHost(host, prefs));
        int p8 = UiUtil.Px(this, 8);
        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetPadding(p8, p8, p8, p8);
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        var scroll = new ScrollView(this);
        scroll.AddView(root);
        frame.AddView(scroll, new FrameLayout.LayoutParams(-1, -1));
        root.AddView(HelpActivity.TitleRow(this, UiUtil.TitleText(this, T.Title, 22), NesCore.Help.HelpTopics.MemoryCards));

        _system = Spin(_m.Systems.Select(MemoryCardManager.SystemName).ToArray(), T.SystemTip);
        _system.ItemSelected += (_, e) => { if (!_filling) { _m.Choose(_m.Systems[e.Position]); Fill(); } };
        root.AddView(_system, new LinearLayout.LayoutParams(-1, -2));
        _shared = new CheckBox(this) { Text = Ps1CardChoice.SharedSettingText };
        Tip(_shared, T.SharedTip);
        UiUtil.StyleCheck(this, _shared);
        _shared.SetTextColor(UiUtil.Fg);
        _shared.CheckedChange += (_, e) =>
        {
            if (_filling) return;
            _m.SharedDefault = e.IsChecked;
            Say(CardResult.Ok(e.IsChecked ? "Games without their own choice use the shared cards from their next start." : "Games without their own choice use their own cards from their next start."));
        };
        root.AddView(_shared);
        _choiceLabel = UiUtil.Label(this, 13);
        root.AddView(_choiceLabel);
        _choice = Spin(Ps1CardChoice.ChoiceNames, T.ChoiceTip);
        _choice.ItemSelected += (_, e) => { if (!_filling) Say(_m.SetChoice(e.Position)); };
        root.AddView(_choice, new LinearLayout.LayoutParams(-1, -2));

        bool wide = Resources!.Configuration!.ScreenWidthDp >= 600;
        var panes = new LinearLayout(this) { Orientation = wide ? Android.Widget.Orientation.Horizontal : Android.Widget.Orientation.Vertical };
        _left = BuildSide(_m.Left, wide ? "Copy →" : "Copy ↓", wide ? "Move →" : "Move ↓", out var l);
        _right = BuildSide(_m.Right, wide ? "← Copy" : "Copy ↑", wide ? "← Move" : "Move ↑", out var r);
        panes.AddView(l, wide ? new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = p8 } : new LinearLayout.LayoutParams(-1, -2) { BottomMargin = p8 });
        panes.AddView(r, wide ? new LinearLayout.LayoutParams(0, -2, 1f) : new LinearLayout.LayoutParams(-1, -2));
        root.AddView(panes, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p8 });

        _status = UiUtil.Mono(this, 12);
        _status.SetPadding(0, p8, 0, p8);
        root.AddView(_status);
        var done = UiUtil.Btn(this, "Done");
        Tip(done, T.CloseTip);
        done.Click += (_, _) => Finish();
        root.AddView(done, new LinearLayout.LayoutParams(-1, -2));
        SetContentView(frame);
        Tv.Setup(this); // focus ring; on a TV landscape and overscan margins
        _m.Start();
        Fill();
        _running = true;
        _anim.PostDelayed(Tick, 280);
    }

    protected override void OnDestroy()
    {
        _running = false;
        _anim.RemoveCallbacksAndMessages(null);
        if (_left != null) DropIcons(_left);
        if (_right != null) DropIcons(_right);
        base.OnDestroy();
    }

    void Tick()
    {
        if (!_running) return;
        _frame++;
        foreach (var s in new[] { _left, _right })
            foreach (var (view, frames) in s.Icons)
                if (frames.Length > 1) view.SetImageDrawable(Icon(frames[_frame % frames.Length]));
        _anim.PostDelayed(Tick, 280);
    }

    Spinner Spin(string[] items, string tip)
    {
        var sp = new Spinner(this);
        Tip(sp, tip);
        UiUtil.StyleSpinner(this, sp); // the control tokens (NesCore.Branding.ControlTokens)
        sp.Adapter = new DropAdapter(this, items);
        return sp;
    }

    Side BuildSide(CardPane pane, string copyLabel, string moveLabel, out View view)
    {
        var box = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        box.SetBackgroundColor(UiUtil.Surface);
        int p8 = UiUtil.Px(this, 8);
        box.SetPadding(p8, p8, p8, p8);
        var s = new Side { Pane = pane, Source = Spin([], T.SourceTip), List = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical }, Summary = UiUtil.Mono(this, 11) };
        s.Source.ItemSelected += (_, e) =>
        {
            if (_filling || e.Position >= s.Sources.Count) return;
            Say(_m.Show(s.Pane, s.Sources[e.Position]));
            Fill();
        };
        box.AddView(s.Source, new LinearLayout.LayoutParams(-1, -2));
        box.AddView(s.List, new LinearLayout.LayoutParams(-1, -2));
        box.AddView(s.Summary);
        Button B(string key, string text, string tip, Action act)
        {
            var b = UiUtil.Btn(this, text);
            Tip(b, tip);
            b.ContentDescription = text + ". " + tip;
            b.Click += (_, _) => act();
            s.Buttons[key] = b;
            return b;
        }
        View Row(params Button[] bs)
        {
            var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
            for (int i = 0; i < bs.Length; i++) row.AddView(bs[i], UiUtil.RowParams(this, 1f, i == bs.Length - 1));
            return row;
        }
        box.AddView(Row(B("copy", copyLabel, T.CopyTip, () => Picked(s, e => _m.Copy(s.Pane, e.Id, false))),
            B("move", moveLabel, T.MoveTip, () => Picked(s, e => _m.Copy(s.Pane, e.Id, true)))));
        box.AddView(Row(B("delete", "Delete", T.DeleteTip, () => { if (s.Entry is { } e) Ask(T.DeleteQuestion(e.Title), () => Act(_m.Delete(s.Pane, e.Id))); else Say(CardResult.Fail("Pick a save in the list first.")); }),
            B("undelete", "Undelete", T.UndeleteTip, () => Picked(s, e => _m.Undelete(s.Pane, e.Id))),
            B("check", "Check", T.CheckTip, () => Act(_m.Check(s.Pane)))));
        box.AddView(Row(B("openfile", "Open file…", T.OpenFileTip, () => Pick(s, ReqOpen)),
            B("importcard", "Import card…", T.ImportCardTip, () => { if (_m.ReadOnlyReason(s.Pane) is { } why) Say(CardResult.Fail(why)); else Pick(s, ReqImportCard); }),
            B("exportcard", "Export card…", T.ExportCardTip, () => ExportCard(s))));
        box.AddView(Row(B("importsave", "Import save…", T.ImportSaveTip, () => Pick(s, ReqImportSave)),
            B("exportsave", "Export save…", T.ExportSaveTip, () => ExportSave(s))));
        box.AddView(Row(B("format", "Format…", T.FormatTip, () => Ask(T.FormatQuestion(s.Pane.Source?.Label ?? ""), () => Act(_m.Format(s.Pane)))),
            B("formatsega", "Format for Sega's BIOS…", T.FormatSegaTip, () => Ask(T.FormatQuestion(s.Pane.Source?.Label ?? ""), () => Act(_m.Format(s.Pane, true))))));
        view = box;
        return s;
    }

    void Say(CardResult? r)
    {
        if (r == null || r.Text.Length == 0) return;
        _status.SetTextColor(r.Error ? UiUtil.Warn : UiUtil.Fg);
        _status.Text = r.Text;
    }

    void Act(CardResult? r)
    {
        Say(r);
        if (r != null) Fill();
    }

    void Picked(Side s, Func<BackupEntry, CardResult?> act)
    {
        if (s.Entry is not { } e) { Say(CardResult.Fail("Pick a save in the list first.")); return; }
        Act(act(e));
    }

    void Ask(string q, Action yes) =>
        FocusRing.Attach(new AlertDialog.Builder(this)!.SetTitle(T.Title)!.SetMessage(q)!.SetPositiveButton("OK", (_, _) => yes())!.SetNegativeButton("Cancel", (_, _) => { })!.Show()!.Window!);

    /// <summary>The picker goes through <see cref="Tv.Picker"/> (TVs often have none).</summary>
    public override void StartActivityForResult(Intent? intent, int requestCode)
    {
        if (Tv.Picker(this, intent) is { } i) base.StartActivityForResult(i, requestCode);
    }

    void Pick(Side s, int req)
    {
        _pending = s;
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, req); }
        catch (Android.Content.ActivityNotFoundException ex) { Say(CardResult.Fail("Cannot open the file picker: " + ex.Message)); }
    }

    void Create(Side s, int req, string name, byte[] bytes)
    {
        _pending = s;
        _pendingBytes = bytes;
        var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("application/octet-stream");
        intent.PutExtra(Intent.ExtraTitle, name);
        try { StartActivityForResult(intent, req); }
        catch (Android.Content.ActivityNotFoundException ex) { Say(CardResult.Fail("Cannot open the file picker: " + ex.Message)); }
    }

    void ExportCard(Side s)
    {
        string name = T.ExportName(s.Pane, _m.System);
        var r = _m.ExportCard(s.Pane, name, out var bytes);
        if (bytes == null) { Say(r); return; }
        Create(s, ReqExportCard, name, bytes);
    }

    void ExportSave(Side s)
    {
        if (s.Entry is not { } e) { Say(CardResult.Fail("Pick a save in the list first.")); return; }
        var r = _m.ExportSave(s.Pane, e.Id, e.Name + ".mcs", out var bytes);
        if (bytes == null) { Say(r); return; }
        Create(s, ReqExportSave, e.Name + ".mcs", bytes);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode is < ReqOpen or > ReqExportSave || _pending is not { } s) return;
        if (resultCode != Result.Ok || data?.Data is not { } uri) return;
        string name = uri.LastPathSegment ?? "file";
        try
        {
            if (requestCode is ReqExportCard or ReqExportSave)
            {
                using var o = ContentResolver!.OpenOutputStream(uri, "wt") ?? throw new IOException("Cannot write the file");
                o.Write(_pendingBytes!, 0, _pendingBytes!.Length);
                Say(CardResult.Ok($"Exported {_pendingBytes.Length / 1024} KB."));
                return;
            }
            byte[] bytes;
            using (var i = ContentResolver!.OpenInputStream(uri) ?? throw new IOException("Cannot open the file"))
            using (var ms = new MemoryStream())
            {
                // a card file is at most a 512 KB cartridge with a header: anything far larger is not one
                i.CopyTo(ms);
                if (ms.Length > 1024 * 1024) throw new InvalidDataException("That file is too large to be a memory card.");
                bytes = ms.ToArray();
            }
            if (requestCode == ReqImportCard) Ask(T.ImportQuestion(s.Pane.Source?.Label ?? ""), () => Act(_m.ImportCard(s.Pane, name, bytes)));
            else Act(requestCode == ReqOpen ? _m.OpenFile(s.Pane, name, null, bytes) : _m.ImportSave(s.Pane, name, bytes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Say(CardResult.Fail("The file could not be used: " + ex.Message));
        }
        finally { _pendingBytes = null; }
    }

    void Fill()
    {
        _filling = true;
        try
        {
            _system.SetSelection(_m.Systems.ToList().IndexOf(_m.System));
            bool ps1 = _m.System == CardSystem.PlayStation;
            var vis = ps1 ? ViewStates.Visible : ViewStates.Gone;
            _shared.Visibility = _choiceLabel.Visibility = _choice.Visibility = vis;
            _shared.Checked = _m.SharedDefault;
            _choiceLabel.Text = T.ChoiceCaption(_m);
            _choice.Enabled = _m.ChoiceGame != null;
            _choice.SetSelection(_m.ChoiceIndex);
            FillSide(_left);
            FillSide(_right);
        }
        finally { _filling = false; }
    }

    void FillSide(Side s)
    {
        s.Sources = _m.Sources();
        var names = T.SourceNames(s.Sources).ToList();
        int at = s.Sources.ToList().FindIndex(x => x == s.Pane.Source || x.Path != null && x.Path == s.Pane.Source?.Path && x.Offset == s.Pane.Source.Offset);
        if (at < 0 && s.Pane.Source != null) { names.Add(s.Pane.Source.Label); at = names.Count - 1; }
        s.Source.Adapter = new DropAdapter(this, [.. names]);
        if (at >= 0) s.Source.SetSelection(at);
        s.List.RemoveAllViews();
        DropIcons(s);
        s.Rows.Clear();
        s.Picked = -1;
        var m = s.Pane.Medium;
        int p4 = UiUtil.Px(this, 4), icon = UiUtil.Px(this, 32);
        if (m != null)
        {
            foreach (var e in m.Entries)
            {
                int index = s.Rows.Count;
                s.Rows.Add(e);
                var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal, Clickable = true, Focusable = true };
                row.SetPadding(p4, p4, p4, p4);
                row.SetMinimumHeight(UiUtil.Target(this));
                var frames = e.Icon.Select(px => Bitmap.CreateBitmap(Array.ConvertAll(px, c => unchecked((int)c)), 16, 16, Bitmap.Config.Argb8888!)!).ToArray();
                var img = new ImageView(this);
                if (frames.Length > 0) img.SetImageDrawable(Icon(frames[0]));
                s.Icons.Add((img, frames));
                row.AddView(img, new LinearLayout.LayoutParams(icon, icon) { RightMargin = UiUtil.Px(this, 8), Gravity = GravityFlags.CenterVertical });
                var text = UiUtil.Label(this, 13);
                var cells = T.Row(e);
                text.Text = cells[0] + "\n" + string.Join(" · ", new[] { cells[1], cells[2] + " " + (e.Blocks == 1 ? m.Unit.TrimEnd('s') : m.Unit), cells[3] }.Where(c => c.Length > 0));
                text.SetTextColor(e.Deleted ? UiUtil.Dim : UiUtil.Fg);
                row.AddView(text, new LinearLayout.LayoutParams(0, -2, 1f) { Gravity = GravityFlags.CenterVertical });
                row.Click += (_, _) => { s.Picked = index; Mark(s); Enable(s); };
                s.List.AddView(row, new LinearLayout.LayoutParams(-1, -2));
            }
        }
        string? ro = _m.ReadOnlyReason(s.Pane);
        s.Summary.Text = m == null ? "No card." : m.Summary + (ro != null ? " Read-only: the game is running." : "");
        s.Summary.SetTextColor(ro != null && m != null ? UiUtil.Warn : UiUtil.Dim);
        Enable(s);
    }

    /// <summary>An icon frame drawn sharp (each of its 16x16 pixels a square).</summary>
    BitmapDrawable Icon(Bitmap b)
    {
        var d = new BitmapDrawable(Resources, b);
        d.SetFilterBitmap(false);
        return d;
    }

    /// <summary>A long-press tip (Android 8 and later) and the spoken description.</summary>
    static void Tip(View v, string tip)
    {
        v.ContentDescription = tip;
        if (OperatingSystem.IsAndroidVersionAtLeast(26)) v.TooltipText = tip;
    }

    static void DropIcons(Side s)
    {
        foreach (var (_, frames) in s.Icons) foreach (var f in frames) f.Recycle();
        s.Icons.Clear();
    }

    void Mark(Side s)
    {
        for (int i = 0; i < s.List.ChildCount; i++) s.List.GetChildAt(i)!.SetBackgroundColor(i == s.Picked ? UiUtil.Panel : Color.Transparent);
    }

    void Enable(Side s)
    {
        bool card = s.Pane.Medium != null, write = _m.ReadOnlyReason(s.Pane) == null, other = _m.Other(s.Pane).Medium != null && _m.ReadOnlyReason(_m.Other(s.Pane)) == null;
        bool ps1 = _m.System == CardSystem.PlayStation, picked = s.Entry is { Deleted: false };
        s.Buttons["copy"].Enabled = picked && other;
        s.Buttons["move"].Enabled = picked && other && write;
        s.Buttons["delete"].Enabled = picked && write;
        s.Buttons["undelete"].Enabled = s.Entry is { CanUndelete: true } && write;
        s.Buttons["format"].Enabled = card && write;
        s.Buttons["importcard"].Enabled = card && write;
        s.Buttons["formatsega"].Visibility = s.Pane.Medium?.Kind == BackupKind.SegaCdInternal ? ViewStates.Visible : ViewStates.Gone;
        s.Buttons["formatsega"].Enabled = card && write;
        s.Buttons["importsave"].Visibility = s.Buttons["exportsave"].Visibility = ps1 ? ViewStates.Visible : ViewStates.Gone;
        s.Buttons["importsave"].Enabled = card && write;
        s.Buttons["exportsave"].Enabled = picked;
    }
}
