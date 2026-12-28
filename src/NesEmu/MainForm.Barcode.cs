namespace NesEmu;

// Input > Datach barcode: the modeless barcode window (BarcodeForm), one at a time.
public sealed partial class MainForm
{
    BarcodeForm? _barcode;

    void ShowBarcode()
    {
        if (!Host.HasBarcodeReader) { _statusLabel.Text = "This game has no barcode reader (only Datach games do)"; return; }
        if (_barcode is { IsDisposed: false }) { _barcode.Activate(); return; }
        _barcode = new BarcodeForm(Host, _settings);
        _barcode.FormClosed += (_, _) => { _barcode?.Dispose(); _barcode = null; };
        _barcode.Show(this);
    }
}
