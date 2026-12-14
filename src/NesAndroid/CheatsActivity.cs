using Android.App;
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

        SetContentView(frame);
        if (_host == null || !_host.IsLoaded) { _status.Text = "Load a ROM first."; add.Enabled = false; }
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
        if (!CheatSet.TryParse(_code.Text ?? "", out var c, out var err)) { _status.Text = err; return; }
        _status.Text = "";
        c!.Description = (_desc.Text ?? "").Trim();
        lock (_host.EmuLock) _host.Nes.Cheats.Items.Add(c);
        _host.CheatsChanged();
        _code.Text = ""; _desc.Text = "";
        Refill();
    }
}
