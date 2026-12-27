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
        _tips.SetToolTip(reset, "Forget what was logged so far.");
        var save = new Button { Text = "Save…", AutoSize = true };
        var load = new Button { Text = "Load…", AutoSize = true };
        _tips.SetToolTip(_toggle, "Mark each byte of the game as code or data as the game runs it or reads it.");
        _tips.SetToolTip(save, "Save the log to a .cdl file.");
        _tips.SetToolTip(load, "Load a log saved before (.cdl).");
        bar.Controls.AddRange(new Control[] { _toggle, reset, save, load });
        _toggle.Click += (_, _) => Toggle();
        reset.Click += (_, _) => { lock (Host.EmuLock) _dbg.Cdl?.Reset(); _statTick = 0; SafeRefresh(); };
        save.Click += (_, _) => Save();
        load.Click += (_, _) => LoadFile();

        var help = new Label
        {
            Dock = DockStyle.Bottom, Height = 34, ForeColor = Color.DimGray, Padding = new Padding(6, 2, 0, 0),
            Text = "Logging runs through the debugger loop (rewind is suspended). The CDL also drives the debugger: known data is shown as .db.",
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

    string DefaultName => (Host.RomName.Length > 0 ? Host.RomName : "rom") + ".cdl";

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
        if (cdl == null) { _stats.Text = "Not logging. Press Start, play the game, then save the .cdl."; _status.Text = "Idle"; return; }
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
        int len = cdl.Prg.Length;
        if (len == 0) return;
        const int cols = 128, cell = 4;
        int bytesPerCell = Math.Max(64, len / (cols * 64));   // up to 64 rows
        int cells = (len + bytesPerCell - 1) / bytesPerCell;
        int rows = (cells + cols - 1) / cols;
        var bmp = new Bitmap(cols * cell, rows * cell, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(24, 24, 28));
            for (int c = 0; c < cells; c++)
            {
                int code = 0, data = 0, st = c * bytesPerCell, en = Math.Min(len, st + bytesPerCell);
                for (int i = st; i < en; i++)
                {
                    byte b = cdl.Prg[i];
                    if ((b & (Cdl.Code | Cdl.IndirectCode)) != 0) code++;
                    else if ((b & (Cdl.Data | Cdl.IndirectData | Cdl.Pcm)) != 0) data++;
                }
                if (code + data == 0) continue;
                double cf = code / (double)(en - st), df = data / (double)(en - st);
                var col = code >= data ? Color.FromArgb(40 + (int)(215 * Math.Min(1, cf * 1.5)), 200, 60) : Color.FromArgb(50, 120, 60 + (int)(195 * Math.Min(1, df * 1.5)));
                using var br = new SolidBrush(col);
                g.FillRectangle(br, (c % cols) * cell, (c / cols) * cell, cell - 1, cell - 1);
            }
        }
        var old = _map.Image; _map.Image = bmp; old?.Dispose();
    }
}
