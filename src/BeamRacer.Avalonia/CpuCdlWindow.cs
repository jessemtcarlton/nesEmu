using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NesCore.Inspect.Cpu;
using NesEmu;
using M = NesEmu.DebugToolsModel;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Debug > Code/Data Logger on the systems other than the NES, as the Windows app's CpuCdlForm: start, stop and reset the log of
/// the processor debugger's session (<see cref="CodeDataLog"/>), save and load .cdl files, the coverage in words and a map of the
/// ROM (green: code, blue: data, dark: not seen).
/// </summary>
sealed class CpuCdlWindow : ViewerWindow
{
    readonly IAppUi _ui;
    readonly CpuDebugSession? _session;
    readonly Button _toggle;
    readonly TextBlock _stats = new() { FontFamily = DisasmView.Mono.FontFamily, Margin = new Thickness(8, 6) };
    readonly TextBlock _status = new() { Margin = new Thickness(8, 4) };
    readonly PixelCanvas _map = new(M.CdlMapColumns, 1, 4);
    int _statTick;
    string _statText = "";

    public CpuCdlWindow(EmulatorHost host, IAppUi ui) : base(host, "Code/Data Logger", 780, 480)
    {
        _ui = ui;
        _session = host.OpenCpuDebug(out string? refusal);
        _toggle = Btn("Start logging", M.CdlToggleTip, Toggle);
        ToolTip.SetTip(_map, M.CdlMapTip);
        var bar = Row(_toggle, Btn("Reset", M.CdlResetTip, () => { lock (Host.EmuLock) _session?.Cdl?.Reset(); _statTick = 0; SafeRefresh(); }),
            Btn("Save…", M.CdlSaveTip, () => _ = Save()), Btn("Load…", M.CdlLoadTip, () => _ = LoadFile()));
        bar.IsEnabled = _session is { CanLogCodeData: true };
        var help = new TextBlock { Text = M.CpuCdlHelp, Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 2) };
        var dock = new DockPanel();
        foreach (var (c, d) in new (Control, Dock)[] { (bar, Dock.Top), (_stats, Dock.Top), (_status, Dock.Bottom), (help, Dock.Bottom) })
        {
            DockPanel.SetDock(c, d);
            dock.Children.Add(c);
        }
        dock.Children.Add(new ScrollViewer { Content = _map, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        Content = dock;
        if (_session == null) _status.Text = refusal ?? M.CpuNoCdl;
        else if (!_session.CanLogCodeData) _status.Text = M.CpuNoCdl;
        Closed += (_, _) => { if (_session != null) Host.CloseCpuDebug(_session); };
    }

    /// <summary>Starts or stops the log.</summary>
    internal void Toggle()
    {
        if (_session is not { CanLogCodeData: true } s) return;
        lock (Host.EmuLock) { if (s.Cdl is { Logging: true }) s.StopCdl(); else s.StartCdl(); }
        _statTick = 0;
        SafeRefresh();
    }

    string DefaultName => (Host is { RomName.Length: > 0 } ? Host.RomName : "rom") + ".cdl";

    async Task Save()
    {
        if (_session?.Cdl == null) { _status.Text = "Nothing logged yet"; return; }
        var path = await _ui.PickSaveFile("Save code/data log", (M.CpuCdlFileType, ["*.cdl"]), DefaultName).ConfigureAwait(true);
        if (path != null) SaveTo(path);
    }

    /// <summary>Saves the log to <paramref name="path"/> (the selftest's way past the dialog).</summary>
    internal void SaveTo(string path)
    {
        if (_session?.Cdl is not { } cdl) return;
        try { lock (Host.EmuLock) cdl.Save(path, Host.Core.ContentCrc); _status.Text = "Saved " + path; }
        catch (IOException ex) { _status.Text = ex.Message; }
        catch (UnauthorizedAccessException ex) { _status.Text = ex.Message; }
    }

    async Task LoadFile()
    {
        var path = await _ui.PickFile("Load code/data log", [(M.CpuCdlFileType, ["*.cdl"]), ("All files", ["*.*"])], null).ConfigureAwait(true);
        if (path != null) LoadFrom(path);
    }

    /// <summary>Loads a log from <paramref name="path"/>.</summary>
    internal void LoadFrom(string path)
    {
        if (_session is not { CanLogCodeData: true } s) return;
        try { lock (Host.EmuLock) s.EnsureCdl()!.Load(path, Host.Core.ContentCrc); _status.Text = "Loaded " + path; _statTick = 0; SafeRefresh(); }
        catch (IOException ex) { _status.Text = ex.Message; }
        catch (UnauthorizedAccessException ex) { _status.Text = ex.Message; }
        catch (InvalidDataException ex) { _status.Text = ex.Message; }
    }

    protected override void RefreshView()
    {
        if (_session == null) return;
        if (!ReferenceEquals(Host.CpuDebug, _session)) { Avalonia.Threading.Dispatcher.UIThread.Post(Close); return; }
        var cdl = _session.Cdl;
        bool on = cdl is { Logging: true };
        _toggle.Content = on ? "Stop logging" : "Start logging";
        if (!_session.CanLogCodeData) return;
        if (cdl == null) { _stats.Text = M.CdlIdle; return; }
        if (_statTick-- <= 0)
        {
            _statTick = on ? 8 : 1_000_000;
            _statText = cdl.Summary();
            var map = M.CdlMap(cdl, out int rows);
            if (_map.ImageHeight != Math.Max(1, rows)) _map.SetSize(M.CdlMapColumns, Math.Max(1, rows));
            var px = _map.Pixels;
            for (int i = 0; i < px.Length && i < map.Length; i++) px[i] = map[i] == 0 ? 0xFF18181C : map[i];
            _map.Flush();
        }
        _stats.Text = (on ? "LOGGING\n" : "Stopped\n") + _statText;
    }

    // the selftest's handles
    internal CpuDebugSession? Session => _session;
    internal string StatsText => _stats.Text ?? "";
    internal string StatusText => _status.Text ?? "";
}
