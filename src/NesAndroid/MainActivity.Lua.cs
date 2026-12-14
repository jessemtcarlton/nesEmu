using Android.App;
using Android.Content;
using Android.OS;
using Android.Widget;
using Android.Graphics;
using Android.Views;

namespace NesAndroid;

public partial class MainActivity
{
    const int RequestLua = 74;
    const string PrefLuaUri = "lua_uri";
    AlertDialog? _luaDialog;
    TextView? _luaConsole;
    Handler? _luaHandler;
    int _luaVersion = -1;

    /// <summary>Game > Lua script…: status + console, with Load / Restart / Stop.</summary>
    void ShowLuaDialog()
    {
        _luaConsole = new TextView(this) { Typeface = Typeface.Monospace, TextSize = 11f };
        _luaConsole.SetPadding(24, 16, 24, 16);
        _luaConsole.SetTextColor(Android.Graphics.Color.Gainsboro);
        var scroll = new ScrollView(this);
        scroll.SetBackgroundColor(Android.Graphics.Color.Rgb(24, 24, 28));
        scroll.AddView(_luaConsole);
        var b = new AlertDialog.Builder(this);
        b.SetTitle("Lua script")!.SetView(scroll)!
            .SetPositiveButton("Load…", (_, _) => PickLuaScript())!
            .SetNeutralButton("Restart", (_, _) => RestartLuaScript())!
            .SetNegativeButton("Stop", (_, _) => { _host.StopLuaScript(); });
        _luaDialog = b.Create();
        _luaDialog!.DismissEvent += (_, _) => { _luaHandler?.RemoveCallbacksAndMessages(null); _luaDialog = null; };
        _luaDialog.Show();
        _luaVersion = -1;
        _luaHandler ??= new Handler(Looper.MainLooper!);
        PollLuaConsole();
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
        _luaHandler!.PostDelayed(PollLuaConsole, 300);
    }

    void PickLuaScript()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);
        try { StartActivityForResult(intent, RequestLua); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    void RestartLuaScript()
    {
        var s = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetString(PrefLuaUri, null);
        if (s == null) { PickLuaScript(); return; }
        RunLuaFromUri(Android.Net.Uri.Parse(s)!);
    }

    void RunLuaFromUri(Android.Net.Uri uri)
    {
        try
        {
            string code;
            using (var stream = ContentResolver!.OpenInputStream(uri) ?? throw new Java.IO.IOException("Cannot open file"))
            using (var rd = new StreamReader(stream)) code = rd.ReadToEnd();
            string name = uri.LastPathSegment ?? "script.lua";
            int slash = name.LastIndexOfAny(new[] { '/', ':' });
            if (slash >= 0) name = name[(slash + 1)..];
            _host.Lua.ClearConsole();
            bool ok = _host.RunLuaScript(code, name);
            Toast.MakeText(this, ok ? "Lua script running: " + name : "Lua script failed (see Game > Lua script)", ToastLength.Short)!.Show();
            if (!ok) ShowLuaDialog();
        }
        catch (Exception ex) { Toast.MakeText(this, "Cannot run script: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleLuaResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestLua) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        try { ContentResolver!.TakePersistableUriPermission(data.Data, ActivityFlags.GrantReadUriPermission); } catch { }
        GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutString(PrefLuaUri, data.Data.ToString())!.Apply();
        RunLuaFromUri(data.Data);
        return true;
    }
}
