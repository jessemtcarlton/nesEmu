using System.Drawing.Imaging;
using NesCore;

namespace NesEmu.Viewers;

/// <summary>
/// Code/Data Logger window: start/stop/reset, FCEUX-compatible .cdl save/load, coverage statistics and a map of the PRG ROM
/// (green = executed code, blue = data, mixed = both, dark = not seen). The logger runs through the shared debugger
/// instruction loop and has no cost while stopped.
/// </summary>
public sealed class CdlForm : ViewerForm
{
    readonly Debugger _dbg;
    readonly Button _toggle = new() { Text = "Start logging", AutoSize = true };
    readonly Label _stats = new() { Dock = DockStyle.Top, Height = 80, Font = new Font("Consolas", 9f), Padding = new Padding(6, 6, 0, 0) };
    readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 22, Padding = new Padding(6, 3, 0, 0), BackColor = Theme.Night };
    readonly PictureBox _map = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
    int _statTick;
    string _statText = "";

    readonly ToolTip _tips = Tips.Track(new ToolTip());

    public CdlForm(EmulatorHost host) : base(host, "Code/Data Logger")
    {
        Disposed += (_, _) => _tips.Dispose(); // the window's one ToolTip
        ClientSize = new Size(780, 520);
        _dbg = DebuggerHub.Acquire(host);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(4, 4, 0, 0) };
        var reset = new Button { Text = "Reset", AutoSize = true };
        _tips.SetToolTip(reset, DebugToolsModel.CdlResetTip);
        var save = new Button { Text = "Save…", AutoSize = true };
        var load = new Button { Text = "Load…", AutoSize = true };
        _tips.SetToolTip(_toggle, DebugToolsModel.CdlToggleTip);
        _tips.SetToolTip(save, DebugToolsModel.CdlSaveTip);
        _tips.SetToolTip(load, DebugToolsModel.CdlLoadTip);
        bar.Controls.AddRange(new Control[] { _toggle, reset, save, load });
        _toggle.Click += (_, _) => Toggle();
        reset.Click += (_, _) => { lock (Host.EmuLock) _dbg.Cdl?.Reset(); _statTick = 0; SafeRefresh(); };
        save.Click += (_, _) => Save();
        load.Click += (_, _) => LoadFile();

        var help = new Label
        {
            Dock = DockStyle.Bottom, Height = 34, ForeColor = Color.DimGray, Padding = new Padding(6, 2, 0, 0),
            Text = DebugToolsModel.CdlHelp,
        };
        Controls.Add(_map);
        Controls.Add(help);
        Controls.Add(_stats);
        Controls.Add(bar);
        Controls.Add(_status);
        FormClosed += (_, _) => DebuggerHub.Release(host);
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    void Toggle()
    {
        lock (Host.EmuLock)
        {
            if (!Nes.IsLoaded) return;
            if (_dbg.CdlLogging) _dbg.StopCdl(); else _dbg.StartCdl();
        }
        _statTick = 0;
        SafeRefresh();
    }

    string DefaultName => DebugToolsModel.CdlFileName(Host);

    void Save()
    {
        if (_dbg.Cdl == null) { _status.Text = "Nothing logged yet"; return; }
        using var dlg = new SaveFileDialog { Filter = "FCEUX code/data log (*.cdl)|*.cdl|All files|*.*", FileName = DefaultName };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { lock (Host.EmuLock) _dbg.Cdl.Save(dlg.FileName); _status.Text = "Saved " + dlg.FileName; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Save CDL", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void LoadFile()
    {
        using var dlg = new OpenFileDialog { Filter = "FCEUX code/data log (*.cdl)|*.cdl|All files|*.*", FileName = DefaultName };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { lock (Host.EmuLock) _dbg.LoadCdl(dlg.FileName); _status.Text = "Loaded " + dlg.FileName; _statTick = 0; SafeRefresh(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Load CDL", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    protected override void RefreshView()
    {
        var cdl = _dbg.Cdl;
        bool on = _dbg.CdlLogging;
        _toggle.Text = on ? "Stop logging" : "Start logging";
        if (!Nes.IsLoaded) { _stats.Text = "No ROM loaded"; return; }
        if (cdl == null) { _stats.Text = DebugToolsModel.CdlIdle; _status.Text = "Idle"; return; }
        if (_statTick-- <= 0)
        {
            _statTick = on ? 8 : 1000000;
            _statText = cdl.Summary();
            DrawMap(cdl);
        }
        _stats.Text = (on ? "LOGGING\n" : "Stopped\n") + _statText;
        if (_status.Text.Length == 0 || _status.Text == "Idle") _status.Text = on ? "Logging…" : "Stopped";
    }

    void DrawMap(Cdl cdl)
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
