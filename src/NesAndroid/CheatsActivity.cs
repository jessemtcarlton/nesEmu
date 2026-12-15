using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using NesAndroid.Debug;
using NesCore;

namespace NesAndroid;

/// <summary>Cheat list for the current ROM: checkbox per code, add via text field, long-press to delete.</summary>
[Activity(Label = "Cheats", Theme = "@android:style/Theme.Material.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class CheatsActivity : Activity
{
    EmulatorHost? _host;
    LinearLayout _list = null!;
    EditText _code = null!, _desc = null!;
    TextView _status = null!;
    LinearLayout _tools = null!;
    const int RequestImport = 7101;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _host = DebugHub.Host;
        float d = Resources!.DisplayMetrics!.Density;
        int p4 = (int)(4 * d), p8 = (int)(8 * d);
        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetPadding(p8, p8, p8, p8);
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        frame.AddView(root, new FrameLayout.LayoutParams(-1, -1));

        var title = UiUtil.Mono(this, 16);
        title.Text = "Cheats" + (_host is { IsLoaded: true } ? " - " + (_host.GameTitle ?? _host.RomName) : "");
        root.AddView(title);
        var help = UiUtil.Mono(this, 11);
        help.SetTextColor(UiUtil.Dim);
        help.Text = "Game Genie (6/8 letters), AAAA:VV, AAAA?CC:VV (ROM), AAAA=VV (RAM freeze). Long-press a code to delete.";
        help.SetPadding(0, p4, 0, p4);
        root.AddView(help);

        _list = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        var sv = new ScrollView(this);
        sv.AddView(_list);
        root.AddView(sv, new LinearLayout.LayoutParams(-1, 0, 1f));

        _status = UiUtil.Mono(this, 12);
        _status.SetTextColor(Color.Rgb(0xFF, 0x70, 0x70));
        _status.SetPadding(0, p4, 0, p4);
        root.AddView(_status);

        _code = new EditText(this) { Hint = "Code, e.g. SXIOPO" };
        _code.SetSingleLine(true);
        _code.SetTextColor(UiUtil.Fg); _code.SetHintTextColor(UiUtil.Dim);
        _code.InputType = InputTypes.ClassText | InputTypes.TextFlagCapCharacters | InputTypes.TextFlagNoSuggestions;
        _desc = new EditText(this) { Hint = "Description (optional)" };
        _desc.SetSingleLine(true);
        _desc.SetTextColor(UiUtil.Fg); _desc.SetHintTextColor(UiUtil.Dim);
        root.AddView(_code, new LinearLayout.LayoutParams(-1, -2));
        root.AddView(_desc, new LinearLayout.LayoutParams(-1, -2));

        var bottom = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        var add = UiUtil.Btn(this, "Add");
        add.Click += (_, _) => AddCheat();
        var done = UiUtil.Btn(this, "Done");
        done.Click += (_, _) => Finish();
        bottom.AddView(add, new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = p4 });
        bottom.AddView(done, new LinearLayout.LayoutParams(0, -2, 1f));
        root.AddView(bottom, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });

        var tools = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        var import = UiUtil.Btn(this, "Import .cht");
        import.Click += (_, _) => PickFile();
        var paste = UiUtil.Btn(this, "Paste list");
        paste.Click += (_, _) => PasteDialog();
        tools.AddView(import, new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = p4 });
        tools.AddView(paste, new LinearLayout.LayoutParams(0, -2, 1f));
        _tools = tools;
        root.AddView(tools, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });

        SetContentView(frame);
        if (_host == null || !_host.IsLoaded) { _status.Text = "Load a ROM first."; add.Enabled = false; import.Enabled = false; paste.Enabled = false; }
        Refill();
    }

    void Refill()
    {
        _list.RemoveAllViews();
        if (_host == null) return;
        float d = Resources!.DisplayMetrics!.Density;
        foreach (var c in _host.CheatSnapshot())
        {
            var cb = new CheckBox(this) { Checked = c.Enabled };
            cb.SetTextColor(UiUtil.Fg);
            cb.SetTextSize(Android.Util.ComplexUnitType.Sp, 14);
            cb.Typeface = Typeface.Monospace;
            cb.Text = c.Code + "  " + c.Describe() + (c.Description.Length > 0 ? "\n" + c.Description : "");
            cb.SetPadding((int)(4 * d), (int)(6 * d), (int)(4 * d), (int)(6 * d));
            var cheat = c;
            cb.CheckedChange += (_, e) =>
            {
                lock (_host.EmuLock) cheat.Enabled = e.IsChecked;
                _host.CheatsChanged();
            };
            cb.LongClick += (_, e) =>
            {
                e.Handled = true;
                new AlertDialog.Builder(this)!
                    .SetTitle("Delete cheat?")!
                    .SetMessage(cheat.Code)!
                    .SetPositiveButton("Delete", (_, _) =>
                    {
                        lock (_host.EmuLock) _host.Nes.Cheats.Items.Remove(cheat);
                        _host.CheatsChanged();
                        Refill();
                    })!
                    .SetNegativeButton("Cancel", (_, _) => { })!
                    .Show();
            };
            _list.AddView(cb, new LinearLayout.LayoutParams(-1, -2));
        }
    }

    void AddCheat()
    {
        if (_host == null) return;
        if (!CheatImport.TryParseCode(_code.Text ?? "", out var c, out var err)) { _status.Text = err; return; }
        _status.Text = "";
        c!.Description = (_desc.Text ?? "").Trim();
        lock (_host.EmuLock) _host.Nes.Cheats.Items.Add(c);
        _host.CheatsChanged();
        _code.Text = ""; _desc.Text = "";
        Refill();
    }

    /// <summary>Adds imported cheats (not enabled unless the file says so; duplicates skipped) and shows a summary.</summary>
    void AddImported(CheatImportResult r, string source)
    {
        if (_host == null) return;
        int added;
        lock (_host.EmuLock) added = _host.Nes.Cheats.AddNew(r.Cheats);
        _host.CheatsChanged();
        Refill();
        int dup = r.Cheats.Count - added;
        _status.Text = $"{source}: {added} imported" + (dup > 0 ? $", {dup} already listed" : "") + $", {r.Skipped} skipped.";
    }

    void PickFile()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestImport); }
        catch (Exception ex) { _status.Text = "Cannot open file picker: " + ex.Message; }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != RequestImport || resultCode != Result.Ok || data?.Data == null) return;
        try
        {
            using var s = ContentResolver!.OpenInputStream(data.Data) ?? throw new IOException("Cannot open file");
            using var r = new StreamReader(s);
            string text = r.ReadToEnd();
            AddImported(CheatImport.Parse(text), data.Data.LastPathSegment ?? "File");
        }
        catch (Exception ex) { _status.Text = "Import failed: " + ex.Message; }
    }

    void PasteDialog()
    {
        var et = new EditText(this) { Hint = "Paste codes: one per line, description before or after (Game Genie, AAAA:VV, AAAA=VV, PAR 00AAAAVV)" };
        et.SetMinLines(6);
        et.Gravity = GravityFlags.Top | GravityFlags.Start;
        et.InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagNoSuggestions;
        try
        {
            var cm = GetSystemService(ClipboardService) as Android.Content.ClipboardManager;
            var clip = cm?.PrimaryClip;
            if (clip != null && clip.ItemCount > 0)
            {
                string t = clip.GetItemAt(0)?.CoerceToText(this) ?? "";
                if (CheatImport.Parse(t).Cheats.Count > 0) et.Text = t; // prefill only when the clipboard holds codes
            }
        }
        catch { }
        new AlertDialog.Builder(this)!
            .SetTitle("Paste cheat list")!
            .SetView(et)!
            .SetPositiveButton("Import", (_, _) => AddImported(CheatImport.Parse(et.Text ?? ""), "Pasted list"))!
            .SetNegativeButton("Cancel", (_, _) => { })!
            .Show();
    }
}
