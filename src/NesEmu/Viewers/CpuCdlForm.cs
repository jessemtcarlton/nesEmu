using System.Drawing.Imaging;
using NesCore.Inspect.Cpu;

namespace NesEmu.Viewers;

/// <summary>
/// The code/data logger of the systems other than the NES (the NES has <see cref="CdlForm"/>): start and stop, reset, save and
/// load a .cdl file (<see cref="CodeDataLog"/>'s format), the coverage in words and a map of the ROM (green code, blue data, dark
/// not seen). It shares the processor debugger's session (<see cref="EmulatorHost.OpenCpuDebug"/>), so the debugger window
/// shows the logged data as .db lines; with neither window open the processors carry no hook.
/// </summary>
public sealed class CpuCdlForm : ViewerForm
{
    readonly CpuDebugSession? _session;
    readonly Button _toggle = new() { Text = "Start logging", AutoSize = true };
    readonly Label _stats = new() { Dock = DockStyle.Top, Height = 64, Font = new Font("Consolas", 9f), Padding = new Padding(6, 6, 0, 0) };
    readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 22, Padding = new Padding(6, 3, 0, 0), BackColor = Theme.Night };
    readonly PictureBox _map = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
    readonly ToolTip _tips = Tips.Track(new ToolTip());
    int _statTick;
    string _statText = "";

    public CpuCdlForm(EmulatorHost host) : base(host, "Code/Data Logger")
    {
        Disposed += (_, _) => _tips.Dispose();
        ClientSize = new Size(780, 480);
        _session = host.OpenCpuDebug(out string? refusal);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(4, 4, 0, 0) };
        var reset = new Button { Text = "Reset", AutoSize = true };
        var save = new Button { Text = "Save…", AutoSize = true };
        var load = new Button { Text = "Load…", AutoSize = true };
        _tips.SetToolTip(_toggle, DebugToolsModel.CdlToggleTip);
        _tips.SetToolTip(reset, DebugToolsModel.CdlResetTip);
        _tips.SetToolTip(save, DebugToolsModel.CdlSaveTip);
        _tips.SetToolTip(load, DebugToolsModel.CdlLoadTip);
        _tips.SetToolTip(_map, DebugToolsModel.CdlMapTip);
        bar.Controls.AddRange([_toggle, reset, save, load]);
        _toggle.Click += (_, _) => Toggle();
        reset.Click += (_, _) => { lock (Host.EmuLock) _session?.Cdl?.Reset(); _statTick = 0; SafeRefresh(); };
        save.Click += (_, _) => Save();
        load.Click += (_, _) => LoadFile();
        var help = new Label { Dock = DockStyle.Bottom, Height = 34, ForeColor = Color.DimGray, Padding = new Padding(6, 2, 0, 0), Text = DebugToolsModel.CpuCdlHelp };
        Controls.Add(_map);
        Controls.Add(help);
        Controls.Add(_stats);
        Controls.Add(bar);
        Controls.Add(_status);
        if (_session == null) _status.Text = refusal ?? DebugToolsModel.CpuNoCdl;
        else if (!_session.CanLogCodeData) _status.Text = DebugToolsModel.CpuNoCdl;
        bool can = _session is { CanLogCodeData: true };
        foreach (Control c in bar.Controls) c.Enabled = can;
        FormClosed += (_, _) => { if (_session != null) Host.CloseCpuDebug(_session); };
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    // the selftest's handles (Program.ViewersOther.cs)
    internal void ToggleForTest() => Toggle();
    internal string StatsForTest => _stats.Text;

    void Toggle()
    {
        if (_session is not { CanLogCodeData: true } s) return;
        lock (Host.EmuLock)
        {
            if (s.Cdl is { Logging: true }) s.StopCdl(); else s.StartCdl();
        }
        _statTick = 0;
        SafeRefresh();
    }

    string DefaultName => (Host is { RomName.Length: > 0 } ? Host.RomName : "rom") + ".cdl";

    void Save()
    {
        if (_session?.Cdl is not { } cdl) { _status.Text = "Nothing logged yet"; return; }
        using var dlg = new SaveFileDialog { Filter = DebugToolsModel.CpuCdlFileType + "|*.cdl|All files|*.*", FileName = DefaultName };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        byte[] copy;
        uint crc;
        lock (Host.EmuLock) { copy = (byte[])cdl.Flags.Clone(); crc = Core.ContentCrc; }
        try
        {
            var snap = new CodeDataLog(copy.Length);
            copy.CopyTo(snap.Flags, 0);
            snap.Save(dlg.FileName, crc); // written outside the lock: a large log is no wait for the emulation thread
            _status.Text = "Saved " + dlg.FileName;
        }
        catch (IOException ex) { MessageBox.Show(this, ex.Message, "Save CDL", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        catch (UnauthorizedAccessException ex) { MessageBox.Show(this, ex.Message, "Save CDL", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void LoadFile()
    {
        if (_session is not { CanLogCodeData: true } s) return;
        using var dlg = new OpenFileDialog { Filter = DebugToolsModel.CpuCdlFileType + "|*.cdl|All files|*.*", FileName = DefaultName };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            lock (Host.EmuLock) s.EnsureCdl()!.Load(dlg.FileName, Core.ContentCrc);
            _status.Text = "Loaded " + dlg.FileName;
            _statTick = 0;
            SafeRefresh();
        }
        catch (InvalidDataException ex) { MessageBox.Show(this, ex.Message, "Load CDL", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        catch (IOException ex) { MessageBox.Show(this, ex.Message, "Load CDL", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        catch (UnauthorizedAccessException ex) { MessageBox.Show(this, ex.Message, "Load CDL", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    protected override void RefreshView()
    {
        if (_session == null) return;
        if (!ReferenceEquals(Host.CpuDebug, _session)) { BeginInvoke(Close); return; } // another game: its session ended
        var cdl = _session.Cdl;
        bool on = cdl is { Logging: true };
        _toggle.Text = on ? "Stop logging" : "Start logging";
        if (!_session.CanLogCodeData) return;
        if (cdl == null) { _stats.Text = DebugToolsModel.CdlIdle; return; }
        if (_statTick-- <= 0)
        {
            _statTick = on ? 8 : 1000000;
            _statText = cdl.Summary();
            DrawMap(cdl);
        }
        _stats.Text = (on ? "LOGGING\n" : "Stopped\n") + _statText;
    }

    void DrawMap(CodeDataLog cdl)
    {
        var map = DebugToolsModel.CdlMap(cdl, out int rows);
        if (rows == 0) return;
        const int cols = DebugToolsModel.CdlMapColumns, cell = 4;
        var bmp = new Bitmap(cols * cell, rows * cell, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(24, 24, 28));
            for (int c = 0; c < map.Length; c++)
            {
                if (map[c] == 0) continue;
                using var br = new SolidBrush(Color.FromArgb(unchecked((int)map[c])));
                g.FillRectangle(br, (c % cols) * cell, (c / cols) * cell, cell - 1, cell - 1);
            }
        }
        var old = _map.Image; _map.Image = bmp; old?.Dispose();
    }
}
