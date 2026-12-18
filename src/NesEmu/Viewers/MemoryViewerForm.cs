using NesCore;
using NesEmu.Controls;

namespace NesEmu.Viewers;

public sealed class MemoryViewerForm : ViewerForm
{
    sealed record MemRegion(string Name, int BaseAddr, Func<int> Size, Func<int, byte> Read, Action<int, byte>? Write);

    readonly List<MemRegion> _regions;
    readonly ComboBox _combo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    readonly TextBox _goto = new() { Width = 70, Text = "0000", Font = new Font("Consolas", 10f) };
    readonly HexView _hex = new() { Dock = DockStyle.Fill };
    readonly ToolStripStatusLabel _status = new();
    byte[] _buf = new byte[0x10000];
    int _lastRegion = -1;

    public MemoryViewerForm(EmulatorHost host) : base(host, "Memory Viewer")
    {
        Size = new Size(940, 660);
        var n = host.Nes;
        _regions = new List<MemRegion>
        {
            new("CPU bus ($0000-$FFFF)", 0, () => 0x10000, i => n.Peek((ushort)i), (i, v) => Host.Poke((ushort)i, v)),
            new("CPU RAM (2KB)", 0, () => n.Ram.Length, i => n.Ram[i], (i, v) => n.Ram[i] = v),
            new("PRG RAM", 0x6000, () => n.Cart == null ? 0 : n.Mapper.SaveRam.Length, i => n.Mapper.SaveRam[i], (i, v) => n.Mapper.SaveRam[i] = v),
            new("PPU bus ($0000-$3FFF)", 0, () => 0x4000, i => n.Ppu.PeekVram((ushort)i),
                (i, v) => { if (i >= 0x3F00) n.Ppu.PaletteRam[Ppu.PaletteIndex((ushort)i)] = v; else if (i < 0x2000 && n.Cart is { ChrIsRam: true } c) c.Mapper.ChrWrite((ushort)i, v); }),
            new("Palette RAM (32)", 0x3F00, () => 32, i => n.Ppu.PaletteRam[i], (i, v) => n.Ppu.PaletteRam[i] = v),
            new("OAM (256)", 0, () => 256, i => n.Ppu.Oam[i], (i, v) => n.Ppu.Oam[i] = v),
            new("CHR (cartridge)", 0, () => n.Cart?.Chr.Length ?? 0, i => n.Cart!.Chr[i], (i, v) => { if (n.Cart is { ChrIsRam: true } c) c.Chr[i] = v; }),
            new("PRG ROM (cartridge)", 0, () => n.Cart?.Prg.Length ?? 0, i => n.Cart!.Prg[i], null),
        };

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(4, 6, 0, 0) };
        top.Controls.Add(new Label { Text = "Region:", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
        foreach (var r in _regions) _combo.Items.Add(r.Name);
        _combo.SelectedIndex = 0;
        top.Controls.Add(_combo);
        top.Controls.Add(new Label { Text = "Go to ($):", AutoSize = true, Margin = new Padding(12, 6, 3, 0) });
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
            if (int.TryParse(_goto.Text.Trim().TrimStart('$'), System.Globalization.NumberStyles.HexNumber, null, out int a))
            {
                var r = _regions[_combo.SelectedIndex];
                _hex.GoTo(a - r.BaseAddr < 0 ? a : a - r.BaseAddr);
                _hex.Focus();
            }
        }
        go.Click += (_, _) => DoGo();
        _goto.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoGo(); } };
        _hex.SelectionChanged += UpdateStatus;
        _hex.ByteEdited += (off, v) =>
        {
            var r = _regions[_combo.SelectedIndex];
            if (r.Write == null) return;
            try { lock (Host.EmuLock) r.Write(off, v); } catch { }
        };
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    void UpdateStatus()
    {
        var r = _regions[_combo.SelectedIndex];
        int s = _hex.Selected;
        _status.Text = s < 0 ? (r.Write == null ? "Read-only region" : "Click a byte, then type hex digits to edit")
            : $"{r.Name}  |  Address ${r.BaseAddr + s:X4}  Value ${_hex.ValueAt(s):X2} ({_hex.ValueAt(s)})" + (r.Write == null ? "  [read-only]" : "");
    }

    protected override void RefreshView()
    {
        int ri = _combo.SelectedIndex;
        if (ri < 0) return;
        var r = _regions[ri];
        bool changed = ri != _lastRegion;
        _lastRegion = ri;
        int size = Nes.IsLoaded ? r.Size() : 0;
        if (_buf.Length < size) _buf = new byte[size];
        for (int i = 0; i < size; i++) _buf[i] = r.Read(i);
        _hex.BaseAddress = r.BaseAddr;
        _hex.ReadOnly = r.Write == null;
        _hex.SetData(_buf, size, !changed);
        UpdateStatus();
    }
}
