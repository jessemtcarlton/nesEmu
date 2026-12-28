using NesCore.Scripting;

namespace NesEmu;

public sealed partial class MainForm
{
    LuaForm? _luaForm;
    readonly System.Windows.Forms.Timer _canvasTimer = new() { Interval = 16 };
    readonly Dictionary<LuaCanvas, LuaCanvasForm> _canvasForms = new();

    /// <summary>Tools > Lua Script Window (Ctrl+L).</summary>
    public LuaForm ShowLua()
    {
        if (_luaForm == null || _luaForm.IsDisposed)
        {
            _luaForm = new LuaForm(Host, _settings) { Owner = this };
            _luaForm.Location = new Point(Left + this.Px(60), Top + this.Px(60));
            _luaForm.Show();
        }
        else
        {
            if (_luaForm.WindowState == FormWindowState.Minimized) _luaForm.WindowState = FormWindowState.Normal;
            _luaForm.Activate();
        }
        return _luaForm;
    }

    /// <summary>Open canvas windows of the running script (selftest).</summary>
    public IEnumerable<LuaCanvasForm> CanvasForms => _canvasForms.Values.Where(f => !f.IsDisposed);

    /// <summary>Canvas windows follow the script's canvases (gui.createcanvas): opened when created, repainted when the script
    /// publishes a new picture, closed when the script closes them or stops. Polled on the UI thread (cheap when there are none).</summary>
    void InitLuaCanvases()
    {
        _canvasTimer.Tick += (_, _) => SyncLuaCanvases();
        _canvasTimer.Start();
        FormClosing += (_, _) => _canvasTimer.Stop();
        InitLuaInput();
    }

    /// <summary>Scripts' mouse (emu.getMouseState, input.get) over the game picture, and the debugger window when a script breaks.</summary>
    void InitLuaInput()
    {
        MouseButtons held = MouseButtons.None;
        void Report(Point p)
        {
            bool inside = _display.ClientToNes(p, out int nx, out int ny);
            bool inView = p.X >= 0 && p.Y >= 0 && p.X < _display.ClientSize.Width && p.Y < _display.ClientSize.Height; // client pixels = the overlay's
            Host.SetLuaMouse(inside ? nx : -1, inside ? ny : -1, (held & MouseButtons.Left) != 0, (held & MouseButtons.Right) != 0, (held & MouseButtons.Middle) != 0,
                inView ? p.X : -1, inView ? p.Y : -1);
        }
        _display.MouseMove += (_, e) => Report(e.Location);
        _display.MouseDown += (_, e) => { held |= e.Button; Report(e.Location); };
        _display.MouseUp += (_, e) => { held &= ~e.Button; Report(e.Location); };
        _display.MouseLeave += (_, _) => { held = MouseButtons.None; Host.SetLuaMouse(-1, -1, false, false, false); };
        Host.LuaBreak += () => BeginInvoke(() => { if (!IsDisposed) ShowDebugger(); });
    }

    void SyncLuaCanvases()
    {
        var list = Host.Lua.Canvases;
        if (list.Length == 0 && _canvasForms.Count == 0) return;
        foreach (var c in list)
        {
            if (c.Closed || _canvasForms.ContainsKey(c)) continue;
            var f = new LuaCanvasForm(c) { Owner = this };
            f.Location = c.LocationX != int.MinValue ? new Point(c.LocationX, c.LocationY) : DefaultCanvasLocation(f, _canvasForms.Count);
            _canvasForms[c] = f;
            f.Show();
        }
        foreach (var (c, f) in _canvasForms.ToList())
        {
            if (c.Closed || Array.IndexOf(list, c) < 0)
            {
                _canvasForms.Remove(c);
                if (!f.IsDisposed) f.CloseFromScript();
                continue;
            }
            if (!f.IsDisposed) f.Pump();
        }
    }

    /// <summary>To the right of the main window (stacked for several canvases), kept on the screen.</summary>
    Point DefaultCanvasLocation(Form f, int index)
    {
        var wa = Screen.FromControl(this).WorkingArea;
        int x = Right + this.Px(8), y = Top + this.Px(30) * index;
        if (x + f.Width > wa.Right) x = Math.Max(wa.Left, Left - f.Width - this.Px(8));
        if (x + f.Width > wa.Right || x < wa.Left) x = Math.Max(wa.Left, wa.Right - f.Width);
        y = Math.Clamp(y, wa.Top, Math.Max(wa.Top, wa.Bottom - f.Height));
        return new Point(x, y);
    }
}
