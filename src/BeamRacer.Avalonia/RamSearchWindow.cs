using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NesCore;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Tools > RAM search: the shared <see cref="RamSearchModel"/> drawn as the Windows app's window: the scan choices and buttons,
/// the results with live values (a value that just changed is drawn amber), and the address list with freeze, description,
/// type and value (edited below the list for the selected row), export to the cheat list and a write watchpoint.
/// </summary>
sealed class RamSearchWindow : ViewerWindow
{
    readonly RamSearchModel _m;
    readonly ComboBox _kind, _size, _type;
    readonly CheckBox _signed, _bcd, _hex, _prg, _freeze;
    readonly TextBox _v1, _v2, _addr, _desc, _value;
    readonly Button _first, _next, _undo, _reset;
    readonly TextBlock _info = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Avalonia.Thickness(12, 0, 0, 0) };
    readonly TextBlock _status = new() { Margin = new Avalonia.Thickness(8, 4), TextWrapping = TextWrapping.Wrap };
    readonly TextTable _results, _list;
    bool _filling, _kindsActive;
    int _kindsShown = -1;

    public RamSearchWindow(EmulatorHost host) : base(host, "RAM Search", 860, 680)
    {
        _m = new RamSearchModel(host);
        _kind = Choice(_m.Kinds.Select(k => k.Label), RamSearchModel.KindTip, 190);
        _size = Choice(RamSearchModel.Sizes.Select(s => s.Label), RamSearchModel.SizeTip, 190);
        _signed = Tick("Signed", RamSearchModel.SignedTip);
        _bcd = Tick("BCD", RamSearchModel.BcdTip);
        _hex = Tick("Hex", RamSearchModel.HexTip);
        _prg = Tick("Include PRG-RAM ($6000)", RamSearchModel.PrgTip);
        _v1 = Box(90, RamSearchModel.ValueTip);
        _v2 = Box(90, RamSearchModel.ValueTip);
        _first = Btn("First scan", RamSearchModel.FirstTip, DoFirst);
        _next = Btn("Next scan", RamSearchModel.NextTip, DoNext);
        _undo = Btn("Undo", RamSearchModel.UndoTip, () => { if (_m.Undo()) AfterScan(); });
        _reset = Btn("Reset", RamSearchModel.ResetTip, () => { _m.Reset(); AfterScan(); });

        _results = new TextTable(("Address", 100, RamSearchModel.ResultColumnTips[0]), ("Value", 140, RamSearchModel.ResultColumnTips[1]),
            ("Previous", 140, RamSearchModel.ResultColumnTips[2]), ("First scan", 140, RamSearchModel.ResultColumnTips[3]))
        {
            RowCount = () => _m.Count,
            RowColor = r => _m.Flashing(r) ? Brand.Amber : null,
        };
        _results.Cell = (r, c) =>
        {
            if (c == 0) return _m.AddressText(r);
            var v = _m.Values(r);
            return c == 1 ? v.Now : c == 2 ? v.Previous : v.First;
        };
        _results.Activated += AddSelectedResults;

        _list = new TextTable(("Description", 230, RamSearchModel.DescriptionTip), ("Address", 90, RamSearchModel.ResultColumnTips[0]),
            ("Type", 170, RamSearchModel.TypeTip), ("Value", 140, RamSearchModel.EditValueTip))
        {
            RowCount = () => _m.Entries.Count,
            Ticked = r => r < _m.Entries.Count && _m.Entries[r].Frozen,
            RowColor = r => r < _m.Entries.Count && _m.Entries[r].Frozen ? Brand.Cyan : null,
        };
        _list.Cell = (r, c) =>
        {
            if (r >= _m.Entries.Count) return "";
            var e = _m.Entries[r];
            return c switch { 0 => e.Description, 1 => RamSearchModel.AddressText(e), 2 => e.Format.ToString(), _ => _m.ValueText(e) };
        };
        _list.TickClicked += r => { if (r < _m.Entries.Count) { _m.SetFrozen(_m.Entries[r], !_m.Entries[r].Frozen); ShowRow(); } };
        _list.DeletePressed += RemoveRows;
        _list.SelectionChanged += ShowRow;
        ToolTip.SetTip(_list, RamSearchModel.FreezeTip);

        _addr = Box(110, RamSearchModel.AddressBoxTip, "Address ($00D2)");
        _freeze = Tick("Freeze", RamSearchModel.FreezeTip);
        _desc = Box(200, RamSearchModel.DescriptionTip, "Description");
        _type = Choice(RamSearchModel.AllFormats.Select(f => f.ToString()), RamSearchModel.TypeTip, 170);
        _value = Box(110, RamSearchModel.EditValueTip, "Value");

        _kind.SelectionChanged += (_, _) => { if (!_filling) { _m.KindIndex = _kind.SelectedIndex; UpdateEnabled(); } };
        _size.SelectionChanged += (_, _) => _m.SizeIndex = Math.Max(0, _size.SelectedIndex);
        _signed.IsCheckedChanged += (_, _) => _m.Signed = _signed.IsChecked == true;
        _bcd.IsCheckedChanged += (_, _) => { _m.Bcd = _bcd.IsChecked == true; if (_m.Bcd) _signed.IsChecked = false; UpdateEnabled(); };
        _hex.IsCheckedChanged += (_, _) => { _m.Hex = _hex.IsChecked == true; _results.Refresh(); };
        _prg.IsCheckedChanged += (_, _) => _m.IncludePrgRam = _prg.IsChecked == true;
        foreach (var box in new[] { _v1, _v2 })
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { if (_m.Active) DoNext(); else DoFirst(); e.Handled = true; } };
        _addr.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddAddress(); e.Handled = true; } };
        _freeze.IsCheckedChanged += (_, _) => { if (!_filling && Selected() is { } e) { _m.SetFrozen(e, _freeze.IsChecked == true); _list.Refresh(); } };
        _desc.LostFocus += (_, _) => { if (!_filling && Selected() is { } e && e.Description != (_desc.Text ?? "")) { _m.SetDescription(e, _desc.Text ?? ""); _list.Refresh(); } };
        _desc.KeyDown += (_, e) => { if (e.Key == Key.Enter && Selected() is { } w) { _m.SetDescription(w, _desc.Text ?? ""); _list.Refresh(); e.Handled = true; } };
        _type.SelectionChanged += (_, _) => { if (!_filling && Selected() is { } e && _type.SelectedItem is string f) { _m.SetFormat(e, f); _list.Refresh(); } };
        _value.KeyDown += (_, e) => { if (e.Key == Key.Enter && Selected() is { } w) { if (!_m.SetValue(w, _value.Text ?? "")) Said(); e.Handled = true; } };

        var listButtons = Row(new TextBlock { Text = "Address list", FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Avalonia.Thickness(0, 0, 12, 0) },
            Btn("Add selected results", RamSearchModel.AddResultsTip, AddSelectedResults), _addr, Btn("Add address", RamSearchModel.AddAddressTip, AddAddress),
            Btn("Add to cheat list", RamSearchModel.ToCheatTip, () => { _m.ToCheats(SelectedEntries()); Said(); }),
            Btn("Remove", RamSearchModel.RemoveTip, RemoveRows));
        var rowEdit = Row(_freeze, _desc, _type, _value,
            Btn("Show as hex", "Show the selected rows' values in hexadecimal, or back in decimal.", () => { _m.ToggleHex(SelectedEntries()); _list.Refresh(); }),
            Btn("Break on write", "A debugger watchpoint on writes to the selected rows (NES).", () => { _m.BreakOnWrite(SelectedEntries()); Said(); }));

        var top = new DockPanel();
        var scanRows = new StackPanel();
        scanRows.Children.Add(Row(Lbl("Scan type"), _kind, Lbl("Value"), _v1, Lbl("and"), _v2, _first, _next, _undo, _reset));
        scanRows.Children.Add(Row(Lbl("Value type"), _size, _signed, _bcd, _hex, _prg, _info));
        DockPanel.SetDock(scanRows, Dock.Top);
        top.Children.Add(scanRows);
        top.Children.Add(_results);
        var bottom = new DockPanel();
        DockPanel.SetDock(listButtons, Dock.Top);
        DockPanel.SetDock(rowEdit, Dock.Bottom);
        bottom.Children.Add(listButtons);
        bottom.Children.Add(rowEdit);
        bottom.Children.Add(_list);
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto,*,Auto") };
        var split = new GridSplitter { Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = new SolidColorBrush(Color.FromUInt32(Brand.Rim)) };
        Grid.SetRow(split, 1);
        Grid.SetRow(bottom, 2);
        Grid.SetRow(_status, 3);
        grid.Children.Add(top);
        grid.Children.Add(split);
        grid.Children.Add(bottom);
        grid.Children.Add(_status);
        Content = grid;
        UpdateEnabled();
    }

    void DoFirst() { if (_m.First(_v1.Text ?? "", _v2.Text ?? "")) AfterScan(); else Said(); }

    void DoNext() { if (_m.Next(_v1.Text ?? "", _v2.Text ?? "")) AfterScan(); else Said(); }

    WatchEntry? Selected() => _list.Current is int r and >= 0 && r < _m.Entries.Count ? _m.Entries[r] : null;

    List<WatchEntry> SelectedEntries() => [.. _list.SelectedRows.Where(r => r < _m.Entries.Count).Select(r => _m.Entries[r])];

    /// <summary>The selected row's values in the edit boxes below the list.</summary>
    void ShowRow()
    {
        _filling = true;
        if (Selected() is { } e)
        {
            _freeze.IsChecked = e.Frozen;
            _desc.Text = e.Description;
            _type.SelectedItem = e.Format.ToString();
            _value.Text = _m.ValueText(e);
        }
        _filling = false;
        _list.Refresh();
    }

    void Said() => _status.Text = _m.Status;

    void UpdateEnabled()
    {
        bool active = _m.Active;
        if (_kindsShown < 0 || _kindsActive != active)
        {
            _kindsActive = active;
            _kindsShown = 1;
            _filling = true;
            _kind.ItemsSource = _m.Kinds.Select(k => k.Label).ToList();
            _filling = false;
        }
        if (_kind.SelectedIndex != _m.KindIndex) { _filling = true; _kind.SelectedIndex = _m.KindIndex; _filling = false; }
        _v1.IsEnabled = _m.NeedsValue;
        _v2.IsEnabled = _m.NeedsSecondValue;
        _first.Content = _m.FirstButton;
        _next.IsEnabled = _reset.IsEnabled = active;
        _undo.IsEnabled = _m.CanUndo;
        _size.IsEnabled = _bcd.IsEnabled = !active;
        _signed.IsEnabled = !active && _bcd.IsChecked != true;
        _prg.IsEnabled = _m.PrgRamChoice;
    }

    void AfterScan()
    {
        _results.Refresh();
        _info.Text = _m.Info;
        Said();
        UpdateEnabled();
    }

    void AddSelectedResults()
    {
        _m.AddResults(_results.SelectedRows);
        _list.Refresh();
    }

    void AddAddress()
    {
        if (!_m.AddAddress(_addr.Text ?? "")) { Said(); return; }
        _addr.Text = "";
        _list.Refresh();
    }

    void RemoveRows()
    {
        _m.Remove(SelectedEntries());
        _list.Refresh();
    }

    protected override void RefreshView()
    {
        if (_m.Tick()) AfterScan();
        _results.Refresh();
        _list.Refresh();
        if (!_value.IsFocused && Selected() is { } e) _value.Text = _m.ValueText(e);
        if (string.IsNullOrEmpty(_status.Text)) Said();
    }

    // ---- the selftest's handles
    internal RamSearchModel Model => _m;
    internal string? KindShown => _kind.SelectedItem as string;
    internal TextTable Results => _results;
    internal TextTable List => _list;
    internal void TestAfterScan() { AfterScan(); _list.Refresh(); }
}
