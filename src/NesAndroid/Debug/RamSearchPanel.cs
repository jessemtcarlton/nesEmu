using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using NesCore;

namespace NesAndroid.Debug;

/// <summary>
/// Debug screen tab "RAM search": Cheat-Engine-style scans of RAM / PRG-RAM and an address list with poke and freeze.
/// The search lives in a static so it survives leaving the debug screen to play the game and coming back for the next scan
/// (the emulator is paused while the debug screen is closed, state is kept). Tap a result to add it to the address list;
/// tap an address-list row to edit value / description, remove it or export it as a RAM cheat. The freeze checkbox
/// re-writes the value at the start of every frame (see <see cref="WatchList"/>).
/// </summary>
public sealed class RamSearchPanel : DebugPanel
{
    static readonly (string Label, ScanCompare Cmp)[] FirstKinds =
    {
        ("Exact value", ScanCompare.Equal), ("Unknown initial value", ScanCompare.Unknown), ("Greater than", ScanCompare.Greater),
        ("Less than", ScanCompare.Less), ("Between", ScanCompare.Between), ("Not equal to", ScanCompare.NotEqual),
    };
    static readonly (string Label, ScanCompare Cmp)[] NextKinds =
    {
        ("Exact value", ScanCompare.Equal), ("Not equal to", ScanCompare.NotEqual), ("Greater than", ScanCompare.Greater), ("Less than", ScanCompare.Less),
        ("Between", ScanCompare.Between), ("Increased", ScanCompare.Increased), ("Decreased", ScanCompare.Decreased),
        ("Increased by", ScanCompare.IncreasedBy), ("Decreased by", ScanCompare.DecreasedBy), ("Changed", ScanCompare.Changed),
        ("Unchanged", ScanCompare.Unchanged), ("Equal to first scan", ScanCompare.EqualToFirst), ("Different from first scan", ScanCompare.NotEqualToFirst),
    };
    static readonly (string Label, int Size, bool BE)[] Sizes =
    {
        ("1 byte", 1, false), ("2 bytes LE", 2, false), ("2 bytes BE", 2, true), ("3 bytes LE", 3, false),
        ("3 bytes BE", 3, true), ("4 bytes LE", 4, false), ("4 bytes BE", 4, true),
    };

    // survives DebugActivity re-creation; reset when the cartridge changes
    static RamSearch? _search;
    /// <summary>The cartridge (NES or Game Boy) the search was made for.</summary>
    static object? _searchCart;

    readonly Context _ctx;
    readonly EmulatorHost _host;
    readonly LinearLayout _root;
    readonly Spinner _kind, _size;
    readonly CheckBox _signed, _bcd, _hex, _prg;
    readonly EditText _v1, _v2, _addAddr;
    readonly Button _first, _next, _undo, _reset;
    readonly TextView _info, _watchHeader;
    readonly ListView _resultList, _watchList;
    readonly ResultAdapter _results;
    readonly WatchAdapter _watch;
    bool _kindsFirst = true, _kindsBuilt;

    // captured under EmuLock
    byte[] _snap = Array.Empty<byte>(), _shown = Array.Empty<byte>();
    int[] _flash = Array.Empty<int>();
    readonly List<(WatchEntry E, long Value)> _watchValues = new();
    string _watchSig = "";

    public RamSearchPanel(Context c, EmulatorHost host)
    {
        _ctx = c; _host = host;
        float d = c.Resources!.DisplayMetrics!.Density;
        int p4 = (int)(4 * d);
        _root = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Vertical };
        _root.SetBackgroundColor(UiUtil.Bg);
        _root.SetPadding(p4, p4, p4, p4);

        EditText Edit(string hint, int ems)
        {
            var e = new EditText(c) { Hint = hint, Typeface = Typeface.Monospace };
            UiUtil.StyleInput(c, e, mono: true); // the control tokens (NesCore.Branding.ControlTokens)
            e.SetTextColor(UiUtil.Fg); e.SetHintTextColor(UiUtil.Dim);
            e.SetSingleLine(true); e.SetMinEms(ems);
            return e;
        }
        CheckBox Check(string t)
        {
            var cb = new CheckBox(c) { Text = t };
            UiUtil.StyleCheck(c, cb); // the control tokens (NesCore.Branding.ControlTokens)
            cb.SetTextColor(UiUtil.Fg);
            return cb;
        }

        _kind = new Spinner(c);
        UiUtil.StyleSpinner(c, _kind); // the control tokens (NesCore.Branding.ControlTokens)
        _v1 = Edit("value", 4); _v2 = Edit("max", 4);
        _v1.InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions;
        _v2.InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions;
        var row1 = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Horizontal };
        row1.AddView(_kind, new LinearLayout.LayoutParams(0, -2, 1.3f));
        row1.AddView(_v1, new LinearLayout.LayoutParams(0, -2, 0.8f));
        row1.AddView(_v2, new LinearLayout.LayoutParams(0, -2, 0.8f));

        _first = UiUtil.Btn(c, "First scan"); _next = UiUtil.Btn(c, "Next scan");
        _undo = UiUtil.Btn(c, "Undo"); _reset = UiUtil.Btn(c, "Reset");
        var row2 = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Horizontal };
        foreach (var b in new[] { _first, _next, _undo, _reset })
            row2.AddView(b, new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = p4 });

        _size = new Spinner(c);
        UiUtil.StyleSpinner(c, _size); // the control tokens (NesCore.Branding.ControlTokens)
        _size.Adapter = new ArrayAdapter<string>(c, Android.Resource.Layout.SimpleSpinnerItem, Sizes.Select(s => s.Label).ToArray());
        _signed = Check("Signed"); _bcd = Check("BCD"); _hex = Check("Hex"); _prg = Check("PRG-RAM");
        var row3 = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Horizontal };
        row3.AddView(_size, new LinearLayout.LayoutParams(0, -2, 1.2f));
        foreach (var cb in new[] { _signed, _bcd, _hex, _prg }) row3.AddView(cb, new LinearLayout.LayoutParams(-2, -2));

        _info = UiUtil.Mono(c, 12); _info.SetTextColor(UiUtil.Dim);
        _info.Text = "Pick a value type, scan, change the value in the game, scan again.";

        _results = new ResultAdapter(this);
        _resultList = new ListView(c) { Adapter = _results, DividerHeight = 0 };
        _resultList.SetBackgroundColor(Color.Rgb(0x18, 0x1B, 0x25));
        _resultList.ItemClick += (_, e) => AddResult(e.Position);

        _watchHeader = UiUtil.Mono(c, 12); _watchHeader.SetTextColor(UiUtil.Accent);
        _watchHeader.Text = "Address list (tap to edit, checkbox = freeze)";
        _addAddr = Edit("addr hex", 5);
        var addBtn = UiUtil.Btn(c, "Add address");
        var hdr = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Horizontal };
        hdr.AddView(_watchHeader, new LinearLayout.LayoutParams(0, -2, 1f));
        hdr.AddView(_addAddr, new LinearLayout.LayoutParams(-2, -2));
        hdr.AddView(addBtn);
        _watch = new WatchAdapter(this);
        _watchList = new ListView(c) { Adapter = _watch, DividerHeight = 0 };
        _watchList.SetBackgroundColor(Color.Rgb(0x18, 0x1B, 0x25));
        _watchList.ItemClick += (_, e) => EditEntry(e.Position);

        _root.AddView(row1); _root.AddView(row2); _root.AddView(row3); _root.AddView(_info);
        _root.AddView(_resultList, new LinearLayout.LayoutParams(-1, 0, 1f) { TopMargin = p4 });
        _root.AddView(hdr, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });
        _root.AddView(_watchList, new LinearLayout.LayoutParams(-1, 0, 1f));

        BuildKinds(!(_search is { Active: true }));
        _kind.ItemSelected += (_, _) => UpdateEnabled();
        _bcd.CheckedChange += (_, e) => { if (e.IsChecked) _signed.Checked = false; _signed.Enabled = !e.IsChecked; };
        _first.Click += (_, _) => DoFirst();
        _next.Click += (_, _) => DoNext();
        _undo.Click += (_, _) => { if (_search != null) { bool ok; lock (_host.EmuLock) ok = _search.Undo(); if (ok) AfterScan(); } };
        _reset.Click += (_, _) => DoReset();
        addBtn.Click += (_, _) => AddManual();
        UpdateEnabled();
        if (_search is { Active: true }) AfterScan();
    }

    public override View View => _root;

    // ------------------------------------------------------------------ helpers
    RamFormat CurFormat()
    {
        var s = Sizes[Math.Max(0, _size.SelectedItemPosition)];
        return new RamFormat(s.Size, _signed.Checked && !_bcd.Checked, s.BE, _bcd.Checked);
    }

    void BuildKinds(bool first)
    {
        if (_kindsBuilt && _kindsFirst == first) return;
        _kindsBuilt = true; _kindsFirst = first;
        var list = first ? FirstKinds : NextKinds;
        var cur = _kind.SelectedItem?.ToString();
        _kind.Adapter = new ArrayAdapter<string>(_ctx, Android.Resource.Layout.SimpleSpinnerItem, list.Select(k => k.Label).ToArray());
        int idx = cur == null ? -1 : Array.FindIndex(list, k => k.Label == cur);
        _kind.SetSelection(idx >= 0 ? idx : 0);
    }

    ScanCompare CurCompare() => (_kindsFirst ? FirstKinds : NextKinds)[Math.Max(0, _kind.SelectedItemPosition)].Cmp;

    static bool NeedsValue(ScanCompare c) => c is ScanCompare.Equal or ScanCompare.NotEqual or ScanCompare.Greater or ScanCompare.Less
        or ScanCompare.GreaterOrEqual or ScanCompare.LessOrEqual or ScanCompare.Between or ScanCompare.IncreasedBy or ScanCompare.DecreasedBy;

    void UpdateEnabled()
    {
        bool active = _search is { Active: true };
        BuildKinds(!active);
        var c = CurCompare();
        _v1.Enabled = NeedsValue(c);
        _v2.Enabled = c == ScanCompare.Between;
        _first.Text = active ? "New scan" : "First scan";
        _next.Enabled = active;
        _undo.Enabled = _search is { CanUndo: true };
        _reset.Enabled = active;
        _size.Enabled = _bcd.Enabled = _prg.Enabled = !active;
        _signed.Enabled = !active && !_bcd.Checked;
    }

    void Toast(string m) => Android.Widget.Toast.MakeText(_ctx, m, ToastLength.Short)!.Show();

    bool ParseValues(RamFormat fmt, ScanCompare c, out long v1, out long v2)
    {
        v1 = v2 = 0;
        if (NeedsValue(c) && !fmt.TryParse(_v1.Text ?? "", _hex.Checked, out v1)) { Toast($"Enter a valid value ({fmt.Range.min}..{fmt.Range.max}, $ = hex)"); return false; }
        if (c == ScanCompare.Between && !fmt.TryParse(_v2.Text ?? "", _hex.Checked, out v2)) { Toast("Enter the upper bound"); return false; }
        return true;
    }

    // ------------------------------------------------------------------ scans
    void DoFirst()
    {
        if (!_host.IsLoaded) { Toast("Load a ROM first"); return; }
        if (_search is { Active: true }) { DoReset(); return; }
        var fmt = CurFormat(); var c = CurCompare();
        if (!ParseValues(fmt, c, out long v1, out long v2)) return;
        lock (_host.EmuLock)
        {
            _search = _host.NesActive ? RamSearch.ForNes(_host.Nes, _prg.Checked) : RamSearch.ForCore(_host.Core); // Game Boy: work, high and cartridge RAM
            _searchCart = Game;
            _search.FirstScan(fmt, c, v1, v2);
            _snap = _search.Capture();
        }
        _flash = new int[_snap.Length]; _shown = _snap;
        AfterScan();
    }

    void DoNext()
    {
        if (_search is not { Active: true }) return;
        var c = CurCompare();
        if (!ParseValues(_search.Format, c, out long v1, out long v2)) return;
        lock (_host.EmuLock) { _search.NextScan(c, v1, v2); _snap = _search.Capture(); }
        _shown = _snap;
        AfterScan();
    }

    void DoReset()
    {
        _search?.Reset(); _search = null; _searchCart = null;
        _results.NotifyDataSetChanged();
        _info.Text = "Search reset.";
        UpdateEnabled();
    }

    void AfterScan()
    {
        var s = _search;
        if (s == null) return;
        _results.NotifyDataSetChanged();
        _info.Text = s.Count == 0 ? "No matches - Undo, or New scan." : $"{s.Count:N0} {(s.Count == 1 ? "result" : "results")} after scan {s.ScanCount}. Tap one to add it to the address list.";
        UpdateEnabled();
    }

    // ------------------------------------------------------------------ results / address list
    void AddResult(int k)
    {
        var s = _search;
        if (s == null || k >= s.Count) return;
        lock (_host.EmuLock) _host.Nes.Watch.Add(s.Address(k), s.Format, "", _hex.Checked);
        _host.WatchChanged();
        Toast($"Added ${s.Address(k):X4} to the address list");
        _watchSig = ""; // force refresh
    }

    void AddManual()
    {
        if (!int.TryParse((_addAddr.Text ?? "").Trim().TrimStart('$'), System.Globalization.NumberStyles.HexNumber, null, out int a) || a < 0 || (a > 0xFFFF && _host.Core is Nes))
        { Toast("Enter an address in hex, e.g. 075A"); return; }
        lock (_host.EmuLock) _host.Nes.Watch.Add(a, CurFormat(), "", _hex.Checked);
        _host.WatchChanged();
        _addAddr.Text = "";
        _watchSig = "";
    }

    void EditEntry(int pos)
    {
        WatchEntry e;
        lock (_host.EmuLock) { if (pos >= _host.Nes.Watch.Items.Count) return; e = _host.Nes.Watch.Items[pos]; }
        float d = _ctx.Resources!.DisplayMetrics!.Density;
        var box = new LinearLayout(_ctx) { Orientation = Android.Widget.Orientation.Vertical };
        box.SetPadding((int)(16 * d), (int)(8 * d), (int)(16 * d), 0);
        var val = new EditText(_ctx) { Hint = $"New value ({e.Format})", Typeface = Typeface.Monospace };
        UiUtil.StyleInput(_ctx, val, mono: true); // the control tokens (NesCore.Branding.ControlTokens)
        val.SetSingleLine(true);
        long cur; lock (_host.EmuLock) cur = WatchList.Read(_host.Core, e);
        val.Text = e.Format.Format(cur, e.Hex);
        var desc = new EditText(_ctx) { Hint = "Description" };
        UiUtil.StyleInput(_ctx, desc); // the control tokens (NesCore.Branding.ControlTokens)
        desc.SetSingleLine(true); desc.Text = e.Description;
        var hex = new CheckBox(_ctx) { Text = "Show as hex", Checked = e.Hex };
        UiUtil.StyleCheck(_ctx, hex); // the control tokens (NesCore.Branding.ControlTokens)
        var cheat = UiUtil.StyleBtn(_ctx, new Button(_ctx) { Text = "Add to cheat list" });
        cheat.Click += (_, _) =>
        {
            int n;
            if (!_host.NesActive) { Toast("Cheat codes are for NES games only"); return; }
            lock (_host.EmuLock) n = _host.Nes.Watch.ExportCheats(_host.Nes, e);
            _host.CheatsChanged();
            Toast(n == 0 ? "Only RAM / PRG-RAM addresses can become cheats" : $"Added {n} RAM cheat code(s) (Game > Cheats)");
        };
        box.AddView(val); box.AddView(desc); box.AddView(hex); box.AddView(cheat);
        FocusRing.Attach(new AlertDialog.Builder(_ctx)!
            .SetTitle($"${e.Address:X4}  {e.Format}")!
            .SetView(box)!
            .SetPositiveButton("Set", (_, _) =>
            {
                e.Description = (desc.Text ?? "").Trim();
                e.Hex = hex.Checked;
                if (e.Format.TryParse(val.Text ?? "", e.Hex, out long v))
                    lock (_host.EmuLock) { WatchList.Poke(_host.Core, e, v); if (e.Frozen) e.FrozenValue = v; }
                else Toast("Invalid value");
                _host.WatchChanged(); _watchSig = "";
            })!
            .SetNeutralButton("Delete", (_, _) =>
            {
                lock (_host.EmuLock) _host.Nes.Watch.Items.Remove(e);
                _host.WatchChanged(); _watchSig = "";
            })!
            .SetNegativeButton("Cancel", (_, _) => { })!
            .Show()!);
    }

    // ------------------------------------------------------------------ DebugPanel
    /// <summary>The running game's cartridge, whichever console runs it.</summary>
    object? Game => _host.NesActive ? _host.Nes.Cart : _host.Gb.Cart;

    public override void Capture(Nes nes)
    {
        if (_search != null && _searchCart != Game) { _search = null; _searchCart = null; }
        _snap = _search is { Active: true } ? _search.Capture() : Array.Empty<byte>();
        _watchValues.Clear();
        foreach (var e in nes.Watch.Items) _watchValues.Add((e, WatchList.Read(_host.Core, e)));
    }

    public override void Render()
    {
        if (_search == null && _results.Count != 0) { _results.NotifyDataSetChanged(); UpdateEnabled(); }
        if (_search != null && _snap.Length == _shown.Length)
        {
            if (_flash.Length != _snap.Length) _flash = new int[_snap.Length];
            bool any = false;
            for (int i = 0; i < _snap.Length; i++)
            {
                if (_flash[i] > 0) { _flash[i]--; any = true; }
                if (_snap[i] != _shown[i]) { _flash[i] = 6; any = true; }
            }
            if (any) _results.NotifyDataSetChanged();
        }
        else if (_search != null) { _shown = _snap; _flash = new int[_snap.Length]; _results.NotifyDataSetChanged(); }
        if (_snap.Length == _shown.Length) _shown = _snap;

        var sb = new StringBuilder();
        foreach (var (e, v) in _watchValues) sb.Append(e.Address).Append(':').Append(e.Description).Append(':').Append(e.Frozen).Append(':').Append(e.Format.Format(v, e.Hex)).Append(e.Format).Append('|');
        string sig = sb.ToString();
        if (sig != _watchSig) { _watchSig = sig; _watch.NotifyDataSetChanged(); }
    }

    // ------------------------------------------------------------------ adapters
    sealed class ResultAdapter : BaseAdapter
    {
        readonly RamSearchPanel _p;
        public ResultAdapter(RamSearchPanel p) { _p = p; }
        public override int Count => _search?.Count ?? 0;
        public override Java.Lang.Object? GetItem(int position) => null;
        public override long GetItemId(int position) => position;
        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            var tv = convertView as TextView;
            if (tv == null)
            {
                tv = new TextView(parent!.Context) { Typeface = Typeface.Monospace };
                tv.SetTextSize(Android.Util.ComplexUnitType.Sp, 14);
                float d = parent.Context!.Resources!.DisplayMetrics!.Density;
                tv.SetPadding((int)(8 * d), (int)(6 * d), (int)(8 * d), (int)(6 * d));
            }
            var s = _search;
            if (s == null || position >= s.Count) { tv.Text = ""; return tv; }
            var f = s.Format; bool hex = _p._hex.Checked;
            long cur = s.ValueIn(position, _p._snap.Length == 0 ? _p._shown : _p._snap);
            tv.Text = $"${s.Address(position):X4}  now {f.Format(cur, hex),-9} prev {f.Format(s.Previous(position), hex),-9} first {f.Format(s.First(position), hex)}";
            bool changed = false;
            foreach (var r in s.Regions)
            {
                int a = s.Address(position);
                if (a >= r.CpuBase && a < r.CpuBase + r.Length) { int idx = r.Start + a - r.CpuBase; changed = idx < _p._flash.Length && _p._flash[idx] > 0; break; }
            }
            tv.SetTextColor(changed ? Color.Rgb(0xFF, 0x70, 0x70) : UiUtil.Fg);
            return tv;
        }
    }

    sealed class WatchAdapter : BaseAdapter
    {
        readonly RamSearchPanel _p;
        public WatchAdapter(RamSearchPanel p) { _p = p; }
        public override int Count => _p._watchValues.Count;
        public override Java.Lang.Object? GetItem(int position) => null;
        public override long GetItemId(int position) => position;
        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            var ctx = parent!.Context!;
            float d = ctx.Resources!.DisplayMetrics!.Density;
            var row = new LinearLayout(ctx) { Orientation = Android.Widget.Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding((int)(4 * d), (int)(2 * d), (int)(8 * d), (int)(2 * d));
            if (position >= _p._watchValues.Count) return row;
            var (e, v) = _p._watchValues[position];
            var cb = new CheckBox(ctx) { Checked = e.Frozen, Focusable = false, FocusableInTouchMode = false };
            UiUtil.StyleCheck(ctx, cb); // the control tokens (NesCore.Branding.ControlTokens)
            cb.Click += (_, _) =>
            {
                lock (_p._host.EmuLock) _p._host.Nes.Watch.SetFrozen(_p._host.Core, e, cb.Checked);
                _p._host.WatchChanged();
                _p._watchSig = "";
            };
            var label = new TextView(ctx) { Typeface = Typeface.Monospace };
            label.SetTextSize(Android.Util.ComplexUnitType.Sp, 13);
            label.SetTextColor(UiUtil.Fg);
            label.Text = $"${e.Address:X4} {e.Description}\n{e.Format}";
            var value = new TextView(ctx) { Typeface = Typeface.Monospace };
            value.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
            value.SetTextColor(e.Frozen ? UiUtil.Accent : UiUtil.Fg);
            value.Text = e.Format.Format(v, e.Hex);
            row.AddView(cb);
            row.AddView(label, new LinearLayout.LayoutParams(0, -2, 1f));
            row.AddView(value);
            return row;
        }
    }
}
