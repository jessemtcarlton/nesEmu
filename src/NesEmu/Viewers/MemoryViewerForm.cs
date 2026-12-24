using NesCore.Systems;
using NesEmu.Controls;

namespace NesEmu.Viewers;

/// <summary>
/// Hex view of every memory space the running core lists (<see cref="IConsoleCore.Memory"/>). Viewing reads with
/// <see cref="MemorySpace.Peek"/> (no side effects); editing pokes, and only the spaces that can be written offer it.
/// </summary>
public sealed class MemoryViewerForm : ViewerForm
{
    readonly ComboBox _combo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    readonly TextBox _goto = new() { Width = 70, Text = "0000", Font = new Font("Consolas", 10f) };
    readonly HexView _hex = new() { Dock = DockStyle.Fill };
    readonly ToolStripStatusLabel _status = new();
    IReadOnlyList<MemorySpace> _spaces = Array.Empty<MemorySpace>();
    byte[] _buf = new byte[0x10000];
    int _lastRegion = -1;

    public MemoryViewerForm(EmulatorHost host) : base(host, "Memory Viewer")
    {
        Size = new Size(940, 660);
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(4, 6, 0, 0) };
        top.Controls.Add(new Label { Text = "Region", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
        top.Controls.Add(_combo);
        top.Controls.Add(new Label { Text = "Go to ($)", AutoSize = true, Margin = new Padding(12, 6, 3, 0) });
        top.Controls.Add(_goto);
        var go = new Button { Text = "Go", Width = 40 };
        top.Controls.Add(go);

        var ss = new StatusStrip();
        ss.Items.Add(_status);

        Controls.Add(_hex);
        Controls.Add(top);
        Controls.Add(ss);

        _combo.SelectedIndexChanged += (_, _) => { _lastRegion = -1; SafeRefresh(); };
        void DoGo()
        {
            if (_combo.SelectedIndex >= 0 && int.TryParse(_goto.Text.Trim().TrimStart('$'), System.Globalization.NumberStyles.HexNumber, null, out int a))
            {
                var r = _spaces[_combo.SelectedIndex];
                _hex.GoTo(a - r.BaseAddress < 0 ? a : a - r.BaseAddress);
                _hex.Focus();
            }
        }
        go.Click += (_, _) => DoGo();
        _goto.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoGo(); } };
        _hex.SelectionChanged += UpdateStatus;
        _hex.ByteEdited += (off, v) =>
        {
            if (_combo.SelectedIndex < 0) return;
            var r = _spaces[_combo.SelectedIndex];
            if (!r.CanWrite) return;
            // hardcore refuses an edit (and says so) before any byte changes; the check and the poke share the lock
            try { lock (Host.EmuLock) { if (Host.HardcoreBlocks("Memory editing")) return; r.Poke(off, v); } } catch { }
        };
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    /// <summary>The spaces the core lists; the list is rebuilt when the core replaces it (a cartridge is loaded or removed).</summary>
    void UpdateSpaces()
    {
        var now = Core.Memory;
        if (ReferenceEquals(now, _spaces)) return;
        int keep = _combo.SelectedIndex;
        _spaces = now;
        _combo.Items.Clear();
        foreach (var s in _spaces) _combo.Items.Add($"{s.Name} ({s.Size:N0} bytes)");
        _combo.SelectedIndex = keep < _spaces.Count ? Math.Max(0, keep) : 0;
        _lastRegion = -1;
    }

    void UpdateStatus()
    {
        if (_combo.SelectedIndex < 0) return;
        var r = _spaces[_combo.SelectedIndex];
        int s = _hex.Selected;
        _status.Text = s < 0 ? (r.CanWrite ? "Click a byte, then type hex digits to edit" : "Read-only region")
            : $"{r.Name}  |  Address ${r.BaseAddress + s:X4}  Value ${_hex.ValueAt(s):X2} ({_hex.ValueAt(s)})" + (r.CanWrite ? "" : "  [read-only]");
    }

    protected override void RefreshView()
    {
        UpdateSpaces();
        int ri = _combo.SelectedIndex;
        if (ri < 0) return;
        var r = _spaces[ri];
        bool changed = ri != _lastRegion;
        _lastRegion = ri;
        int size = r.Size;
        if (_buf.Length < size) _buf = new byte[size];
        r.PeekBlock(0, _buf.AsSpan(0, size));
        _hex.BaseAddress = r.BaseAddress;
        _hex.ReadOnly = !r.CanWrite;
        _hex.SetData(_buf, size, !changed);
        UpdateStatus();
    }
}
