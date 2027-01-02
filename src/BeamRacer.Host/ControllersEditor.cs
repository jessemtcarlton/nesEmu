using System.Globalization;
using NesCore;
using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// The Controllers dialog's model, shared by both desktop apps (the Windows app's ControllersForm, the cross-platform app's
/// ControllersWindow): a copy of the bindings and of the NES's input setup that OK hands back, the texts of every binding, the
/// diagram and the live views, swapping players, giving a player the device just pressed, and storing a captured binding. The
/// apps keep the controls and the capture's timing (a <see cref="CaptureTracker"/> fed with their key state and these pad masks).
/// </summary>
public sealed class ControllersEditor
{
    /// <summary>The consoles the Buttons tab can show, each family of consoles with its own bindings.</summary>
    public static readonly (ConsoleSystem System, string Name)[] Consoles =
        [(ConsoleSystem.Nes, "NES and Game Boy"), (ConsoleSystem.SuperNes, "Super NES"), (ConsoleSystem.GameBoyAdvance, "Game Boy Advance"),
         (ConsoleSystem.MasterSystem, "Master System (NES buttons)"), (ConsoleSystem.GameGear, "Game Gear (NES buttons)"),
         (ConsoleSystem.MegaDrive, "Mega Drive / Genesis"),
         (ConsoleSystem.VirtualBoy, "Virtual Boy"), (ConsoleSystem.PokemonMini, "Pokémon Mini (NES buttons)"),
         (ConsoleSystem.GameAndWatch, "Game & Watch (NES buttons)"),
         (ConsoleSystem.PcEngine, "PC Engine / TurboGrafx-16"), (ConsoleSystem.PlayStation, "PlayStation"), (ConsoleSystem.Saturn, "Saturn"),
         (JissenMahjong.SetupId, "Jissen Mahjong controller (Famicom)")];

    /// <summary>The Hotkeys tab's choices for the shoulder buttons on consoles without them (<see cref="ShoulderRole"/> order).</summary>
    public static readonly string[] RoleNames = ["Nothing", "Rewind (LB / LT) / fast-forward (RB / RT)", "Load state (LB / LT) / save state (RB / RT)"];

    /// <summary>The most rows one console shows (the PlayStation: 17 buttons and the sticks' 8 directions; the Jissen Mahjong
    /// controller has 21).</summary>
    public const int ShownRows = 25;

    /// <summary>The widths of the two reset buttons and their texts (the selftests measure both states of each text).</summary>
    public const int ResetKeyboardWidth = 220, ResetComputerKeyboardWidth = 240;
    public static string ResetKeyboardText(int k) => k > 0 ? $"Reset keyboard {k}" : "Reset keyboard: none";
    public const string ResetComputerKeyboardText = "Reset computer keyboard";

    /// <summary>The bindings being edited (a copy: OK keeps it).</summary>
    public InputMap Map { get; }

    /// <summary>The NES's devices being edited.</summary>
    public InputConfig Config;

    /// <summary>Plug in the devices a game is known to want.</summary>
    public bool AutoDevices;

    public ControllersEditor(InputMap map, InputConfig config, bool autoDevices)
    {
        ArgumentNullException.ThrowIfNull(map);
        Map = map.Clone();
        Config = config;
        AutoDevices = autoDevices;
    }

    /// <summary>The index in <see cref="Consoles"/> to show first for the running system.</summary>
    public static int ConsoleIndexFor(ConsoleSystem running) =>
        Math.Max(0, Array.FindIndex(Consoles, c => c.System == (RomFiles.IsGameBoy(running) ? ConsoleSystem.Nes : running == ConsoleSystem.Sg1000 ? ConsoleSystem.MasterSystem : running)));

    /// <summary>The action shown in row <paramref name="row"/> for <paramref name="console"/> (-1: not used).</summary>
    public static int RowAction(ConsoleSystem console, int row) { var r = InputMap.RowsFor(console); return row < r.Count ? (int)r[row] : -1; }

    /// <summary>The table and slot a Buttons tab cell edits: columns 0-1 the player's keyboard profile, 2-3 the player's controller.</summary>
    public BindTarget ButtonTarget(int player, int action, int col) =>
        col < 2 ? new BindTarget(Math.Max(0, Map.Player[player].Keyboard - 1), action, col) : new BindTarget(BindTarget.Pad1 + player, action, col - 2);

    /// <summary>Each controller's held elements (a mask per <see cref="IPadBackend.Connected"/> device), polled now.</summary>
    public ulong[] PadMasks(IPadBackend pads, out PadDevice[] devs)
    {
        ArgumentNullException.ThrowIfNull(pads);
        pads.Poll();
        devs = pads.Connected;
        var m = new ulong[devs.Length];
        for (int i = 0; i < m.Length; i++) m[i] = devs[i].Connected ? devs[i].State.Active(Map.StickThreshold) : 0;
        return m;
    }

    /// <summary>Which devices drive each player now.</summary>
    public int[][] Assign(PadDevice[] devs) => PadAssigner.Assign(devs.Select(d => d.Info).ToList(), Map);

    /// <summary>Which players have a controller (hotkey clashes depend on it).</summary>
    public bool[] PadPlayers(PadDevice[] devs) => InputConflicts.PadPlayers(Map, devs.Select(d => d.Info).ToList());

    /// <summary>"2 conflicts: ...; ..." (empty when none).</summary>
    public string ConflictText(PadDevice[] devs)
    {
        var c = InputConflicts.All(Map, padPlayers: PadPlayers(devs));
        return c.Count == 0 ? "" : $"{c.Count} conflict{(c.Count > 1 ? "s" : "")}: " + string.Join("; ", c.Take(4)) + (c.Count > 4 ? "; …" : "");
    }

    /// <summary>A choice of controller for a player: its id (empty = none, <see cref="InputMap.AnyController"/>), name and text.</summary>
    public sealed record DevItem(string Id, string Name, string Text) { public override string ToString() => Text; }

    /// <summary>The choices for player <paramref name="p"/>'s controller and which is chosen.</summary>
    public List<DevItem> ControllerChoices(int p, PadDevice[] devs, out int selected)
    {
        ArgumentNullException.ThrowIfNull(devs);
        var l = new List<DevItem> { new("", "", "None"), new(InputMap.AnyController, "", "Any unassigned controller") };
        foreach (var d in devs) l.Add(new DevItem(d.Id, d.Name, d.Name));
        var pl = Map.Player[p];
        if (pl.Controller.Length > 0 && pl.Controller != InputMap.AnyController && !devs.Any(d => string.Equals(d.Id, pl.Controller, StringComparison.OrdinalIgnoreCase)))
            l.Add(new DevItem(pl.Controller, pl.ControllerName, (pl.ControllerName.Length > 0 ? pl.ControllerName : "Controller") + " (disconnected)"));
        selected = l.FindIndex(it => string.Equals(it.Id, pl.Controller, StringComparison.OrdinalIgnoreCase));
        return l;
    }

    /// <summary>Gives player <paramref name="p"/> a controller choice.</summary>
    public void SetController(int p, DevItem it)
    {
        ArgumentNullException.ThrowIfNull(it);
        Map.Player[p].Controller = it.Id;
        Map.Player[p].ControllerName = it.Name;
    }

    /// <summary>Swaps two players' devices and controller bindings ("any" players swap the controllers they have now); the status text.</summary>
    public string SwapPlayers(PadDevice[] devs, int a, int b)
    {
        if (a == b) return "";
        var assign = Assign(devs);
        foreach (int p in new[] { a, b })
            if (Map.Player[p].Controller == InputMap.AnyController && assign[p].Length == 1)
            {
                var d = devs[assign[p][0]];
                Map.Player[p].Controller = d.Id; Map.Player[p].ControllerName = d.Name;
            }
        (Map.Player[a], Map.Player[b]) = (Map.Player[b], Map.Player[a]);
        return $"Players {a + 1} and {b + 1} swapped.";
    }

    /// <summary>"Press a button..." finished: the device pressed now drives player <paramref name="p"/>; the status text.</summary>
    public string AssignDetected(int p, CaptureTracker cap, PadDevice[] capDevs)
    {
        ArgumentNullException.ThrowIfNull(cap);
        ArgumentNullException.ThrowIfNull(capDevs);
        var pl = Map.Player[p];
        if (cap.PadIndex >= 0 && cap.PadIndex < capDevs.Length)
        {
            var d = capDevs[cap.PadIndex];
            for (int o = 0; o < InputMap.Players; o++)
                if (o != p && string.Equals(Map.Player[o].Controller, d.Id, StringComparison.OrdinalIgnoreCase)) Map.Player[o].Controller = InputMap.AnyController;
            pl.Controller = d.Id;
            pl.ControllerName = d.Name;
            return $"Player {p + 1} now uses {d.Name}.";
        }
        if (cap.Bind.IsKey)
        {
            bool In(int k) { var t = Map.Keyboard[k]; for (int r = 0; r < InputMap.Buttons; r++) for (int s = 0; s < 2; s++) if (t[r, s].IsKey && t[r, s].Code == cap.Bind.Code) return true; return false; }
            pl.Keyboard = In(1) && !In(0) ? 2 : 1;
            return $"Player {p + 1} now uses keyboard profile {pl.Keyboard}.";
        }
        return "";
    }

    /// <summary>Stores a finished capture at <paramref name="t"/> (cleared, or the binding, out of the other slot); the status text
    /// and whether the binding is also used elsewhere (the status is then a warning).</summary>
    public string Store(CaptureTracker cap, BindTarget t, PadDevice[] capDevs, out bool warn)
    {
        ArgumentNullException.ThrowIfNull(cap);
        ArgumentNullException.ThrowIfNull(capDevs);
        warn = false;
        var table = InputConflicts.Table(Map, t.Table);
        var st = cap.Result;
        if (st == CaptureTracker.State.Cleared) { table[t.Row, t.Slot] = default; return t.Describe() + ": cleared."; }
        if (st != CaptureTracker.State.Done) return "Cancelled.";
        table[t.Row, t.Slot] = cap.Bind;
        if (table[t.Row, 1 - t.Slot] == cap.Bind) table[t.Row, 1 - t.Slot] = default;
        var uses = InputConflicts.UsesOf(Map, t, cap.Bind, PadPlayers(capDevs));
        var family = cap.PadIndex >= 0 && cap.PadIndex < capDevs.Length ? capDevs[cap.PadIndex].Family : PadLabels.Default;
        warn = uses.Count > 0;
        return t.Describe() + " = " + PadLabels.Display(cap.Bind, family) + (uses.Count > 0 ? "   (also used by: " + string.Join(", ", uses) + ")" : "");
    }

    /// <summary>A capture started from the diagram: a key goes to the player's keyboard profile, a controller button to the player's
    /// controller (first column); Delete clears both. Null when it is handled here (cleared or cancelled: <paramref name="status"/>).</summary>
    public BindTarget? DiagramTarget(CaptureTracker cap, int player, ConsoleSystem console, int row, out string status)
    {
        ArgumentNullException.ThrowIfNull(cap);
        status = "";
        int action = RowAction(console, row);
        if (action < 0) return null;
        if (cap.Result == CaptureTracker.State.Cleared)
        {
            int k = Map.Player[player].Keyboard;
            if (k > 0) InputConflicts.Table(Map, k - 1)[action, 0] = default;
            InputConflicts.Table(Map, BindTarget.Pad1 + player)[action, 0] = default;
            status = $"Player {player + 1} {InputMap.ButtonLabel((NesButton)action, console)}: first key and controller button cleared.";
            return null;
        }
        if (cap.Result != CaptureTracker.State.Done) { status = "Cancelled."; return null; }
        return ButtonTarget(player, action, cap.Bind.IsKey ? 0 : 2);
    }

    /// <summary>Button names for a player's controller column: the controller driving it, else the one it is set to.</summary>
    public PadFamily PlayerFamily(int p, PadDevice[] devs)
    {
        ArgumentNullException.ThrowIfNull(devs);
        var assign = Assign(devs);
        if (assign[p].Length > 0) return PadLabels.Common(assign[p].Select(i => devs[i].Family));
        string type = PadAssigner.TypeOfId(Map.Player[p].Controller);
        if (type == "xinput") return PadFamily.Xbox;
        if (type.Length == 13 && int.TryParse(type.AsSpan(4, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int vid) &&
            int.TryParse(type.AsSpan(9, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int pid)) return PadFamilies.Of(vid, pid);
        return PadLabels.Default;
    }

    /// <summary>The Buttons tab's column heads for player <paramref name="p"/>.</summary>
    public string ColumnHead(int p, int col)
    {
        var pl = Map.Player[p];
        return col switch { 0 => pl.Keyboard > 0 ? "Keyboard " + pl.Keyboard : "Keyboard (none)", 2 => pl.Controller.Length > 0 ? "Controller" : "Controller (none)", _ => "" };
    }

    /// <summary>The line above the bindings (short) and its tooltip (whole).</summary>
    public (string Text, string Tip) KeyboardInfo(int p)
    {
        var pl = Map.Player[p];
        int k = pl.Keyboard;
        return ((k > 0 ? $"Keyboard profile {k} (shared)" : "No keyboard") + (pl.Controller.Length > 0 ? "" : "; no controller"),
                (k > 0 ? $"Keyboard profile {k}: shared by every player that uses it" : "This player uses no keyboard: choose a profile on the Players tab") +
                (pl.Controller.Length > 0 ? "" : "; no controller") + ".");
    }

    /// <summary>A Buttons tab cell's text ("(none)" when empty) and whether it is empty.</summary>
    public string BindingText(int p, int action, int col, PadFamily family, out bool none)
    {
        int k = Map.Player[p].Keyboard;
        bool kbCol = col < 2;
        var t = ButtonTarget(p, action, col);
        var bind = kbCol && k == 0 ? default : InputConflicts.Table(Map, t.Table)[t.Row, t.Slot];
        none = bind.IsNone;
        return bind.IsNone ? "(none)" : kbCol ? bind.Display : PadLabels.Display(bind, family);
    }

    /// <summary>A hotkey cell's text and whether it is empty.</summary>
    public string HotkeyText(int h, int slot, out bool none)
    {
        var b = Map.Hotkeys[h, slot];
        none = b.IsNone;
        return b.IsNone ? "(none)" : b.Display;
    }

    /// <summary>The console's buttons in the table's order, named as on its pad.</summary>
    public static string[] DiagramNames(ConsoleSystem console)
    {
        var rows = InputMap.RowsFor(console);
        var n = new string[rows.Count];
        for (int i = 0; i < n.Length; i++) n[i] = InputMap.ButtonLabel(rows[i], console);
        return n;
    }

    /// <summary>The diagram's box texts (the first key and controller button) and hover texts (all of them) for player <paramref name="p"/>.</summary>
    public (string[] Short, string[] Full) DiagramTexts(int p, ConsoleSystem console, PadFamily family)
    {
        var rows = InputMap.RowsFor(console);
        int k = Map.Player[p].Keyboard;
        var shortText = new string[rows.Count];
        var full = new string[rows.Count];
        var pad = InputConflicts.Table(Map, BindTarget.Pad1 + p);
        var kb = k > 0 ? InputConflicts.Table(Map, k - 1) : null;
        for (int i = 0; i < rows.Count; i++)
        {
            int a = (int)rows[i];
            string Pad(Bind b) => b.IsNone ? "" : PadLabels.Display(b, family) is var d && d.StartsWith("Pad ", StringComparison.Ordinal) ? d[4..] : PadLabels.Display(b, family);
            string Both(string x, string y) => x.Length == 0 ? y : y.Length == 0 ? x : x + ", " + y;
            string keys = kb == null ? "" : Both(kb[a, 0].IsNone ? "" : kb[a, 0].Display, kb[a, 1].IsNone ? "" : kb[a, 1].Display);
            string pads = Both(Pad(pad[a, 0]), Pad(pad[a, 1]));
            string first = kb == null || kb[a, 0].IsNone ? kb == null ? "" : kb[a, 1].IsNone ? "" : kb[a, 1].Display : kb[a, 0].Display;
            string firstPad = !pad[a, 0].IsNone ? Pad(pad[a, 0]) : Pad(pad[a, 1]);
            shortText[i] = first.Length == 0 && firstPad.Length == 0 ? "(none)" : first.Length == 0 ? firstPad : firstPad.Length == 0 ? first : first + "  \u00B7  " + firstPad;
            full[i] = (k > 0 ? $"keyboard {k}: " + (keys.Length > 0 ? keys : "none") : "no keyboard") + "; controller: " + (pads.Length > 0 ? pads : "none") +
                      ". Click to change: press a key or a controller button.";
        }
        return (shortText, full);
    }

    /// <summary>Held actions (bit = <see cref="NesButton"/>) as the diagram's bits (bit = row).</summary>
    public static uint DiagramHeld(ConsoleSystem console, long actions)
    {
        var rows = InputMap.RowsFor(console);
        uint m = 0;
        for (int i = 0; i < rows.Count; i++) if ((actions >> (int)rows[i] & 1) != 0) m |= 1u << i;
        return m;
    }

    /// <summary>A controller's held elements named as on it ("A, Up").</summary>
    public static string Pressed(ulong m, PadFamily family)
    {
        if (m == 0) return "";
        var l = new List<string>();
        for (int e = 0; e < PadElem.Count; e++) if ((m >> e & 1) != 0) l.Add(PadLabels.Name(e, family));
        return string.Join(", ", l);
    }

    /// <summary>The players tab's live rows: the devices list ("Keyboard", "Mouse buttons", each controller) with whom each drives
    /// and what is held on it, and each player's "Now driven by" text and whether it is lit.</summary>
    public (List<(string Device, string Drives, string Pressed, PadDevice? Pad)> Devices, (string Text, bool Lit)[] Players)
        Live(PadDevice[] devs, ulong[] masks, KeyReader? keys)
    {
        ArgumentNullException.ThrowIfNull(devs);
        ArgumentNullException.ThrowIfNull(masks);
        var assign = Assign(devs);
        var down = new List<string>();
        var mouse = new List<string>();
        if (keys != null)
        {
            for (int vk = 8; vk < 256; vk++) if (!Vk.IsMouse(vk) && vk is not (0x10 or 0x11 or 0x12) && keys.Down(vk)) down.Add(Vk.Name(vk));
            foreach (int vk in new[] { 1, 2, 4, 5, 6 }) if (keys.Down(vk)) mouse.Add(Vk.Name(vk));
        }
        var rows = new List<(string, string, string, PadDevice?)>
        {
            ("Keyboard", string.Join(", ", Enumerable.Range(0, 4).Where(p => Map.Player[p].Keyboard > 0).Select(p => "P" + (p + 1) + " (kb " + Map.Player[p].Keyboard + ")")), string.Join(" ", down), null),
            ("Mouse buttons", "", string.Join(", ", mouse), null),
        };
        for (int i = 0; i < devs.Length; i++)
        {
            int idx = i;
            string drives = string.Join(", ", Enumerable.Range(0, InputMap.Players).Where(p => assign[p].Contains(idx)).Select(p => "Player " + (p + 1)));
            rows.Add((devs[i].Name, drives.Length == 0 ? "nobody" : drives, i < masks.Length ? Pressed(masks[i], devs[i].Family) : "", devs[i]));
        }
        if (devs.Length == 0) rows.Add(("(no controllers connected)", "", "", null));
        var players = new (string, bool)[InputMap.Players];
        for (int p = 0; p < InputMap.Players; p++)
        {
            var parts = new List<string>();
            var pl = Map.Player[p];
            if (pl.Keyboard > 0) parts.Add("Keyboard " + pl.Keyboard);
            bool lit = false;
            foreach (int i in assign[p]) { parts.Add(devs[i].Name); lit |= i < masks.Length && masks[i] != 0; }
            if (pl.Controller.Length > 0 && pl.Controller != InputMap.AnyController && !devs.Any(d => string.Equals(d.Id, pl.Controller, StringComparison.OrdinalIgnoreCase)) && assign[p].Length == 0)
                parts.Add((pl.ControllerName.Length > 0 ? pl.ControllerName : "controller") + " (disconnected)");
            players[p] = (parts.Count == 0 ? "nothing" : string.Join(" + ", parts), lit);
        }
        return (rows, players);
    }

    /// <summary>Resets player <paramref name="p"/>'s keyboard profile (players who share it change too); the status text.</summary>
    public string ResetKeyboard(int p)
    {
        int k = Map.Player[p].Keyboard;
        if (k == 0) return "";
        InputMap.DefaultKeyboard(k - 1, Map.Keyboard[k - 1]);
        return "Keyboard " + k + " reset to its defaults.";
    }

    /// <summary>Resets player <paramref name="p"/>'s controller buttons; the status text.</summary>
    public string ResetPad(int p)
    {
        InputMap.DefaultPad(Map.Player[p].Pad);
        return "Player " + (p + 1) + " controller buttons reset to the defaults.";
    }

    /// <summary>Resets every hotkey; the status text.</summary>
    public string ResetHotkeys()
    {
        InputMap.DefaultHotkeys(Map.Hotkeys);
        return "Hotkeys reset to the defaults.";
    }

    /// <summary>The stick dead zone in percent (5-95) and back.</summary>
    public int DeadZonePercent { get => Math.Clamp((int)Math.Round(Map.StickThreshold / 327.67), 5, 95); set => Map.StickThreshold = (int)Math.Round(value * 327.67); }
}
