using System.Globalization;
using NesEmu.Viewers;

namespace NesEmu;

// The Debug menu's IDE items: the IDE debug server (Debug Adapter Protocol) and the GDB server, strict-hardware mode and its
// window (warnings and the cycle profiler). The servers listen on 127.0.0.1 only and are off unless turned on here, in the settings
// or with --debug-server / --gdb-server; the status bar shows them while they run.
public sealed partial class MainForm
{
    readonly ToolStripStatusLabel _ideLabel = new() { Visible = false, ForeColor = Theme.Magenta, ToolTipText = "An IDE debug server is listening on this computer (127.0.0.1 only). Debug > IDE debug server turns it off." };
    ToolStripMenuItem? _dapItem, _gdbItem, _strictItem;
    StrictForm? _strictForm;

    ToolStripItem[] BuildIdeDebugItems()
    {
        _dapItem = new ToolStripMenuItem("&IDE debug server", null, (_, _) => ToggleDap())
        {
            ToolTipText = "Lets VS Code and other IDEs debug the game over the Debug Adapter Protocol, on this computer only. Off in hardcore mode and netplay.",
        };
        _gdbItem = new ToolStripMenuItem("&GDB server", null, (_, _) => ToggleGdb())
        {
            ToolTipText = "Lets GDB, Visual Studio, CLion, Ghidra and IDA attach over GDB's remote protocol, on this computer only. Off in hardcore mode and netplay.",
        };
        _strictItem = new ToolStripMenuItem("&Strict hardware mode", null, (_, _) => ToggleStrict())
        {
            ToolTipText = "Warns about what real hardware punishes and emulators forgive: uninitialised RAM, video writes while drawing, and more. Off in hardcore mode and netplay.",
        };
        var window = new ToolStripMenuItem("Strict hardware &warnings && profiler…", null, (_, _) => ShowStrict())
        {
            ToolTipText = "The strict-hardware warnings, and the cycle profiler: where the game spends its clocks, by function.",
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
        if (_dapItem != null) { _dapItem.Checked = Host.DapPort != 0; _dapItem.Text = "&IDE debug server" + (Host.DapPort != 0 ? $" (127.0.0.1:{Host.DapPort})" : $" (port {_settings.DebugServerPort})"); }
        if (_gdbItem != null) { _gdbItem.Checked = Host.GdbPort != 0; _gdbItem.Text = "&GDB server" + (Host.GdbPort != 0 ? $" (127.0.0.1:{Host.GdbPort})" : $" (port {_settings.GdbServerPort})"); }
        if (_strictItem != null) _strictItem.Checked = Host.StrictMode;
    }

    /// <summary>Starts the servers the settings or the command line ask for (after the window is up).</summary>
    internal void StartIdeServers(int? dapPort, int? gdbPort)
    {
        int? dap = dapPort ?? (_settings.DebugServer ? _settings.DebugServerPort : null);
        int? gdb = gdbPort ?? (_settings.GdbServer ? _settings.GdbServerPort : null);
        if (dap is int d && !Host.StartDebugServer(d, out string? e1)) _statusLabel.Text = "IDE debug server: " + e1;
        if (gdb is int g && !Host.StartGdbServer(g, out string? e2)) _statusLabel.Text = "GDB server: " + e2;
        if (_settings.StrictHardware && !Host.SetStrictMode(true, out string? e3)) _statusLabel.Text = "Strict hardware mode: " + e3;
        UpdateIdeUi();
    }

    void ToggleDap()
    {
        if (Host.DapPort != 0) { Host.StopDebugServer(); _settings.DebugServer = false; }
        else if (!HardcoreBlocked("The IDE debug server") && !NetBlocked())
        {
            if (Host.StartDebugServer(_settings.DebugServerPort, out string? error)) { _settings.DebugServer = true; _statusLabel.Text = $"IDE debug server on 127.0.0.1:{Host.DapPort}"; }
            else _statusLabel.Text = "IDE debug server: " + error;
        }
        _settings.Save();
        UpdateIdeUi();
    }

    void ToggleGdb()
    {
        if (Host.GdbPort != 0) { Host.StopGdbServer(); _settings.GdbServer = false; }
        else if (!HardcoreBlocked("The GDB server") && !NetBlocked())
        {
            if (Host.StartGdbServer(_settings.GdbServerPort, out string? error)) { _settings.GdbServer = true; _statusLabel.Text = $"GDB server on 127.0.0.1:{Host.GdbPort}"; }
            else _statusLabel.Text = "GDB server: " + error;
        }
        _settings.Save();
        UpdateIdeUi();
    }

    void ToggleStrict()
    {
        bool on = !Host.StrictMode;
        if (on && (HardcoreBlocked("Strict hardware mode") || NetBlocked())) return;
        if (!Host.SetStrictMode(on, out string? error)) { _statusLabel.Text = "Strict hardware mode: " + error; return; }
        _settings.StrictHardware = on;
        _settings.Save();
        _statusLabel.Text = "Strict hardware mode " + (on ? "on: warnings in Debug > Strict hardware warnings" : "off");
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
