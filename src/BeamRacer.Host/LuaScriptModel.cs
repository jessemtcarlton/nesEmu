using NesCore.Scripting;

namespace NesEmu;

/// <summary>
/// Tools > Lua Script Window without its controls, the same in the Windows app (LuaForm) and the cross-platform app (LuaWindow):
/// which file the editor holds and which the running script was loaded from, its line endings, the recent list, running the
/// file or the editor's untitled text, the auto-reload watcher (a file another program changed restarts the script, once the
/// write is finished, and our own saves are not taken for one), and which line of the editor a script error points at.
/// </summary>
public sealed class LuaScriptModel(EmulatorHost host, Settings settings)
{
    public const string UntitledName = "untitled.lua";
    public const string NewScript = "-- New script: runs once per frame. F5 = save & run.\n\nwhile true do\n  gui.text(8, 8, \"frame \" .. emu.framecount())\n  emu.frameadvance()\nend\n";
    public const string MenuTip = "Write and run Lua scripts.";
    public const string WindowName = "Lua Script";
    public const string NewTip = "New script (Ctrl+N).";
    public const string OpenTip = "Open a script and run it (Ctrl+O).";
    public const string SaveTip = "Save (Ctrl+S).";
    public const string SaveAsTip = "Save under a new name (Ctrl+Shift+S).";
    public const string RunTip = "Save the script and (re)start it (F5); an untitled script runs without saving.";
    public const string StopTip = "Stop the script (Shift+F5).";
    public const string RestartTip = "Reload the file from disk and restart it.";
    public const string ClearTip = "Clear the console.";
    public const string AutoTip = "Restart the script when its file changes on disk (an external editor saved it).";
    public const string OverlayTip = "Burn the script's drawing into screenshots.";
    public const string PathTip = "The script file: type a path or pick a recent one, then Enter runs it.";
    public const string EditorTip = "The script. F5 saves and runs it; an error's line is selected.";
    public const string ConsoleTip = "The script's print output and errors.";
    public static readonly (string Name, string[] Patterns) FileType = ("Lua scripts", ["*.lua"]);

    DateTime _stamp, _pending;

    /// <summary>The file in the editor (null: untitled).</summary>
    public string? File { get; private set; }
    /// <summary>The file the running script was loaded from ("" for none or the untitled text).</summary>
    public string LoadedPath { get; private set; } = "";
    /// <summary>The file's lines end in CR LF (kept when saving).</summary>
    public bool Crlf { get; private set; } = true;
    /// <summary>The editor's name for the script.</summary>
    public string Name => File != null ? Path.GetFileName(File) : UntitledName;
    /// <summary>The recent scripts, newest first.</summary>
    public IReadOnlyList<string> Recent => settings.LuaRecent;
    /// <summary>The last script of the recent list that still exists, shown in the editor at the start (not run).</summary>
    public string? Last => settings.LuaRecent.FirstOrDefault(System.IO.File.Exists);

    /// <summary>The window's title.</summary>
    public string Title(bool modified) => "Lua Script - " + Name + (modified ? " *" : "");

    /// <summary>Reads a file for the editor (text with LF line ends); it becomes the editor's file.</summary>
    public string Read(string path)
    {
        string text = System.IO.File.ReadAllText(path);
        Crlf = text.Contains("\r\n", StringComparison.Ordinal) || !text.Contains('\n', StringComparison.Ordinal);
        File = path;
        return text.Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    /// <summary>A new untitled script.</summary>
    public string New()
    {
        File = null;
        Crlf = true;
        return NewScript;
    }

    /// <summary>When the running script was started from the last file, takes it as the loaded one (the window opened later).</summary>
    public void Adopt(string path)
    {
        if (host.Lua.Running && string.Equals(host.Lua.ScriptName, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) { LoadedPath = path; Stamp(path); }
    }

    /// <summary>The editor holds <paramref name="path"/> unchanged.</summary>
    public bool Holds(string path, bool modified) =>
        File != null && !modified && string.Equals(Path.GetFullPath(path), Path.GetFullPath(File), StringComparison.OrdinalIgnoreCase);

    /// <summary>Writes the editor's text (its line ends kept); throws IOException or UnauthorizedAccessException.</summary>
    public void Write(string path, string code)
    {
        System.IO.File.WriteAllText(path, Crlf ? code.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal) : code);
        File = path;
        // our own write: the auto-reload watcher must not restart the script a second time
        if (string.Equals(path, LoadedPath, StringComparison.OrdinalIgnoreCase)) Stamp(path);
    }

    /// <summary>Puts a script first in the recent list (ten kept) and saves the settings.</summary>
    public void AddRecent(string path)
    {
        settings.LuaRecent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        settings.LuaRecent.Insert(0, path);
        if (settings.LuaRecent.Count > 10) settings.LuaRecent.RemoveRange(10, settings.LuaRecent.Count - 10);
        settings.Save();
    }

    /// <summary>Runs a file, the console cleared and headed with its name.</summary>
    public void RunFile(string path)
    {
        LoadedPath = path;
        Stamp(path);
        host.Lua.ClearConsole();
        host.Lua.Print("--- " + Path.GetFileName(path) + " ---");
        host.RunLuaScript(path);
    }

    /// <summary>Runs the editor's untitled text without saving it.</summary>
    public void RunUntitled(string code)
    {
        host.Lua.ClearConsole();
        host.Lua.Print("--- " + UntitledName + " (not saved) ---");
        LoadedPath = "";
        host.RunLuaCode(code, UntitledName, null);
    }

    void Stamp(string path)
    {
        try { _stamp = _pending = System.IO.File.GetLastWriteTimeUtc(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The auto-reload watcher, once a tick: true when the loaded file changed on disk and has stayed unchanged for one
    /// more tick (the other editor finished writing).</summary>
    public bool ChangedOnDisk()
    {
        if (!settings.LuaAutoReload || LoadedPath.Length == 0) return false;
        try
        {
            var t = System.IO.File.GetLastWriteTimeUtc(LoadedPath);
            if (t == _stamp) return false;
            if (t == _pending) return true;
            _pending = t;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    }

    /// <summary>The loaded file changed on disk: whether the editor should take its text (it holds that file), or a note when it
    /// has unsaved edits (then nothing is reloaded or restarted).</summary>
    public bool ExternalChange(bool modified, out bool reloadEditor)
    {
        string path = LoadedPath;
        reloadEditor = File != null && string.Equals(path, File, StringComparison.OrdinalIgnoreCase);
        if (reloadEditor && modified)
        {
            Stamp(path);
            host.Lua.Print("Note: " + Path.GetFileName(path) + " changed on disk, but the editor has unsaved changes: not reloaded (Save & Run uses the editor's text).");
            reloadEditor = false;
            return false;
        }
        return true;
    }

    /// <summary>The editor's line a script error points at (1-based), or 0 when it is in another file or not a script error.</summary>
    public int ErrorLine(string? error)
    {
        if (error == null || !LuaSyntax.TryParseError(error, out string chunk, out int line, out _)) return 0;
        bool same = string.Equals(chunk, Name, StringComparison.OrdinalIgnoreCase)
                    && (File == null ? LoadedPath.Length == 0 : string.Equals(LoadedPath, File, StringComparison.OrdinalIgnoreCase));
        return same ? line : 0;
    }

    /// <summary>The running state: text and colour (ARGB).</summary>
    public (string Text, uint Colour) Status()
    {
        var l = host.Lua;
        return l.Running ? ("Running" + (l.ScriptName != null ? ": " + l.ScriptName : ""), NesCore.Branding.Theme.Green)
            : l.Failed ? ("Stopped (error)", NesCore.Branding.Theme.Amber) : ("Stopped", NesCore.Branding.Theme.Dim);
    }

    /// <summary>The console's lines as one text.</summary>
    public string Console(string newLine) => string.Join(newLine, host.Lua.ConsoleSnapshot());
}
