using NesEmu;

namespace BeamRacer.CrossPlatform;

// Tools > Lua Script Window (LuaScriptModel, shared with the Windows app) and the canvas windows: the menu item opens it; a canvas
// script runs and its canvas opens in a window of its own and draws; a script with an error on line 6 stops, and line 6 is
// selected in the editor; stopping closes the canvas; the editor's untitled text runs without saving; Save keeps the file's CR LF
// line ends; a change made to the file by another program restarts the script with the new text (auto-reload). Shots of the
// editor, the error and the canvas; the dark theme; tooltips by the house rules.
static partial class SelfTest
{
    static void LuaChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, string rom, string outDir)
    {
        if (!commands.OpenGame(rom)) { Check(false, "Lua window: the test game opens"); return; }
        var h = session.Host;
        var item = menus.SelectMany(m => m.All()).FirstOrDefault(n => n.Text == "_Lua Script Window…");
        item?.Click?.Invoke();
        Check(item != null && item.Enabled?.Invoke() != false && ui.Tools.LastOrDefault() == ToolWindow.Lua, "Lua window: Tools > Lua Script Window opens it");
        string dir = Path.GetFullPath(outDir);
        string canvasScript = Path.Combine(dir, "avalonia-canvas.lua");
        File.WriteAllText(canvasScript, "-- the selftest's canvas\r\nlocal c = gui.canvas(160, 90, 'selftest canvas')\r\nwhile true do\r\n  c:Clear(0xFF102030)\r\n  c:DrawText(4, 4, 'frame ' .. emu.framecount(), 'white')\r\n  print('frame ' .. emu.framecount())\r\n  emu.frameadvance()\r\nend\r\n");
        string bad = Path.Combine(dir, "avalonia-error.lua");
        File.WriteAllText(bad, "-- selftest: a runtime error on line 6\nlocal t = nil\nlocal n = 0\nwhile n < 3 do n = n + 1; emu.frameadvance() end\ngui.text(8, 8, 'about to fail')\nprint(t.field)\n");
        var main = new MainWindow(session, null);
        main.Show();
        var w = new LuaWindow(h, session.Settings, ui);
        w.Show();
        Pump();
        void Frames(int n)
        {
            h.Paused = false;
            long end = Interlocked.Read(ref h.FramesRun) + n;
            PumpUntil(() => Interlocked.Read(ref h.FramesRun) >= end, 8000);
            main.SyncLuaCanvases();
            w.Tick();
            Pump();
        }
        try
        {
            w.OpenScript(canvasScript, run: true).GetAwaiter().GetResult();
            Frames(30);
            var cw = main.CanvasWindows.FirstOrDefault();
            Check(h.Lua.Running && w.StatusText.StartsWith("Running", StringComparison.Ordinal) && w.ConsoleText.Contains("frame ", StringComparison.Ordinal),
                $"Lua window: the canvas script runs and prints ({w.StatusText}; {h.Lua.LastError})");
            Check(cw != null && cw.IsVisible && cw.Shown >= 0 && cw.Canvas.Width == 160, $"Lua window: the script's canvas opens in its own window and draws (version {cw?.Shown})");
            var kinds = w.Colours.Tokens(w.Document).Select(t => t.Kind).ToHashSet();
            Check(w.LineNumbers && kinds.SetEquals([NesCore.Scripting.LuaTokenKind.Keyword, NesCore.Scripting.LuaTokenKind.Api, NesCore.Scripting.LuaTokenKind.String, NesCore.Scripting.LuaTokenKind.Number, NesCore.Scripting.LuaTokenKind.Comment]),
                $"Lua window: line numbers, and the shared lexer colours keywords, API names, strings, numbers and comments ({string.Join(", ", kinds)})");
            using (var shot = Shot(w, "avalonia-lua-editor")) Check(shot != null && DarkCorner(shot), "Lua window: drawn in the dark theme");
            if (cw != null) using (Shot(cw, "avalonia-lua-canvas")) { }
            TipsAudit(w, "Lua window");

            w.OpenScript(bad, run: true).GetAwaiter().GetResult();
            Frames(10);
            var (s, e) = w.Selection;
            string selected = w.Code[Math.Min(s, e)..Math.Max(s, e)];
            Check(!h.Lua.Running && h.Lua.Failed && w.ErrorLine == 6 && selected == "print(t.field)", $"Lua window: the error stops the script and line {w.ErrorLine} is selected ({selected}; {h.Lua.LastError})");
            Check(!main.CanvasWindows.Any(), "Lua window: the canvas window closes when the script stops");
            using (Shot(w, "avalonia-lua-editor-error")) { }

            // the untitled text runs without saving
            w.OpenScript(canvasScript, run: false).GetAwaiter().GetResult();
            h.StopLuaScript();
            var model = new LuaScriptModel(h, session.Settings);
            model.RunUntitled("print('hello from the editor')");
            Frames(3);
            Check(w.ConsoleText.Contains("hello from the editor", StringComparison.Ordinal), "Lua window: untitled text runs from the editor");

            // Save keeps CR LF; another program's change restarts the script with the new text
            w.Code = w.Code.Replace("'selftest canvas'", "'saved canvas'", StringComparison.Ordinal);
            bool saved = w.Save().GetAwaiter().GetResult();
            string onDisk = File.ReadAllText(canvasScript);
            Check(saved && onDisk.Contains("'saved canvas'", StringComparison.Ordinal) && onDisk.Contains("\r\n", StringComparison.Ordinal) && !w.Title!.EndsWith('*'),
                "Lua window: Save writes the file with its CR LF line ends");
            w.SaveAndRun().GetAwaiter().GetResult();
            Frames(5);
            File.WriteAllText(canvasScript, onDisk.Replace("'saved canvas'", "'reloaded canvas'", StringComparison.Ordinal));
            File.SetLastWriteTimeUtc(canvasScript, DateTime.UtcNow.AddSeconds(5));
            w.Tick(); // the change is seen
            w.Tick(); // unchanged for a tick: the script restarts with it
            Frames(5);
            Check(w.Code.Contains("'reloaded canvas'", StringComparison.Ordinal) && h.Lua.Running && main.CanvasWindows.Any(c => c.Canvas.Title == "reloaded canvas"),
                $"Lua window: a change made by another program reloads the editor and restarts the script ({main.CanvasWindows.FirstOrDefault()?.Canvas.Title})");
        }
        finally
        {
            h.StopLuaScript();
            main.SyncLuaCanvases();
            w.Close();
            main.Close();
            Pump();
        }
    }
}
