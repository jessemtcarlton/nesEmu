using Android.Content;
using Android.OS;
using Android.Text;
using Android.Graphics;
using Android.Views;
using NesCore.Scripting;

namespace NesAndroid;

public partial class MainActivity
{
    const int RequestLua = 74, RequestLuaSaveAs = 75;
    const string PrefLuaUri = "lua_uri";
    AlertDialog? _luaDialog;
    TextView? _luaConsole;
    Handler? _luaHandler;
    int _luaVersion = -1;

    /// <summary>Game > Lua script…: status + console, with Load / Restart / Stop and Edit / New.</summary>
    void ShowLuaDialog()
    {
        float d = Resources!.DisplayMetrics!.Density;
        _luaConsole = new TextView(this) { Typeface = UiUtil.MonoFace(this), TextSize = 11f };
        _luaConsole.SetPadding(24, 16, 24, 16);
        _luaConsole.SetTextColor(Android.Graphics.Color.Gainsboro);
        var scroll = new ScrollView(this);
        scroll.SetBackgroundColor(UiUtil.Bg);
        scroll.AddView(_luaConsole);
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetPadding((int)(12 * d), (int)(4 * d), (int)(12 * d), 0);
        var edit = UiUtil.Btn(this, "Edit script");
        edit.Click += (_, _) => { _luaDialog?.Dismiss(); OpenLuaEditor(); };
        var newer = UiUtil.Btn(this, "New script");
        newer.Click += (_, _) => { _luaDialog?.Dismiss(); ShowLuaEditor(null, "untitled.lua", NewLuaScript); };
        var help = UiUtil.Btn(this, "Help");
        help.Click += (_, _) => HelpActivity.Open(this, NesCore.Help.HelpTopics.AndroidLua); // context help
        row.AddView(edit, UiUtil.RowParams(this));
        row.AddView(newer, UiUtil.RowParams(this));
        row.AddView(help, UiUtil.RowParams(this, last: true));
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        box.AddView(row);
        box.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var b = new AlertDialog.Builder(this);
        b.SetTitle("Lua script")!.SetView(box)!
            .SetPositiveButton("Load…", (_, _) => PickLuaScript())!
            .SetNeutralButton("Restart", (_, _) => RestartLuaScript())!
            .SetNegativeButton("Stop", (_, _) => { _host.StopLuaScript(); });
        _luaDialog = b.Create();
        _luaDialog!.DismissEvent += (_, _) => { _luaDialog = null; };
        _luaDialog.Show();
        FocusRing.Attach(_luaDialog);
        _luaVersion = -1;
        EnsureLuaPoll();
    }

    void PollLuaConsole()
    {
        if (_luaDialog == null || _luaConsole == null) return;
        var l = _host.Lua;
        if (_luaVersion != l.ConsoleVersion)
        {
            _luaVersion = l.ConsoleVersion;
            var lines = l.ConsoleSnapshot();
            string state = l.Running ? "Running: " + l.ScriptName : l.Failed ? "Stopped (error)" : "No script running";
            _luaConsole.Text = state + "\n\n" + (lines.Length == 0 ? "(console is empty; print() output appears here)" : string.Join("\n", lines));
        }
    }

    void PickLuaScript()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantPersistableUriPermission);
        try { StartActivityForResult(intent, RequestLua); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    Android.Net.Uri? CurrentLuaUri()
    {
        var s = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetString(PrefLuaUri, null);
        return s == null ? null : Android.Net.Uri.Parse(s);
    }

    void RestartLuaScript()
    {
        var uri = CurrentLuaUri();
        if (uri == null) { PickLuaScript(); return; }
        RunLuaFromUri(uri);
    }

    static string LuaName(Android.Net.Uri uri)
    {
        string name = uri.LastPathSegment ?? "script.lua";
        int slash = name.LastIndexOfAny(new[] { '/', ':' });
        return slash >= 0 ? name[(slash + 1)..] : name;
    }

    string ReadLua(Android.Net.Uri uri)
    {
        using var stream = ContentResolver!.OpenInputStream(uri) ?? throw new Java.IO.IOException("Cannot open file");
        using var rd = new StreamReader(stream);
        return rd.ReadToEnd();
    }

    void RunLuaFromUri(Android.Net.Uri uri)
    {
        try
        {
            string code = ReadLua(uri), name = LuaName(uri);
            _host.Lua.ClearConsole();
            bool ok = _host.RunLuaScript(code, name);
            Toast.MakeText(this, ok ? "Lua script running: " + name : "Lua script failed (see Game > Lua script)", ToastLength.Short)!.Show();
            if (!ok) ShowLuaDialog();
        }
        catch (Exception ex) { Toast.MakeText(this, "Cannot run script: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    /// <summary>Script-driven stops: emu.breakExecution / step / execute open the debug screen (Run there resumes); emu.stop says so.</summary>
    void InitLuaHostEvents()
    {
        _host.LuaBreak += () => RunOnUiThread(() =>
        {
            Toast.MakeText(this, "Lua script stopped the emulation in the debugger", ToastLength.Short)!.Show();
            OpenDebug();
        });
        _host.LuaStopped += code => RunOnUiThread(() =>
            Toast.MakeText(this, "Lua script stopped the emulation (emu.stop, exit code " + code + ")", ToastLength.Long)!.Show());
    }

    bool HandleLuaResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode == RequestLuaSaveAs)
        {
            if (resultCode == Result.Ok && data?.Data != null) SaveLuaAsDone(data.Data);
            return true;
        }
        if (requestCode != RequestLua) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        TakeLuaPermission(data.Data);
        GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutString(PrefLuaUri, data.Data.ToString())!.Apply();
        RunLuaFromUri(data.Data);
        return true;
    }

    void TakeLuaPermission(Android.Net.Uri uri)
    {
        try { ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission); }
        catch { try { ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission); } catch { } }
    }

    // ------------------------------------------------------------------ editor

    const string NewLuaScript = "-- New script: runs once per frame.\n\nwhile true do\n  gui.text(8, 8, \"frame \" .. emu.framecount())\n  emu.frameadvance()\nend\n";
    Dialog? _luaEditor;
    EditText? _luaText;
    TextView? _luaEdStatus;
    Android.Net.Uri? _luaEdUri;
    string _luaEdName = "untitled.lua";
    bool _luaEdDirty, _luaEdLoading;
    string? _luaEdShownError;

    /// <summary>Opens the current script (last loaded) in the editor, or a new one when there is none.</summary>
    void OpenLuaEditor()
    {
        var uri = CurrentLuaUri();
        if (uri == null) { ShowLuaEditor(null, "untitled.lua", NewLuaScript); return; }
        try { ShowLuaEditor(uri, LuaName(uri), ReadLua(uri)); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open script: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    /// <summary>Full-screen editor: monospace text, Save (Save as… for a new script), Save &amp; run, Stop, Close; a script error
    /// moves the cursor to its line.</summary>
    void ShowLuaEditor(Android.Net.Uri? uri, string name, string code)
    {
        float d = Resources!.DisplayMetrics!.Density;
        _luaEdUri = uri; _luaEdName = name; _luaEdShownError = _host.Lua.LastError;
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetBackgroundColor(UiUtil.Surface);
        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetPadding((int)(4 * d), (int)(4 * d), (int)(4 * d), 0);
        Button Btn(string text, Action a) { var b = UiUtil.Btn(this, text); b.Click += (_, _) => a(); bar.AddView(b, UiUtil.RowParams(this)); return b; }
        Btn("Save", () => SaveLuaEditor(run: false));
        Btn("Save & run", () => SaveLuaEditor(run: true));
        Btn("Stop", () => _host.StopLuaScript());
        Btn("Help", () => HelpActivity.Open(this, NesCore.Help.HelpTopics.AndroidLua)); // context help
        Btn("Close", CloseLuaEditor);
        var barScroll = new HorizontalScrollView(this);
        barScroll.AddView(bar);
        root.AddView(barScroll);

        _luaEdStatus = new TextView(this) { TextSize = 12f };
        _luaEdStatus.SetTextColor(UiUtil.Dim);
        _luaEdStatus.SetPadding((int)(8 * d), (int)(2 * d), (int)(8 * d), (int)(2 * d));
        root.AddView(_luaEdStatus);

        _luaText = new EditText(this)
        {
            Typeface = UiUtil.MonoFace(this), TextSize = 13f, Gravity = GravityFlags.Top | GravityFlags.Start,
            InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagNoSuggestions,
        };
        UiUtil.StyleInput(this, _luaText, multiLine: true, mono: true); // the control tokens (NesCore.Branding.ControlTokens)
        _luaText.SetHorizontallyScrolling(true);
        _luaText.SetTextColor(UiUtil.Fg);
        _luaText.SetBackgroundColor(UiUtil.Bg);
        _luaText.SetPadding((int)(8 * d), (int)(6 * d), (int)(8 * d), (int)(6 * d));
        _luaEdLoading = true;
        _luaText.Text = code.Replace("\r\n", "\n");
        _luaEdLoading = false;
        _luaEdDirty = false;
        _luaText.TextChanged += (_, _) => { if (!_luaEdLoading && !_luaEdDirty) { _luaEdDirty = true; UpdateLuaEditorStatus(); } };
        root.AddView(_luaText, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        _luaEditor = new Dialog(this, Android.Resource.Style.ThemeDeviceDefaultNoActionBar);
        _luaEditor.SetContentView(root);
        _luaEditor.SetCancelable(false); // Back = Close (asks about unsaved changes)
        _luaEditor.KeyPress += (_, e) =>
        {
            e.Handled = false;
            if (e.KeyCode == Keycode.Back && e.Event?.Action == KeyEventActions.Up) { CloseLuaEditor(); e.Handled = true; }
        };
        _luaEditor.DismissEvent += (_, _) => { _luaEditor = null; _luaText = null; _luaEdStatus = null; };
        _luaEditor.Window?.SetSoftInputMode(SoftInput.AdjustResize);
        Tv.Overscan(root, this); // a TV: clear of the overscan
        _luaEditor.Show();
        if (_luaEditor.Window is { } lw) FocusRing.Attach(lw); // the D-pad focus ring on its buttons
        UpdateLuaEditorStatus();
        EnsureLuaPoll();
    }

    void UpdateLuaEditorStatus()
    {
        if (_luaEdStatus == null) return;
        var l = _host.Lua;
        string run = l.Running ? "running" : l.Failed ? "error: " + l.LastError : "stopped";
        _luaEdStatus.Text = _luaEdName + (_luaEdDirty ? " *" : "") + "  —  " + run;
        _luaEdStatus.SetTextColor(l.Failed ? UiUtil.Warn : UiUtil.Dim);
    }

    void SaveLuaEditor(bool run)
    {
        if (_luaText == null) return;
        string code = _luaText.Text ?? "";
        if (_luaEdUri == null)
        {
            if (run) { RunLuaEditorCode(code); return; } // a new script can run before it is saved
            SaveLuaAs();
            return;
        }
        try
        {
            using (var s = ContentResolver!.OpenOutputStream(_luaEdUri, "wt") ?? throw new Java.IO.IOException("Cannot write the file"))
            using (var w = new StreamWriter(s)) w.Write(code);
            _luaEdDirty = false;
            UpdateLuaEditorStatus();
            if (!run) Toast.MakeText(this, "Saved " + _luaEdName, ToastLength.Short)!.Show();
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, "Cannot save (" + ex.Message + "); running the edited text without saving", ToastLength.Long)!.Show();
        }
        if (run) RunLuaEditorCode(code);
    }

    void RunLuaEditorCode(string code)
    {
        _host.Lua.ClearConsole();
        _luaEdShownError = null;
        _host.RunLuaScript(code, _luaEdName);
        UpdateLuaEditorStatus();
        ShowLuaEditorError();
    }

    void SaveLuaAs()
    {
        var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("text/plain");
        intent.PutExtra(Intent.ExtraTitle, _luaEdName);
        try { StartActivityForResult(intent, RequestLuaSaveAs); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot save: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    void SaveLuaAsDone(Android.Net.Uri uri)
    {
        TakeLuaPermission(uri);
        GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutString(PrefLuaUri, uri.ToString())!.Apply();
        _luaEdUri = uri;
        _luaEdName = LuaName(uri);
        SaveLuaEditor(run: false);
    }

    void CloseLuaEditor()
    {
        if (_luaEditor == null) return;
        if (!_luaEdDirty) { _luaEditor.Dismiss(); return; }
        new AlertDialog.Builder(this).SetTitle("Unsaved changes")!.SetMessage("Save changes to " + _luaEdName + "?")!
            .SetPositiveButton("Save", (_, _) => { SaveLuaEditor(run: false); if (!_luaEdDirty) _luaEditor?.Dismiss(); })!
            .SetNegativeButton("Discard", (_, _) => _luaEditor?.Dismiss())!
            .SetNeutralButton("Cancel", (_, _) => { })!
            .Show();
    }

    /// <summary>A new script error in the edited script: select its line.</summary>
    void ShowLuaEditorError()
    {
        var err = _host.Lua.LastError;
        if (_luaText == null || err == null || err == _luaEdShownError) return;
        _luaEdShownError = err;
        if (!LuaSyntax.TryParseError(err, out string chunk, out int line, out _) || !string.Equals(chunk, _luaEdName, StringComparison.OrdinalIgnoreCase)) return;
        string text = _luaText.Text ?? "";
        int start = 0;
        for (int i = 1; i < line && start >= 0; i++) { start = text.IndexOf('\n', start); if (start >= 0) start++; }
        if (start < 0) return;
        int end = text.IndexOf('\n', start);
        if (end < 0) end = text.Length;
        _luaText.RequestFocus();
        _luaText.SetSelection(start, end);
        Toast.MakeText(this, "Line " + line + ": " + err, ToastLength.Long)!.Show();
    }

    // ------------------------------------------------------------------ polling: console, editor status, canvas panel

    void EnsureLuaPoll()
    {
        if (_luaHandler != null) return;
        _luaHandler = new Handler(Looper.MainLooper!);
        _luaHandler.Post(LuaPoll);
    }

    int _luaPollSlow;

    void LuaPoll()
    {
        if (_luaHandler == null) return;
        if (++_luaPollSlow >= 6) // ~300 ms
        {
            _luaPollSlow = 0;
            PollLuaConsole();
            if (_luaEditor != null) { UpdateLuaEditorStatus(); ShowLuaEditorError(); }
        }
        _canvasView?.Pump(_host.Lua.Canvases);
        _luaHandler.PostDelayed(LuaPoll, 50);
    }

    LuaCanvasView? _canvasView;

    /// <summary>The Lua canvas panel (below the game in portrait, beside it in landscape when there is room); added under the touch controls.</summary>
    void CreateLuaCanvasPanel(GameLayout root, int index)
    {
        _canvasView = new LuaCanvasView(this);
        root.CanvasPanel = _canvasView;
        root.AddView(_canvasView, index);
        EnsureLuaPoll();
    }
}

/// <summary>Shows the first canvas of the running script (gui.createcanvas / gui.canvas), scaled nearest-neighbour to fit its area.</summary>
public sealed class LuaCanvasView : View
{
    LuaCanvas? _canvas;
    Bitmap? _bmp;
    int[] _px = Array.Empty<int>();
    uint[] _tmp = Array.Empty<uint>();
    int _shown = -1;
    readonly Paint _paint = new() { FilterBitmap = false };

    public LuaCanvasView(Context c) : base(c)
    {
        Visibility = ViewStates.Gone;
        Clickable = false;
        Focusable = false;
    }

    /// <summary>Canvas width / height of the shown canvas (layout), or 0.</summary>
    public int CanvasWidth => _canvas?.Width ?? 0;
    public int CanvasHeight => _canvas?.Height ?? 0;

    public void Pump(LuaCanvas[] list)
    {
        var c = list.FirstOrDefault(x => !x.Closed);
        if (c != _canvas)
        {
            _canvas = c;
            _shown = -1;
            _bmp?.Recycle(); _bmp = null;
            if (c != null)
            {
                _bmp = Bitmap.CreateBitmap(c.Width, c.Height, Bitmap.Config.Argb8888!)!;
                _px = new int[c.Width * c.Height];
                _tmp = new uint[_px.Length];
            }
            Visibility = c != null ? ViewStates.Visible : ViewStates.Gone;
            (Parent as View)?.RequestLayout();
        }
        if (c == null || _bmp == null || c.Version == _shown) return;
        _shown = c.CopyTo(_tmp);
        Buffer.BlockCopy(_tmp, 0, _px, 0, _px.Length * 4);
        _bmp.SetPixels(_px, 0, c.Width, 0, 0, c.Width, c.Height);
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_bmp == null || _canvas == null || Width <= 0 || Height <= 0) return;
        float s = Math.Min(Width / (float)_canvas.Width, Height / (float)_canvas.Height);
        if (s >= 1) s = MathF.Floor(s);
        float w = _canvas.Width * s, h = _canvas.Height * s;
        float x = (Width - w) / 2;
        canvas.DrawBitmap(_bmp, null, new RectF(x, 0, x + w, h), _paint);
    }
}
