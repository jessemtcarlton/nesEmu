using NesCore;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Tools > Cheats and RAM search, and the Debug menu's viewers (the NES game): the menu items open their windows; the RAM
// search finds a byte the test wrote, narrows it with a next scan, lists it and holds it frozen against a write; the cheat
// window refuses a bad code, adds a RAM code that the console then reads, ticks it off and removes it, and its paste box and
// database read; the memory viewer edits a RAM byte by typed hex digits; the tile, sprite and palette window and the
// background layer window draw the console's data and name what is under the pointer. Every window: a shot, the dark theme,
// tooltips by the house rules, no failed refresh.
static partial class SelfTest
{
    static bool _toolsChecked;

    static void ToolChecks(AppSession session, TestUi ui, List<MenuNode> menus, string tag)
    {
        _toolsChecked = true;
        var h = session.Host;
        var all = menus.SelectMany(m => m.All()).ToList();
        foreach (var (text, tool) in new[] { ("_Cheats…", ToolWindow.Cheats), ("_RAM search…", ToolWindow.RamSearch), ("_Memory viewer", ToolWindow.Memory),
            ("_Pattern tables & sprites", ToolWindow.Tiles), ("_Nametable (background) viewer", ToolWindow.Layers), ("_TAS editor…", ToolWindow.Tas) })
        {
            var node = all.FirstOrDefault(n => n.Text == text);
            node?.Click?.Invoke();
            Check(node != null && node.Enabled?.Invoke() != false && ui.Tools.LastOrDefault() == tool && ToolWindows.Offered(tool, h),
                $"{tag}: {text.Replace("_", "", StringComparison.Ordinal)} is in the menus and opens its window");
        }
        RamSearchChecks(h);
        CheatChecks(h, ui);
        MemoryChecks(h);
        PictureViewerChecks(h);
        TasChecks(session, ui);
        DebugChecks(session, ui, menus, tag, _outDir); // SelfTest.Debug.cs
    }

    /// <summary>The TAS editor: a project opens with the window; a button painted down five rows in the piano roll is one undo
    /// step (undone and redone); the shared demo (input, a marker, a branch, seeks) shows in the side lists and the status line;
    /// rows copied and pasted, a paste without rows refused; the project saved, opened again and exported as .fm2 and .bk2;
    /// a shot and tips; closing ends the project in the host.</summary>
    static void TasChecks(AppSession session, TestUi ui)
    {
        var h = session.Host;
        bool paused = h.Paused;
        h.Paused = true;
        var w = new TasEditorWindow(session, ui);
        w.Show();
        Pump();
        try
        {
            var p = w.Project;
            Check(p.Editor != null && h.Tas == p.Editor, $"TAS editor: a project opens with the window ({w.StatusText})");
            if (p.Editor is not { } e) return;
            var roll = w.Roll;
            roll.PressCell(5, 7, false); // pad 1, A
            for (int r = 6; r <= 9; r++) roll.Drag(r);
            roll.Release();
            bool painted;
            lock (h.EmuLock) painted = Enumerable.Range(5, 5).All(f => e.GetButton(f, 0, NesCore.Controller.A)) && !e.GetButton(10, 0, NesCore.Controller.A);
            string undo = p.UndoText;
            p.Do(x => x.Undo());
            bool undone;
            lock (h.EmuLock) undone = !e.GetButton(5, 0, NesCore.Controller.A) && !e.GetButton(9, 0, NesCore.Controller.A);
            p.Do(x => x.Redo());
            Check(painted && undo.Contains("Draw input", StringComparison.Ordinal) && undone && e.GetButton(7, 0, NesCore.Controller.A),
                $"TAS editor: a button painted down five rows is one undo step ({undo}), undone and redone");
            string demo = p.Demo();
            w.SafeRefresh();
            Check(w.MarkerRows == 1 && w.BranchRows == 1 && w.StatusText.StartsWith("Frame 180 / ", StringComparison.Ordinal) && w.RefreshFailures == 0,
                $"TAS editor: the demo's marker, branch and frame show ({demo}; {w.StatusText})");
            int len = p.Length;
            string copied = p.Copy(100, 10);
            string pasted = p.Paste(len, copied, insert: true);
            string refused = p.Paste(0, "not input", insert: false);
            Check(pasted == "Pasted 10 frame(s)" && p.Length == len + 10 && refused == TasProject.NoInputRows, $"TAS editor: ten rows copied and pasted at the end ({pasted}), text without rows refused");
            string file = Path.Combine(NesEmu.Settings.DataDir, "avalonia-tas.nesmov");
            string saved = p.Save(file);
            string fm2 = Path.ChangeExtension(file, ".fm2"), bk2 = Path.ChangeExtension(file, ".bk2");
            p.Export(fm2, bk2: false);
            p.Export(bk2, bk2: true);
            int length = p.Length;
            string opened = p.Open(file);
            int fm2Length = NesEmu.MovieFiles.Load(fm2, []).Length, bk2Length = NesEmu.MovieFiles.Load(bk2, []).Length;
            w.SafeRefresh();
            Check(!p.Dirty && p.Length == length && fm2Length == length && bk2Length == length && p.Path == file,
                $"TAS editor: saved, opened again and exported ({saved}; {opened}; fm2 {fm2Length}, bk2 {bk2Length} frames)");
            Pump();
            using (var shot = Shot(w, "avalonia-tas-editor")) Check(shot != null && DarkCorner(shot), "TAS editor: drawn in the dark theme");
            TipsAudit(w, "TAS editor");
        }
        finally
        {
            w.Close();
            Pump();
            h.Paused = paused;
        }
        Check(h.Tas == null, "TAS editor: closing the window ends the project");
    }

    static bool _tasOtherChecked;

    /// <summary>The TAS editor on the first game that is not the NES's: offered in Tools; the piano roll's columns are the core's
    /// buttons; a button painted down five rows; the shared demo (input, a marker, a branch, seeks); rows of the system copied
    /// and pasted; the project saved and opened again; a .bk2 exported and read back where BizHawk's names are known, and the
    /// .fm2 export refused; closing ends the project.</summary>
    static void TasOtherChecks(AppSession session, TestUi ui, List<MenuNode> menus, string tag)
    {
        _tasOtherChecked = true;
        var h = session.Host;
        var node = menus.SelectMany(m => m.All()).FirstOrDefault(n => n.Text == "_TAS editor…");
        Check(node != null && node.ShowsFor(h.RunningSystem) && node.Enabled?.Invoke() != false && ToolWindows.Offered(ToolWindow.Tas, h),
            $"{tag}: Tools > TAS editor is offered");
        bool paused = h.Paused;
        h.Paused = true;
        var w = new TasEditorWindow(session, ui);
        w.Show();
        Pump();
        try
        {
            var p = w.Project;
            Check(p.Editor != null && h.Tas == p.Editor, $"{tag}: TAS editor: a project opens with the window ({w.StatusText})");
            if (p.Editor is not { } e) return;
            string cols;
            NesCore.Tas.TasColumn first;
            lock (h.EmuLock)
            {
                cols = string.Join(" | ", e.Layout.Groups.Select(g => g.Name + " " + string.Join(" ", g.Columns.Select(c => c.Label))));
                first = e.Layout.Columns[0];
            }
            Check(!e.Layout.IsNes && e.Layout.Columns.Count > 0, $"{tag}: TAS editor columns are the core's buttons ({cols})");
            var roll = w.Roll;
            roll.PressCell(5, 0, false);
            for (int r = 6; r <= 9; r++) roll.Drag(r);
            roll.Release();
            bool painted;
            lock (h.EmuLock) painted = Enumerable.Range(5, 5).All(f => e.GetButton(f, first.Port, first.Mask)) && !e.GetButton(10, first.Port, first.Mask);
            Check(painted, $"{tag}: TAS editor: {first.Name} painted down five rows");
            string demo = p.Demo();
            w.SafeRefresh();
            Check(w.MarkerRows == 1 && w.BranchRows == 1 && w.StatusText.StartsWith("Frame 180 / ", StringComparison.Ordinal) && w.RefreshFailures == 0,
                $"{tag}: TAS editor: the demo's marker, branch and frame show ({demo}; {w.StatusText})");
            int len = p.Length;
            string pasted = p.Paste(len, p.Copy(100, 10), insert: true);
            Check(pasted == "Pasted 10 frame(s)" && p.Length == len + 10, $"{tag}: TAS editor: ten of the system's rows copied and pasted ({pasted})");
            string file = Path.Combine(NesEmu.Settings.DataDir, "avalonia-tas-other.nesmov");
            string saved = p.Save(file);
            int length = p.Length;
            string opened = p.Open(file);
            Check(!p.Dirty && p.Length == length, $"{tag}: TAS editor: saved and opened again ({saved}; {opened})");
            string fm2 = Path.ChangeExtension(file, ".fm2"), bk2 = Path.ChangeExtension(file, ".bk2");
            try { p.Export(fm2, bk2: false); Check(false, $"{tag}: TAS editor: the .fm2 export is refused"); }
            catch (InvalidOperationException ex) { Check(true, $"{tag}: TAS editor: the .fm2 export is refused ({ex.Message})"); }
            if (NesCore.Bk2Platform.For(h.Core.System) != null)
            {
                string said = p.Export(bk2, bk2: true);
                int back = NesEmu.MovieFiles.Load(bk2, [], h).Length;
                Check(back == length, $"{tag}: TAS editor: a BizHawk .bk2 exported and read back ({said}; {back} frames)");
            }
            Pump();
            using (var shot = Shot(w, "avalonia-tas-editor-other")) Check(shot != null && DarkCorner(shot), $"{tag}: TAS editor drawn in the dark theme");
            lock (h.EmuLock) e.Dirty = false;
        }
        finally
        {
            w.Close();
            Pump();
            h.Paused = paused;
        }
        Check(h.Tas == null, $"{tag}: TAS editor: closing the window ends the project");
    }

    static byte Ram(EmulatorHost h, int a) { lock (h.EmuLock) return h.Nes.Ram[a]; }

    static void SetRam(EmulatorHost h, int a, byte v) { lock (h.EmuLock) h.Nes.Ram[a] = v; }

    static void RamSearchChecks(EmulatorHost h)
    {
        const int Address = 0x0010;
        var w = new RamSearchWindow(h);
        w.Show();
        Pump();
        var m = w.Model;
        SetRam(h, Address, 0x42);
        h.SetPausedSynced(true);
        try
        {
            m.KindIndex = 0; // exact value
            bool first = m.First("66", "");
            int afterFirst = m.Count;
            SetRam(h, Address, 0x43);
            m.KindIndex = RamSearchModel.NextKinds.ToList().FindIndex(k => k.Cmp == ScanCompare.Increased);
            bool next = m.Next("", "");
            int at = Enumerable.Range(0, m.Count).FirstOrDefault(k => m.Search!.Address(k) == Address, -1);
            w.TestAfterScan();
            w.SafeRefresh();
            Check(w.KindShown == "Increased", $"ram search: the scan type box shows the comparison used ({w.KindShown})");
            Check(first && next && afterFirst >= 1 && at >= 0 && m.Count <= afterFirst && m.Values(at).Now == "67" && m.Values(at).First == "66",
                $"ram search: a first scan for 66 ({afterFirst} results) and an Increased next scan ({m.Count}) keep $0010, its value now 67 and 66 at the first scan");
            m.AddResults([at]);
            var e = m.Entries.LastOrDefault(x => x.Address == Address);
            m.SetValue(e!, "80");
            m.SetFrozen(e!, true);
            Check(e != null && Ram(h, Address) == 80, $"ram search: the address list writes a value typed ({Ram(h, Address)})");
            SetRam(h, Address, 1);
        }
        finally { h.SetPausedSynced(false); }
        WaitFrames(h, 3);
        Check(Ram(h, Address) == 80, $"ram search: a frozen row is written back every frame ({Ram(h, Address)} after the game's byte was set to 1)");
        Check(m.First("", "") && !m.Active && m.Status == "Search reset.", "ram search: the first scan button starts a new search once one is under way");
        bool badAddress = !m.AddAddress("zz") && m.Status.StartsWith("Enter an address", StringComparison.Ordinal);
        Check(badAddress, $"ram search: a bad address is refused ({m.Status})");
        w.SafeRefresh();
        using (var shot = Shot(w, "avalonia-ram-search")) Check(shot != null && DarkCorner(shot), "ram search: the window is drawn in the dark theme");
        TipsAudit(w, "ram search");
        var rows = m.Entries.Where(x => x.Address == Address).ToList();
        m.Remove(rows);
        Check(m.Entries.All(x => x.Address != Address) && w.RefreshFailures == 0, $"ram search: rows are removed, {w.RefreshFailures} failed refreshes");
        w.Close();
    }

    static void CheatChecks(EmulatorHost h, TestUi ui)
    {
        var w = new CheatsWindow(h, ui);
        w.Show();
        Pump();
        int before = CheatEditing.List(h).Length;
        w.CodeBox.Text = "not a code";
        w.Add();
        bool refused = w.Error.Length > 0 && CheatEditing.List(h).Length == before;
        Check(refused, $"cheats: a bad code is refused ({w.Error})");
        w.CodeBox.Text = "0011=5A";
        w.DescriptionBox.Text = "selftest";
        w.Add();
        var list = CheatEditing.List(h);
        var added = list.FirstOrDefault(c => c.Description == "selftest");
        Check(added != null && list.Length == before + 1 && w.List.RowCount() == list.Length && w.Error.Length == 0,
            $"cheats: a RAM code is added to the list ({added?.Code} = {added?.Describe()})");
        if (added != null)
        {
            if (!added.Enabled) CheatEditing.SetEnabled(h, added, true);
            WaitFrames(h, 3);
            byte held = Ram(h, 0x11);
            CheatEditing.SetEnabled(h, added, false);
            Check(held == 0x5A && !added.Enabled, $"cheats: the ticked RAM code holds the byte (${held:X2}), and unticks");
        }
        var paste = new CheatPasteWindow();
        paste.Show();
        paste.Text.Text = "SXIOPO Infinite lives\n0075=09 Nine\n";
        Pump();
        Check(paste.Preview.Length > 0, $"cheats: the paste box counts the codes it reads ({paste.Preview})");
        TipsAudit(paste, "cheat paste box");
        paste.Close();
        var db = new CheatDatabaseWindow(CheatEditing.RomNames(h));
        db.Show();
        Pump();
        Check(db.GamesShown > 0 && db.StatusText.Length > 0, $"cheats: the database lists games ({db.GamesShown}; {db.StatusText})");
        using (var shot = Shot(db, "avalonia-cheat-database")) Check(shot != null && DarkCorner(shot), "cheats: the database window is drawn in the dark theme");
        TipsAudit(db, "cheat database");
        db.Close();
        using (var shot = Shot(w, "avalonia-cheats")) Check(shot != null && DarkCorner(shot), "cheats: the window is drawn in the dark theme");
        TipsAudit(w, "cheats");
        if (added != null) CheatEditing.Remove(h, added);
        Check(CheatEditing.List(h).Length == before, "cheats: the code is removed");
        w.Close();
    }

    static void MemoryChecks(EmulatorHost h)
    {
        var w = new MemoryWindow(h);
        w.Show();
        Pump();
        w.SafeRefresh();
        Check(w.Spaces.ItemCount > 0 && w.Spaces.SelectedIndex == 0, $"memory viewer: {w.Spaces.ItemCount} memory spaces listed");
        h.SetPausedSynced(true);
        try
        {
            w.Hex.GoTo(0x12);
            w.SafeRefresh();
            w.Hex.TypeDigit(0xA);
            w.Hex.TypeDigit(0x5);
            Check(Ram(h, 0x12) == 0xA5 && w.Hex.Selected == 0x13, $"memory viewer: two hex digits typed on $0012 write ${Ram(h, 0x12):X2} and move on");
            w.Hex.GoTo(0x12);
            w.SafeRefresh();
            Check(w.StatusText.Contains("$0012", StringComparison.Ordinal) && w.StatusText.Contains("$A5", StringComparison.Ordinal), $"memory viewer: the status names the byte ({w.StatusText})");
        }
        finally { h.SetPausedSynced(false); }
        using (var shot = Shot(w, "avalonia-memory")) Check(shot != null && DarkCorner(shot), "memory viewer: the window is drawn in the dark theme");
        TipsAudit(w, "memory viewer");
        Check(w.RefreshFailures == 0, $"memory viewer: {w.RefreshFailures} failed refreshes");
        w.Close();
    }

    static void PictureViewerChecks(EmulatorHost h)
    {
        var t = new TilesWindow(h);
        t.Show();
        Pump();
        WaitFrames(h, 2);
        t.SafeRefresh();
        bool sheetDrawn = Enumerable.Range(0, t.Sheet0.ImageWidth).Any(x => t.Sheet0.PixelAt(x, 8) != t.Sheet0.PixelAt(0, 0) || x > 0 && t.Sheet0.PixelAt(x, 20) != t.Sheet0.PixelAt(x - 1, 20));
        Check(t.Sprites == 64 && t.Sheet0.ImageWidth == 128 && t.Sheet0.ImageHeight == 128 && t.Layer.ImageWidth == h.Core.FrameWidth && sheetDrawn,
            $"tiles: 64 sprites, a 128x128 pattern table with tiles drawn, a {t.Layer.ImageWidth}x{t.Layer.ImageHeight} sprite layer");
        t.TestSelect(0);
        Check(t.SpriteText.StartsWith("Sprite 0:", StringComparison.Ordinal), $"tiles: a sprite picked is described ({t.SpriteText})");
        using (var shot = Shot(t, "avalonia-tiles")) Check(shot != null && DarkCorner(shot), "tiles: the window is drawn in the dark theme");
        TipsAudit(t, "tiles");
        Check(t.RefreshFailures == 0, $"tiles: {t.RefreshFailures} failed refreshes");
        t.Close();

        var l = new LayersViewerWindow(h);
        l.Show();
        Pump();
        l.SafeRefresh();
        var px = l.View;
        int colours = Enumerable.Range(0, 64).Select(i => px.PixelAt(i * 7 % px.ImageWidth, i * 5 % px.ImageHeight)).Distinct().Count();
        l.TestHover(16, 16);
        Check(l.Shown.MapWidth == 512 && l.Shown.MapHeight == 480 && px.ImageWidth == 512 && l.InfoText.Length > 0,
            $"layers: the NES's four nametables (512x480, {colours} colours sampled), the hover names the tile ({l.InfoText.Split('\n')[0]})");
        using (var shot = Shot(l, "avalonia-layers")) Check(shot != null && DarkCorner(shot), "layers: the window is drawn in the dark theme");
        TipsAudit(l, "layers");
        Check(l.RefreshFailures == 0, $"layers: {l.RefreshFailures} failed refreshes");
        l.Close();
    }
}
