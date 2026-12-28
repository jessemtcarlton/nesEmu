using NesCore;

namespace NesEmu;

/// <summary>
/// Input > Datach barcode: type a 13- or 8-digit barcode number (or pick one swiped before, or make one up) and swipe it through
/// the Datach Joint ROM System's reader (EmulatorHost.SwipeBarcode). Modeless: the game keeps running, so it can be swiped
/// again at the moment the game asks for it.
/// </summary>
sealed class BarcodeForm : Form
{
    readonly ComboBox _code = new() { Left = 12, Top = 30, Width = 220, DropDownStyle = ComboBoxStyle.DropDown, MaxLength = 20 };
    readonly Button _swipe = new() { Text = "Swipe", Left = 240, Top = 29, Width = 80, Height = 26 };
    readonly Button _random = new() { Text = "Made-up number", Left = 12, Top = 62, Width = 140, Height = 26 };
    readonly Button _close = new() { Text = "Close", Left = 240, Top = 62, Width = 80, Height = 26, DialogResult = DialogResult.Cancel };
    readonly Label _status = new() { Left = 12, Top = 96, Width = 308, Height = 36 };
    readonly EmulatorHost _host;
    readonly Settings _settings;
    readonly Random _rng = new();

    public BarcodeForm(EmulatorHost host, Settings settings)
    {
        _host = host; _settings = settings;
        Text = "Datach barcode";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(332, 140);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        var tips = Tips.Of(this);
        tips.SetToolTip(_code, "The number printed under the bars: 13 or 8 digits (12 or 7 get their check digit).");
        tips.SetToolTip(_swipe, "Pass the barcode through the reader, as the game asks for it.");
        tips.SetToolTip(_random, "A made-up 13-digit number, for games that take any barcode.");
        tips.SetToolTip(_close, "Close this window.");
        Controls.AddRange(new Control[] { new Label { Text = "Barcode number", Left = 12, Top = 10, Width = 220 }, _code, _swipe, _random, _close, _status });
        Fill();
        _swipe.Click += (_, _) => Swipe();
        _random.Click += (_, _) => { _code.Text = DatachSwipe.Random(_rng); _code.Focus(); };
        _close.Click += (_, _) => Close();
        AcceptButton = _swipe; CancelButton = _close;
        Theme.Apply(this);
        this.AutoScale96();
    }

    void Fill()
    {
        _code.Items.Clear();
        foreach (var c in _settings.RecentBarcodes) _code.Items.Add(c);
        if (_code.Text.Length == 0 && _code.Items.Count > 0) _code.SelectedIndex = 0;
    }

    void Swipe()
    {
        string msg = _host.SwipeBarcode(_code.Text, _settings, out bool ok);
        _status.ForeColor = ok ? Theme.Ink : Theme.Amber;
        _status.Text = msg;
        if (!ok) return;
        _settings.Save();
        string code = _settings.RecentBarcodes[0];
        Fill();
        _code.Text = code;
    }

    /// <summary>Selftest: types a number and swipes it; the status text.</summary>
    internal string TestSwipe(string code) { _code.Text = code; Swipe(); return _status.Text; }
}
