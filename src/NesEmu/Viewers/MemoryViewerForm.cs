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
    byte[] _buf = Array.Empty<byte>();
    int _lastRegion = -1;
    bool _updatingSpaces;

    /// <summary>Set by the selftest to show a fixed list of spaces (a large one has no bytes behind it to copy).</summary>
    IReadOnlyList<MemorySpace>? _testSpaces;

    readonly ToolTip _tips = Tips.Track(new ToolTip());

    public MemoryViewerForm(EmulatorHost host) : base(host, "Memory Viewer")
    {
        Disposed += (_, _) => _tips.Dispose(); // the window's one ToolTip
        Size = new Size(940, 660);
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(4, 6, 0, 0) };
        top.Controls.Add(new Label { Text = "Region", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
        top.Controls.Add(_combo);
        var goTo = new Label { Text = "Go to $", AutoSize = true, Margin = new Padding(12, 6, 3, 0) };
        _tips.SetToolTip(goTo, "A hex address.");
        top.Controls.Add(goTo);
        top.Controls.Add(_goto);
        var go = new Button { Text = "Go", Width = 40 };
        top.Controls.Add(go);
        _tips.SetToolTip(_combo, "The memory to show: the CPU's view, video memory, sprite memory, the cartridge's chips.");
        _tips.SetToolTip(_goto, "A hex address; Enter shows it.");
        _tips.SetToolTip(go, "Show the address typed beside it (Enter).");

        var ss = new StatusStrip();
        ss.Items.Add(_status);

        Controls.Add(_hex);
        Controls.Add(top);
        Controls.Add(ss);

        _combo.SelectedIndexChanged += (_, _) => { if (_updatingSpaces) return; _lastRegion = -1; SafeRefresh(); };
        _hex.WindowMissing += () => SafeRefresh();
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
        var now = _testSpaces ?? Core.Memory;
        if (ReferenceEquals(now, _spaces)) return;
        int keep = _combo.SelectedIndex;
        _spaces = now;
        _combo.Items.Clear();
        foreach (var s in _spaces) _combo.Items.Add($"{s.Name} ({s.Size:N0} bytes)");
        // this runs inside RefreshView, which copies the new selection itself: the change handler must not refresh again
        _updatingSpaces = true;
        try { _combo.SelectedIndex = keep < _spaces.Count ? Math.Max(0, keep) : 0; }
        finally { _updatingSpaces = false; }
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

    internal void ShowSpacesForTest(IReadOnlyList<MemorySpace> spaces) { _testSpaces = spaces; _spaces = Array.Empty<MemorySpace>(); UpdateSpaces(); SafeRefresh(); }
    internal HexView HexForTest => _hex;
    internal void SelectRegionForTest(int i) => _combo.SelectedIndex = i;

    protected override void RefreshView()
    {
        UpdateSpaces();
        int ri = _combo.SelectedIndex;
        if (ri < 0) return;
        var r = _spaces[ri];
        bool changed = ri != _lastRegion;
        _lastRegion = ri;
        int size = r.Size;
        // only the window the view shows (plus a screen either side) is peeked, never the whole region: a 256 MB space
        // would otherwise hold the lock for a full copy on every refresh
        _hex.WantedWindow(size, out int start, out int length);
        if (_buf.Length < length) _buf = new byte[length];
        r.PeekBlock(start, _buf.AsSpan(0, length));
        _hex.BaseAddress = r.BaseAddress;
        _hex.ReadOnly = !r.CanWrite;
        _hex.SetWindow(_buf, start, length, size, !changed);
        UpdateStatus();
    }
}
