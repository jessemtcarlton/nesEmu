using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Text;
using Android.Views;
using NesAndroid.Debug;
using NesCore;

namespace NesAndroid;

/// <summary>Cheat list for the running game on any system: checkbox per code, add via text field, long-press to delete. Codes are
/// read with the game's system's formats (<see cref="CheatCodes"/>).</summary>
[Activity(Label = "Cheats", Theme = "@style/BeamRacer",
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
    const int RequestImport = 7101;

    /// <summary>The system whose codes the screen edits.</summary>
    NesCore.Systems.ConsoleSystem Sys => _host?.CheatSystem ?? NesCore.Systems.ConsoleSystem.Nes;

    protected override void AttachBaseContext(Android.Content.Context? @base) => base.AttachBaseContext(Tv.Wrap(@base)); // larger text on a TV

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

        var title = UiUtil.TitleText(this, "", 22);
        title.Text = "Cheats" + (_host is { IsLoaded: true } ? " - " + (_host.GameTitle ?? _host.RomName) : "");
        root.AddView(HelpActivity.TitleRow(this, title, NesCore.Help.HelpTopics.AndroidCheats)); // context help
        var help = UiUtil.Mono(this, 11);
        help.SetTextColor(UiUtil.Dim);
        help.Text = (_host is { IsLoaded: true } && !CheatCodes.Supported(Sys) ? "Cheat codes are not available for this game. " : CheatCodes.Formats(Sys) + ". ")
            + "Long-press a code to delete.";
        help.SetPadding(0, p4, 0, p4);
        root.AddView(help);

        _list = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        var sv = new ScrollView(this);
        sv.AddView(_list);
        root.AddView(sv, new LinearLayout.LayoutParams(-1, 0, 1f));

        _status = UiUtil.Mono(this, 12);
        _status.SetTextColor(UiUtil.Warn);
        _status.SetPadding(0, p4, 0, p4);
        root.AddView(_status);

        _code = new EditText(this) { Hint = "Code, e.g. " + CheatCodes.Hint(Sys).Split(" / ")[0] };
        UiUtil.StyleInput(this, _code); // the control tokens (NesCore.Branding.ControlTokens)
        _code.SetSingleLine(true);
        _code.SetTextColor(UiUtil.Fg); _code.SetHintTextColor(UiUtil.Dim);
        _code.InputType = InputTypes.ClassText | InputTypes.TextFlagCapCharacters | InputTypes.TextFlagNoSuggestions;
        _desc = new EditText(this) { Hint = "Description (optional)" };
        UiUtil.StyleInput(this, _desc); // the control tokens (NesCore.Branding.ControlTokens)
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
        var browse = UiUtil.Btn(this, "Cheat database");
        browse.Click += (_, _) => BrowseDatabase();
        tools.AddView(browse, new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = p4 });
        tools.AddView(import, new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = p4 });
        tools.AddView(paste, new LinearLayout.LayoutParams(0, -2, 1f));
        root.AddView(tools, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });

        SetContentView(frame);
        Tv.Setup(this); // focus ring; on a TV landscape and overscan margins
        if (_host == null || !_host.IsLoaded) { _status.Text = "Load a ROM first."; add.Enabled = false; import.Enabled = false; paste.Enabled = false; browse.Enabled = false; }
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
            UiUtil.StyleCheck(this, cb); // the control tokens (NesCore.Branding.ControlTokens)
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
        if (!CheatImport.TryParseCode(Sys, _code.Text ?? "", out var c, out var err)) { _status.Text = err; return; }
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

    /// <summary>The picker goes through <see cref="Tv.Picker"/> (TVs often have none).</summary>
    public override void StartActivityForResult(Intent? intent, int requestCode)
    {
        if (Tv.Picker(this, intent) is { } i) base.StartActivityForResult(i, requestCode);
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
            AddImported(CheatImport.Parse(text, Sys), data.Data.LastPathSegment ?? "File");
        }
        catch (Exception ex) { _status.Text = "Import failed: " + ex.Message; }
    }

    void PasteDialog()
    {
        var et = new EditText(this) { Hint = Sys == NesCore.Systems.ConsoleSystem.Nes ? "Paste codes: one per line, description before or after (Game Genie, AAAA:VV, AAAA=VV, PAR 00AAAAVV)"
            : "Paste codes: one per line, description before or after (" + CheatCodes.Formats(Sys) + ")" };
        UiUtil.StyleInput(this, et, multiLine: true); // the control tokens (NesCore.Branding.ControlTokens)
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
                if (CheatImport.Parse(t, Sys).Cheats.Count > 0) et.Text = t; // prefill only when the clipboard holds codes
            }
        }
        catch { }
        FocusRing.Attach(new AlertDialog.Builder(this)!
            .SetTitle("Paste cheat list")!
            .SetView(et)!
            .SetPositiveButton("Import", (_, _) => AddImported(CheatImport.Parse(et.Text ?? "", Sys), "Pasted list"))!
            .SetNegativeButton("Cancel", (_, _) => { })!
            .Show()!);
    }

    // ------------------------------------------------------------------ built-in cheat database (libretro-database, CC-BY-SA 4.0)

    List<CheatDatabase.MatchResult>? _matches;

    void BrowseDatabase()
    {
        if (_host == null) return;
        _matches ??= CheatDatabase.Match(Sys, _host.RomName, _host.GameTitle, _host.NesActive ? _host.Nes.Cart?.Path : null);
        if (_matches.Count > 0) ShowGameCheats(_matches[0].Game);
        else PickGame();
    }

    /// <summary>Checkbox list of one database game's cheats; "Add" appends the checked ones (disabled).</summary>
    void ShowGameCheats(CheatDbGame game)
    {
        var cheats = CheatDatabase.Cheats(game);
        var labels = cheats.Select(c => (c.Description.Length > 0 ? c.Description : "(no description)") + "  [" + c.Code + "]").ToArray();
        var chosen = new bool[cheats.Count];
        new AlertDialog.Builder(this)!
            .SetTitle(game.Name + " (" + cheats.Count + ")")!
            .SetMultiChoiceItems(labels, chosen, (_, e) => chosen[e.Which] = e.IsChecked)!
            .SetPositiveButton("Add ticked", (_, _) =>
            {
                var r = new CheatImportResult();
                for (int i = 0; i < cheats.Count; i++) if (chosen[i]) r.Cheats.Add(cheats[i]);
                AddImported(r, "Cheat database");
            })!
            .SetNeutralButton("Other game…", (_, _) => PickGame())!
            .SetNegativeButton("Cancel", (_, _) => { })!
            .Show();
    }

    /// <summary>Search box + game list (best name matches first when the box is empty).</summary>
    void PickGame()
    {
        float d = Resources!.DisplayMetrics!.Density;
        var box = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        box.SetPadding((int)(12 * d), (int)(8 * d), (int)(12 * d), 0);
        var search = new EditText(this) { Hint = "Search all games" };
        UiUtil.StyleInput(this, search); // the control tokens (NesCore.Branding.ControlTokens)
        search.SetSingleLine(true);
        var list = new ListView(this);
        box.AddView(search, new LinearLayout.LayoutParams(-1, -2));
        box.AddView(list, new LinearLayout.LayoutParams(-1, (int)(360 * d)));
        var games = new List<CheatDbGame>();
        var adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleListItem1, new List<string>());
        list.Adapter = adapter;
        void Fill()
        {
            string q = (search.Text ?? "").Trim();
            games.Clear();
            if (q.Length == 0 && _matches is { Count: > 0 }) games.AddRange(_matches.Take(30).Select(m => m.Game));
            else games.AddRange(CheatDatabase.Search(Sys, q, 300));
            adapter.Clear();
            adapter.AddAll(games.Select(g => g.Name).ToList());
            adapter.NotifyDataSetChanged();
        }
        Fill();
        search.TextChanged += (_, _) => Fill();
        var dlg = new AlertDialog.Builder(this)!
            .SetTitle("Cheat database")!
            .SetMessage(CheatDatabase.HasDatabase(Sys) ? "Cheats from libretro-database (CC-BY-SA 4.0)" : "The cheat database has no " + NesCore.Systems.ConsoleSystems.Name(Sys) + " games.")!
            .SetView(box)!
            .SetNegativeButton("Cancel", (_, _) => { })!
            .Create()!;
        list.ItemClick += (_, e) =>
        {
            if (e.Position < 0 || e.Position >= games.Count) return;
            var g = games[e.Position];
            dlg.Dismiss();
            ShowGameCheats(g);
        };
        dlg.Show();
        FocusRing.Attach(dlg);
    }
}
