using NesCore.Display;

namespace NesEmu;

static partial class Program
{
    /// <summary>The lists that stay open on a choice (MenuStaysOpen.cs), by their labels without access keys.</summary>
    static readonly string[] StayingOpenLists =
        ["Filter", "Video signal", "TV frame", "Aspect ratio", "Scale", "Palette", "On-screen display", "Layers", "Autofire / autohold (TAS)", "State slot", "Speed", "Run-ahead", "Sound"];

    /// <summary>
    /// The selftest's menu pass of the menu audit's step 1 (docs/site/ux-audit.md), with the NES game loaded: every list of
    /// <see cref="StayingOpenLists"/> is marked to stay open; choosing a filter, a video signal, a TV frame and a state slot ticks
    /// it, applies it and leaves the list open, and so does a switch inside a list made again on open (Layers); a window item
    /// ("…") in such a list and an item of an ordinary menu (View &gt; Show FPS) close the menu, and an action marked to close
    /// does too. No menu label shows an old name (MenuNames). The volume items and the Mute hotkey change the host's level.
    /// </summary>
    static int MenusSelfTest(MainForm form, EmulatorHost host, string nesRom)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: menus: FAIL " + what); } }
        static string Plain(string? t) => (t ?? "").Replace("&", "", StringComparison.Ordinal);
        if (!host.NesActive && !form.OpenRom(nesRom)) { Console.Error.WriteLine("selftest: menus: could not open " + nesRom); return 46; }
        Pump(150);
        var roots = form.MenuRootsForTest;

        // the Open dialog's "Games" filter lists every type a built-in system opens (docs/site/manual/opening-games.md)
        var games = MainForm.OpenGameFilter.Split('|')[1].Split(';').ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = NesCore.Systems.Platforms.BuiltIn.SelectMany(p => p.Extensions).Distinct().Where(e => !games.Contains("*" + e)).ToList();
        Check(missing.Count == 0, "the Open dialog's Games filter lists every built-in extension (missing " + string.Join(" ", missing) + ")");

        foreach (var name in StayingOpenLists)
        {
            var list = FindMenuItem(roots, name) ?? FindMenuStartingWith(roots, name);
            Check(list != null && MenuStaysOpen.IsMarked(list), name + " stays open on a choice");
        }

        var view = FindMenuItem(roots, "View")!;
        ToolStripMenuItem Sub(ToolStripMenuItem parent, string text) => parent.DropDownItems.OfType<ToolStripMenuItem>().First(i => Plain(i.Text).StartsWith(text, StringComparison.Ordinal));
        void Open(params ToolStripMenuItem[] chain) { foreach (var m in chain) { m.ShowDropDown(); Pump(30); } }
        void CloseAll() { view.HideDropDown(); foreach (ToolStripItem r in roots) if (r is ToolStripMenuItem m) m.HideDropDown(); Pump(30); }

        // a choice: the list stays open, the tick moves, the setting applies at once
        var filter = Sub(view, "Filter");
        Open(view, filter);
        var scan = Sub(filter, "Scanlines");
        scan.PerformClick();
        Pump(60);
        Check(filter.DropDown.Visible && view.DropDown.Visible, "View > Filter stays open after a choice");
        Check(scan.Checked && form.GameView.Options.Filter == FilterMode.Scanlines, "the filter applies at once and its tick moves");
        var nearest = Sub(filter, "Nearest");
        nearest.PerformClick();
        Pump(60);
        Check(filter.DropDown.Visible && nearest.Checked && !scan.Checked && form.GameView.Options.Filter == FilterMode.Nearest, "a second choice in the open list: ticked, applied, still open");
        CloseAll();

        var signal = Sub(view, "Video signal");
        Open(view, signal);
        Sub(signal, "Composite").PerformClick();
        Pump(60);
        Check(signal.DropDown.Visible && form.GameView.Options.Signal == SignalMode.Composite, "View > Video signal stays open and applies");
        Sub(signal, "RGB").PerformClick();
        Pump(30);
        CloseAll();

        var tv = Sub(view, "TV frame");
        Open(view, tv);
        Sub(tv, "90s black TV").PerformClick();
        Pump(60);
        Check(tv.DropDown.Visible && form.GameView.Options.TvFrame == TvFrameStyle.BlackTv, "View > TV frame stays open and applies");
        Sub(tv, "None").PerformClick();
        Pump(30);
        CloseAll();

        var file = FindMenuItem(roots, "File")!;
        var slots = Sub(file, "State slot");
        Open(file, slots);
        Sub(slots, "Slot 3").PerformClick();
        Pump(60);
        Check(slots.DropDown.Visible && Sub(slots, "Slot 3").Checked, "File > State slot stays open and ticks the slot");
        Sub(slots, "Slot 0").PerformClick();
        Pump(30);
        CloseAll();

        // a list made again each time it opens: the switch keeps it open and its tick follows the core
        var layers = Sub(view, "Layers");
        Open(view, layers);
        var sprites = layers.DropDownItems.OfType<ToolStripMenuItem>().FirstOrDefault(i => Plain(i.Text).StartsWith("sprites", StringComparison.Ordinal));
        if (sprites != null)
        {
            sprites.PerformClick();
            Pump(80);
            var after = layers.DropDownItems.OfType<ToolStripMenuItem>().First(i => Plain(i.Text).StartsWith("sprites", StringComparison.Ordinal));
            Check(layers.DropDown.Visible && !after.Checked, "View > Layers stays open after a switch and its tick follows");
            after.PerformClick();
            Pump(80);
        }
        else Check(false, "View > Layers lists the NES's sprites");
        CloseAll();

        // the palette list holds the palettes only since the cleanup (a .pal file and the NTSC knobs: Settings > Video); any item of
        // an ordinary menu closes the menu
        var palette = Sub(view, "Palette");
        Check(MenuStaysOpen.KeepsOpen(Sub(palette, "Greyscale")), "a palette choice keeps the menu open");
        Check(palette.DropDownItems.OfType<ToolStripMenuItem>().All(i => i.Tag is int), "View > Palette lists only palettes: "
            + string.Join(", ", palette.DropDownItems.OfType<ToolStripMenuItem>().Where(i => i.Tag is not int).Select(i => Plain(i.Text))));
        bool fps = form.GameView.ShowFps;
        Open(view);
        Sub(view, "Show FPS").PerformClick();
        Pump(60);
        Check(!view.DropDown.Visible, "View > Show FPS (an ordinary menu's item) closes the menu");
        if (form.GameView.ShowFps != fps) { Open(view); Sub(view, "Show FPS").PerformClick(); Pump(60); }
        CloseAll();

        // an action marked to close, in a list that stays open
        using (var strip = new ContextMenuStrip())
        {
            var list = new ToolStripMenuItem("List");
            var choice = new ToolStripMenuItem("Choice");
            var action = MenuStaysOpen.Closes(new ToolStripMenuItem("Action"));
            var window = new ToolStripMenuItem("Window…");
            list.DropDownItems.AddRange(new ToolStripItem[] { choice, window, action });
            strip.Items.Add(MenuStaysOpen.Apply(list));
            strip.Show(form, new Point(10, 10));
            Pump(30);
            list.ShowDropDown();
            Pump(30);
            choice.PerformClick();
            Pump(30);
            Check(list.DropDown.Visible, "a choice keeps its list open (a test menu)");
            Check(!MenuStaysOpen.KeepsOpen(window) && MenuStaysOpen.KeepsOpen(choice), "a window item (…) in a list that stays open closes the menu (a test menu)");
            action.PerformClick();
            Pump(30);
            Check(!list.DropDown.Visible && !strip.Visible, "an action marked to close closes the menu (a test menu)");
        }

        // one name per thing: no label of any menu shows an old name
        var old = new List<string>();
        void Walk(ToolStripItemCollection items)
        {
            foreach (ToolStripItem it in items)
            {
                if (it is not ToolStripMenuItem mi) continue;
                if (MenuNames.OldNameIn(mi.Text ?? "") is { } r) old.Add($"\"{Plain(mi.Text)}\" (now \"{r.Name}\")");
                Walk(mi.DropDownItems);
            }
        }
        Walk(roots);
        Check(old.Count == 0, "no menu shows an old name: " + string.Join(", ", old));
        Check(FindMenuItem(roots, "Open game…") != null && FindMenuItem(roots, "Recent games") != null && FindMenuItem(roots, "Read-only playback") != null
              && FindMenuItem(roots, "Picture settings…") != null && FindMenuItem(roots, "Settings…") != null, "the chosen names are in the menus");

        // volume and mute: the items and the hotkeys set the host's level (the samples' scaling is frontendtest's)
        var emu = FindMenuItem(roots, "Emulation")!;
        var sound = Sub(emu, "Sound");
        var volume = Sub(sound, "Volume");
        Open(emu, sound, volume);
        Sub(volume, "50%").PerformClick();
        Pump(60);
        Check(host.Volume == 50 && volume.DropDown.Visible && Plain(volume.Text) == "Volume (50%)", "Sound > Volume > 50%: the host plays at 50%, the list stays open, the label says so");
        Sub(sound, "Mute").PerformClick();
        Pump(60);
        Check(host.Muted && host.Volume == 50 && sound.DropDown.Visible, "Sound > Mute mutes and keeps the volume");
        CloseAll();
        form.RunHotkeyForTest(Hotkey.Mute);
        Check(!host.Muted && host.HudMessage == "Volume 50%", "the Mute hotkey unmutes and says the level on screen");
        form.RunHotkeyForTest(Hotkey.VolumeUp);
        Check(host.Volume == 60 && host.HudMessage == "Volume 60%", "Volume up: one step louder, named on screen");
        form.RunHotkeyForTest(Hotkey.VolumeDown);
        form.RunHotkeyForTest(Hotkey.VolumeDown);
        Check(host.Volume == 40, "Volume down: one step quieter");
        form.SetVolumeForTest(100, false);

        // the cycle hotkeys: every choice once, then back to the first; the HUD names it
        var start = form.GameView.Options.Filter;
        var seen = new List<FilterMode>();
        for (int i = 0; i < DisplayChoices.Filters.Length; i++) { form.RunHotkeyForTest(Hotkey.NextFilter); seen.Add(form.GameView.Options.Filter); }
        Check(seen.Distinct().Count() == DisplayChoices.Filters.Length && seen[^1] == start, "Next filter goes through every filter and wraps: " + string.Join(", ", seen));
        Check(host.HudMessage == DisplayChoices.Message("Filter", DisplayChoices.FilterName(start)), "the HUD names the filter: " + host.HudMessage);
        form.RunHotkeyForTest(Hotkey.PreviousFilter);
        Check(form.GameView.Options.Filter == DisplayChoices.Next(DisplayChoices.Filters, start, -1), "Previous filter goes back one (wrapping)");
        form.RunHotkeyForTest(Hotkey.NextFilter);
        var tvStart = form.GameView.Options.TvFrame;
        for (int i = 0; i < DisplayChoices.TvFrames.Length; i++) form.RunHotkeyForTest(Hotkey.NextTvFrame);
        Check(form.GameView.Options.TvFrame == tvStart, "Next TV frame wraps after every frame");
        var sigStart = form.GameView.Options.Signal;
        for (int i = 0; i < DisplayChoices.Signals.Length; i++) form.RunHotkeyForTest(Hotkey.PreviousVideoSignal);
        Check(form.GameView.Options.Signal == sigStart, "Previous video signal wraps after every signal");
        int pal = NesCore.Palettes.ActiveId;
        form.RunHotkeyForTest(Hotkey.NextPalette);
        Check(NesCore.Palettes.ActiveId == DisplayChoices.NextPalette(pal, 1, NesCore.Palettes.HasCustom) && host.HudMessage!.StartsWith("NES palette: ", StringComparison.Ordinal), "Next NES palette selects the next one and names it");
        form.RunHotkeyForTest(Hotkey.PreviousPalette);
        Check(NesCore.Palettes.ActiveId == pal, "Previous NES palette goes back");

        // separators (NesEmu.MenuTidy): no menu or submenu starts or ends with one or has two in a row, for every system and none
        int scopes = 0;
        foreach (var sys in new NesCore.Systems.ConsoleSystem?[] { null }.Concat(Enum.GetValues<NesCore.Systems.ConsoleSystem>().Select(x => (NesCore.Systems.ConsoleSystem?)x)))
        {
            var problems = form.SeparatorProblems(sys);
            scopes++;
            Check(problems.Count == 0, $"the separators follow the rule with {(sys?.ToString() ?? "no game")}: " + string.Join("; ", problems.Take(8)));
        }
        if (fail == 0) Console.WriteLine($"selftest: menus: the separators follow the rule in every menu for {scopes} scopes (each system and no game)");

        if (fail == 0) Console.WriteLine($"selftest: menus: {StayingOpenLists.Length} lists stay open on a choice and close on an action, no old names, volume, mute and the cycle hotkeys, 0 failures");
        return fail > 0 ? 46 : 0;
    }

    /// <summary>The first menu item whose label (ampersands dropped) starts with <paramref name="text"/> (a label with a live part).</summary>
    static ToolStripMenuItem? FindMenuStartingWith(ToolStripItemCollection items, string text)
    {
        foreach (ToolStripItem it in items)
        {
            if (it is ToolStripMenuItem mi && (mi.Text ?? "").Replace("&", "", StringComparison.Ordinal).StartsWith(text, StringComparison.Ordinal)) return mi;
            if (it is ToolStripDropDownItem d && FindMenuStartingWith(d.DropDownItems, text) is { } found) return found;
        }
        return null;
    }
}
