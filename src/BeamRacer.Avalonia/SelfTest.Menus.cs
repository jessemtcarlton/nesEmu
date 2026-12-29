using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using NesCore.Display;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The menu audit's step 1 (docs/site/ux-audit.md) in the cross-platform app: the lists you try choices in stay open on a choice
// (MenuItem.StaysOpenOnClick) and their ticks follow at once, window items and ordinary menus close; no menu shows an old name
// (MenuNames); the volume and mute scale the samples the sound device gets; the cycle hotkeys go through every choice and wrap.
static partial class SelfTest
{
    /// <summary>The lists that stay open on a choice, by their labels without access keys.</summary>
    static readonly string[] StayingOpenLists =
        ["State slot", "Speed", "Run-ahead", "Sound", "Filter", "Video signal", "Aspect ratio", "Game Boy colours", "Layers", "TV frame", "On-screen display", "Autofire / autohold (TAS)"];

    static void MenuChecks(AppSession session, AppCommands commands, List<MenuNode> menus, CaptureAudio? capture, string rom)
    {
        var host = session.Host;
        var s = session.Settings;
        if (!commands.OpenGame(rom)) { Check(false, "menus: the NES test game opens"); return; }
        static string Plain(object? header) => MenuNames.Plain(header as string ?? "", '_');
        var roots = menus.Select(m => (MenuItem)MenuBuilder.Make(m, () => host.RunningSystem)).ToList();
        IEnumerable<MenuItem> Under(MenuItem m) => m.Items.OfType<MenuItem>().SelectMany(c => new[] { c }.Concat(Under(c)));
        var all = roots.SelectMany(r => new[] { r }.Concat(Under(r))).ToList();
        MenuItem? Item(string start) => all.FirstOrDefault(i => Plain(i.Header).StartsWith(start, StringComparison.Ordinal));
        MenuItem? Child(MenuItem? list, string start) => list?.Items.OfType<MenuItem>().FirstOrDefault(i => Plain(i.Header).StartsWith(start, StringComparison.Ordinal));
        void Click(MenuItem? item) { item?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(); }

        // every listed list stays open on its choices; a window item ("…") in one closes, as does an ordinary menu's item
        foreach (var name in StayingOpenLists)
        {
            var list = Item(name);
            var choices = list?.Items.OfType<MenuItem>().Where(i => i.Tag is MenuNode { IsChoice: true }).ToList() ?? [];
            Check(list?.Tag is MenuNode { StaysOpen: true } && choices.Count > 0 && choices.All(i => i.StaysOpenOnClick),
                $"menus: {name} stays open on its {choices.Count} choices");
        }
        // separators (NesEmu.MenuTidy): no menu or submenu starts or ends with one or has two in a row, for every system and none
        var sepProblems = new List<string>();
        var scopes = new NesCore.Systems.ConsoleSystem?[] { null }.Concat(Enum.GetValues<NesCore.Systems.ConsoleSystem>().Select(x => (NesCore.Systems.ConsoleSystem?)x)).ToList();
        foreach (var sys in scopes)
            foreach (var r in roots)
            {
                MenuBuilder.Refresh(r, sys); // as when the menus open for that system: items shown or hidden, lists made again, then the rule
                foreach (var m in new[] { r }.Concat(Under(r)).Where(m => m.IsVisible))
                    foreach (var p in MenuBuilder.SeparatorProblems(m)) sepProblems.Add($"{sys?.ToString() ?? "no game"}: {Plain(m.Header)}: {p}");
            }
        foreach (var r in roots) MenuBuilder.Refresh(r, host.RunningSystem);
        Check(sepProblems.Count == 0, $"menus: the separators follow the rule in every menu for {scopes.Count} scopes (each system and no game): " + string.Join("; ", sepProblems.Take(8)));
        var fps = Item("Show FPS");
        Check(fps != null && !fps.StaysOpenOnClick, "menus: View > Show FPS (an ordinary menu's item) closes the menu");
        var windowItems = all.Where(i => i.StaysOpenOnClick && Plain(i.Header).EndsWith('…')).Select(i => Plain(i.Header)).ToList();
        Check(windowItems.Count == 0, "menus: no window item (…) keeps a menu open: " + string.Join(", ", windowItems));
        var closes = (MenuItem)MenuBuilder.Make(new MenuNode { Text = "List", StaysOpen = true, Items = { new MenuNode { Text = "Choice", Click = () => { } }, new MenuNode { Text = "Action", Click = () => { }, ClosesMenu = true } } }, () => null);
        Check(closes.Items.OfType<MenuItem>().Select(i => i.StaysOpenOnClick).SequenceEqual([true, false]), "menus: an action marked to close closes a staying-open list");

        // a choice applies at once and its tick moves while the list stays open
        var filter = Item("Filter");
        Click(Child(filter, "Scanlines"));
        Check(s.Display.Filter == FilterMode.Scanlines && Child(filter, "Scanlines")?.IsChecked == true && Child(filter, "Nearest")?.IsChecked == false,
            "menus: View > Filter > Scanlines applies and its tick moves at once");
        Click(Child(filter, "Nearest"));
        Check(s.Display.Filter == FilterMode.Nearest && Child(filter, "Nearest")?.IsChecked == true && Child(filter, "Scanlines")?.IsChecked == false, "menus: a second filter, ticked at once");
        var slots = Item("State slot");
        Click(Child(slots, "Slot 3"));
        Check(session.Slot == 3 && Child(slots, "Slot 3")?.IsChecked == true && Child(slots, "Slot 0")?.IsChecked == false, "menus: File > State slot > Slot 3 ticks at once");
        Click(Child(slots, "Slot 0"));
        var layers = Item("Layers");
        Click(Child(layers, "sprites"));
        Check(Child(layers, "sprites") is { IsChecked: false, StaysOpenOnClick: true }, "menus: View > Layers > sprites: the list made again shows it off and stays open");
        Click(Child(layers, "sprites"));

        // one name per thing: no menu label shows an old name
        var old = all.Select(i => Plain(i.Header)).Where(t => MenuNames.OldNameIn(t) != null).Distinct().ToList();
        Check(old.Count == 0, "menus: no menu shows an old name: " + string.Join(", ", old));
        Check(Item("Open game…") != null && Item("Recent games") != null && Item("Aspect ratio") != null && Item(SlowdownMark.MenuText) != null && Item("Fast-forward") != null,
            "menus: the chosen names are in the menus");

        // volume and mute: the items set the level, the samples the device gets are scaled, mute gives silence
        var sound = Item("Sound");
        var volume = Child(sound, "Volume");
        Click(Child(volume, "50%"));
        Check(host.Volume == 50 && s.Volume == 50 && Plain(volume?.Header) == "Volume (50%)", $"menus: Sound > Volume > 50% sets the level and the label ({volume?.Header})");
        if (capture != null && host.NesActive)
        {
            float Tone(int level, bool muted)
            {
                commands.SetVolume(level, muted, false);
                lock (host.EmuLock)
                {
                    host.Nes.Apu.WriteRegister(0x4015, 0x01);
                    host.Nes.Apu.WriteRegister(0x4000, 0xBF);
                    host.Nes.Apu.WriteRegister(0x4002, 0xFD);
                    host.Nes.Apu.WriteRegister(0x4003, 0x08);
                }
                long settle = Interlocked.Read(ref host.FramesRun) + 10;
                var sw = Stopwatch.StartNew();
                while (Interlocked.Read(ref host.FramesRun) < settle && sw.Elapsed.TotalSeconds < 10) Thread.Sleep(5);
                capture.Reset();
                long end = Interlocked.Read(ref host.FramesRun) + 20;
                while (Interlocked.Read(ref host.FramesRun) < end && sw.Elapsed.TotalSeconds < 20) Thread.Sleep(5);
                return capture.Peak;
            }
            float full = Tone(100, false), half = Tone(50, false), muted = Tone(100, true);
            lock (host.EmuLock) host.Nes.Apu.WriteRegister(0x4015, 0x00);
            Check(full > 1e-3f && half / full is > 0.4f and < 0.6f && muted == 0, $"menus: the device's samples follow the volume (peak {full:0.0000} at 100%, {half:0.0000} at 50%, {muted:0.0000} muted)");
        }
        commands.SetVolume(100, false, false);
        commands.RunHotkey(Hotkey.VolumeDown);
        Check(host.Volume == 90 && host.HudMessage == "Volume 90%", "menus: the Volume down hotkey: one step quieter, named on screen (" + host.HudMessage + ")");
        commands.RunHotkey(Hotkey.Mute);
        Check(host.Muted && s.Muted && host.HudMessage == "Sound muted", "menus: the Mute hotkey mutes, named on screen");
        commands.RunHotkey(Hotkey.Mute);
        commands.RunHotkey(Hotkey.VolumeUp);
        Check(!host.Muted && host.Volume == 100, "menus: Mute again unmutes; Volume up stops at 100%");

        // the cycle hotkeys: every choice once, back to the first
        var start = s.Display.Filter;
        var seen = new List<FilterMode>();
        for (int i = 0; i < DisplayChoices.Filters.Length; i++) { commands.RunHotkey(Hotkey.NextFilter); seen.Add(s.Display.Filter); }
        Check(seen.Distinct().Count() == DisplayChoices.Filters.Length && seen[^1] == start && host.HudMessage == DisplayChoices.Message("Filter", DisplayChoices.FilterName(start)),
            "menus: Next filter goes through every filter and wraps: " + string.Join(", ", seen));
        commands.RunHotkey(Hotkey.PreviousFilter);
        Check(s.Display.Filter == DisplayChoices.Next(DisplayChoices.Filters, start, -1), "menus: Previous filter goes back one, wrapping");
        commands.RunHotkey(Hotkey.NextFilter);
        var sig = s.Display.Signal;
        for (int i = 0; i < DisplayChoices.Signals.Length; i++) commands.RunHotkey(Hotkey.NextVideoSignal);
        var tv = s.Display.TvFrame;
        for (int i = 0; i < DisplayChoices.TvFrames.Length; i++) commands.RunHotkey(Hotkey.PreviousTvFrame);
        Check(s.Display.Signal == sig && s.Display.TvFrame == tv, "menus: Next video signal and Previous TV frame wrap after every choice");
        int pal = NesCore.Palettes.ActiveId;
        commands.RunHotkey(Hotkey.NextPalette);
        Check(NesCore.Palettes.ActiveId == DisplayChoices.NextPalette(pal, 1, NesCore.Palettes.HasCustom) && s.PaletteId == NesCore.Palettes.ActiveId
              && host.HudMessage == DisplayChoices.Message("NES palette", NesCore.Palettes.Names[NesCore.Palettes.ActiveId]), "menus: Next NES palette selects and names the next one");
        commands.RunHotkey(Hotkey.PreviousPalette);
        Check(NesCore.Palettes.ActiveId == pal, "menus: Previous NES palette goes back");
    }
}
