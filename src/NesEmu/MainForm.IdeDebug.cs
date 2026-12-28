using System.Globalization;
using NesEmu.Viewers;

namespace NesEmu;

// The Debug menu's IDE items: the IDE debug server (Debug Adapter Protocol) and the GDB server, strict-hardware mode and its
// window (warnings and the cycle profiler). The servers listen on 127.0.0.1 only and are off unless turned on here, in the settings
// or with --debug-server / --gdb-server; the status bar shows them while they run.
public sealed partial class MainForm
{
    readonly ToolStripStatusLabel _ideLabel = new() { Visible = false, ForeColor = Theme.Magenta, ToolTipText = IdeToolsModel.StatusTip };
    ToolStripMenuItem? _dapItem, _gdbItem, _strictItem;
    StrictForm? _strictForm;

    ToolStripItem[] BuildIdeDebugItems()
    {
        _dapItem = new ToolStripMenuItem("&IDE debug server", null, (_, _) => ToggleDap())
        {
            ToolTipText = IdeToolsModel.DapTip,
        };
        _gdbItem = new ToolStripMenuItem("&GDB server", null, (_, _) => ToggleGdb())
        {
            ToolTipText = IdeToolsModel.GdbTip,
        };
        _strictItem = new ToolStripMenuItem("&Strict hardware mode", null, (_, _) => ToggleStrict())
        {
            ToolTipText = IdeToolsModel.StrictTip,
        };
        var window = new ToolStripMenuItem("Strict hardware &warnings && profiler…", null, (_, _) => ShowStrict())
        {
            ToolTipText = IdeToolsModel.WindowTip,
        };
        MarkHardcoreOff(_dapItem, _gdbItem, _strictItem, window);
        Host.DebugServerChanged += () => BeginInvokeSafe(UpdateIdeUi);
        Host.DebugLaunch = path =>
        {
            string? error = null;
            try { Invoke(() => { if (!OpenRom(path)) error = "BeamRacer could not open " + path; }); }
            catch (InvalidOperationException ex) { error = ex.Message; }
            return error;
        };
        return [new ToolStripSeparator(), _dapItem, _gdbItem, _strictItem, window];
    }

    /// <summary>The status-bar field and the menu checks, after a server starts or stops or an IDE connects.</summary>
    void UpdateIdeUi()
    {
        string? status = Host.DebugServerStatus;
        if (status != null && !_statusBar.Items.Contains(_ideLabel)) _statusBar.Items.Insert(1, _ideLabel);
        _ideLabel.Text = status ?? "";
        _ideLabel.Visible = status != null;
        if (_dapItem != null) { _dapItem.Checked = Host.DapPort != 0; _dapItem.Text = IdeToolsModel.DapText(Host, _settings); }
        if (_gdbItem != null) { _gdbItem.Checked = Host.GdbPort != 0; _gdbItem.Text = IdeToolsModel.GdbText(Host, _settings); }
        if (_strictItem != null) _strictItem.Checked = Host.StrictMode;
    }

    /// <summary>Starts the servers the settings or the command line ask for (after the window is up).</summary>
    internal void StartIdeServers(int? dapPort, int? gdbPort)
    {
        if (IdeToolsModel.StartFromSettings(Host, _settings, dapPort, gdbPort) is { } error) _statusLabel.Text = error;
        UpdateIdeUi();
    }

    void ToggleDap()
    {
        if (Host.DapPort != 0 || !HardcoreBlocked("The IDE debug server") && !NetBlocked()) _statusLabel.Text = IdeToolsModel.ToggleDap(Host, _settings);
        UpdateIdeUi();
    }

    void ToggleGdb()
    {
        if (Host.GdbPort != 0 || !HardcoreBlocked("The GDB server") && !NetBlocked()) _statusLabel.Text = IdeToolsModel.ToggleGdb(Host, _settings);
        UpdateIdeUi();
    }

    void ToggleStrict()
    {
        bool on = !Host.StrictMode;
        if (on && (HardcoreBlocked("Strict hardware mode") || NetBlocked())) return;
        _statusLabel.Text = IdeToolsModel.SetStrict(Host, _settings, on);
        UpdateIdeUi();
    }

    internal StrictForm ShowStrict()
    {
        if (_strictForm == null || _strictForm.IsDisposed)
        {
            _strictForm = new StrictForm(Host, UpdateIdeUi);
            _strictForm.Location = new Point(Location.X + 40, Location.Y + 40);
        }
        _strictForm.Show(this);
        _strictForm.Activate();
        return _strictForm;
    }

    /// <summary>The port given to --debug-server or --gdb-server (null when absent or not a port).</summary>
    internal static int? PortArg(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int p) && p is > 0 and <= 65535 ? p : null;
}
