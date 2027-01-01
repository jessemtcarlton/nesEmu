// Controller mapping model for the Android app: bindings, profiles, hotkeys, player assignment and serialization.
// Plain C# on purpose (no Android types): it is also compiled into tools/NesTest (androidinputtest).
// GamepadInput.cs turns Android KeyEvent / MotionEvent into calls on InputRouter and publishes its output.
using NesCore;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>Android key codes / axis ids used by the defaults and the names (values of android.view.KeyEvent / MotionEvent).</summary>
public static class AKey
{
    public const int Back = 4, DpadUp = 19, DpadDown = 20, DpadLeft = 21, DpadRight = 22, DpadCenter = 23,
        A = 29, C = 31, D = 32, E = 33, I = 37, J = 38, K = 39, L = 40, Q = 45, S = 47, V = 50, W = 51, X = 52, Z = 54, ShiftLeft = 59, ShiftRight = 60, Space = 62, Enter = 66, Menu = 82,
        ButtonA = 96, ButtonB = 97, ButtonC = 98, ButtonX = 99, ButtonY = 100, ButtonZ = 101, L1 = 102, R1 = 103, L2 = 104, R2 = 105,
        ThumbL = 106, ThumbR = 107, Start = 108, Select = 109, Mode = 110, Escape = 111, MediaPlayPause = 85, NumpadEnter = 160;

    public const int AxisX = 0, AxisY = 1, AxisZ = 11, AxisRx = 12, AxisRy = 13, AxisRz = 14, HatX = 15, HatY = 16,
        LTrigger = 17, RTrigger = 18, Gas = 22, Brake = 23;

    /// <summary>The axes read from a joystick motion event.</summary>
    public static readonly int[] Axes = { AxisX, AxisY, AxisZ, AxisRx, AxisRy, AxisRz, HatX, HatY, LTrigger, RTrigger, Gas, Brake };

    /// <summary>Android mouse button state bits (MotionEvent.BUTTON_*).</summary>
    public const int MousePrimary = 1, MouseSecondary = 2, MouseTertiary = 4, MouseBack = 8, MouseForward = 16;
}

public enum RefKind : byte { None, Key, Axis, Mouse }

/// <summary>One physical input: a key / pad button (Android key code), an axis direction, or a mouse button.</summary>
public readonly record struct InputRef(RefKind Kind, int Code, int Dir = 0)
{
    public static InputRef Key(int code) => new(RefKind.Key, code);
    public static InputRef Axis(int axis, int dir) => new(RefKind.Axis, axis, dir < 0 ? -1 : 1);
    public static InputRef Mouse(int button) => new(RefKind.Mouse, button);

    public override string ToString() => Kind switch
    {
        RefKind.Key => "k" + Code,
        RefKind.Axis => "a" + Code + (Dir < 0 ? "-" : "+"),
        RefKind.Mouse => "m" + Code,
        _ => "",
    };

    public static bool TryParse(string s, out InputRef r)
    {
        r = default;
        s = s.Trim();
        if (s.Length < 2) return false;
        char k = s[0];
        if (k == 'a')
        {
            char d = s[^1];
            if ((d != '+' && d != '-') || !int.TryParse(s.AsSpan(1, s.Length - 2), out int ax) || ax < 0) return false;
            r = Axis(ax, d == '-' ? -1 : 1);
            return true;
        }
        if (!int.TryParse(s.AsSpan(1), out int c) || c <= 0) return false;
        if (k == 'k') { r = Key(c); return true; }
        if (k == 'm') { r = Mouse(c); return true; }
        return false;
    }
}

/// <summary>A binding: one input, or a combo of up to 3 inputs that must all be held (hotkeys, e.g. Select + R1).</summary>
public sealed class Binding : IEquatable<Binding>
{
    public const int MaxParts = 3;
    public readonly InputRef[] Parts;

    public Binding(params InputRef[] parts) => Parts = parts.Where(p => p.Kind != RefKind.None).Distinct().Take(MaxParts).ToArray();
    public bool IsCombo => Parts.Length > 1;
    public bool Contains(InputRef r) => Array.IndexOf(Parts, r) >= 0;
    public bool HeldIn(HashSet<InputRef> held) { foreach (var p in Parts) if (!held.Contains(p)) return false; return Parts.Length > 0; }

    public override string ToString() => string.Join("+", Parts);

    public static Binding? Parse(string s) => BindingTable.ParseOne(s);

    public bool Equals(Binding? o) => o != null && o.Parts.Length == Parts.Length && Parts.All(o.Contains);
    public override bool Equals(object? o) => Equals(o as Binding);
    public override int GetHashCode() { int h = Parts.Length; foreach (var p in Parts) h ^= p.GetHashCode(); return h; }
}

/// <summary>Buttons a player profile binds, for every console (<see cref="InputSettings.RowsFor"/> says which a console reads: the
/// NES and the Game Boy the first ten, the Super NES its own face buttons and L / R, the Game Boy Advance A / B and L / R, the Virtual
/// Boy the D-pad as its left d-pad, its right d-pad, the Super NES's A / B, L / R). Saved by id, so the order may change; append new
/// ones at the end.</summary>
public enum GameAction
{
    Up, Down, Left, Right, A, B, Select, Start, TurboA, TurboB, SnesA, SnesB, SnesX, SnesY, L, R, VbRightUp, VbRightDown, VbRightLeft, VbRightRight, PmShake,
    /// <summary>The Jissen Mahjong controller's tiles A-N and its calls (its Select and Start are <see cref="Select"/> and
    /// <see cref="Start"/>); <see cref="JissenMahjong.SetupId"/> lists them.</summary>
    MjA, MjB, MjC, MjD, MjE, MjF, MjG, MjH, MjI, MjJ, MjK, MjL, MjM, MjN, MjKan, MjPon, MjChii, MjRiichi, MjRon,
    /// <summary>The PlayStation pad's shoulders, stick clicks, Analog button and stick directions (its face buttons are the Super
    /// NES buttons by position: Cross on <see cref="SnesB"/>, Circle on <see cref="SnesA"/>, Square on <see cref="SnesY"/>,
    /// Triangle on <see cref="SnesX"/>); a stick bound to a stick direction moves the PlayStation's stick as far as it is moved.</summary>
    PsL1, PsR1, PsL2, PsR2, PsL3, PsR3, PsAnalog,
    PsLStickUp, PsLStickDown, PsLStickLeft, PsLStickRight, PsRStickUp, PsRStickDown, PsRStickLeft, PsRStickRight,
}

/// <summary>Global hotkeys (from any controller / keyboard).</summary>
public enum HotkeyAction
{
    Menu, FastForward, FastForwardToggle, Rewind, Pause, SaveState, LoadState, NextSlot, PrevSlot, Screenshot, Reset, VsCoin, Microphone, RecordVideo,
    // the master volume and the cycle hotkeys, as on the desktop (unbound by default)
    VolumeUp, VolumeDown, Mute, NextFilter, PreviousFilter, NextVideoSignal, PreviousVideoSignal, NextPalette, PreviousPalette, NextTvFrame, PreviousTvFrame,
}

/// <summary>For each action, its bindings (up to <see cref="MaxPerAction"/>).</summary>
public sealed class BindingTable
{
    public const int MaxPerAction = 4;
    public readonly string[] Ids;
    public readonly List<Binding>[] Lists;

    public BindingTable(string[] ids)
    {
        Ids = ids;
        Lists = new List<Binding>[ids.Length];
        for (int i = 0; i < ids.Length; i++) Lists[i] = new List<Binding>();
    }

    public int Count => Ids.Length;
    public List<Binding> this[int action] => Lists[action];
    public bool IsEmpty => Lists.All(l => l.Count == 0);

    public BindingTable Clone()
    {
        var t = new BindingTable(Ids);
        for (int i = 0; i < Count; i++) t.Lists[i].AddRange(Lists[i]);
        return t;
    }

    public void CopyFrom(BindingTable o) { for (int i = 0; i < Count; i++) { Lists[i].Clear(); Lists[i].AddRange(o.Lists[i]); } }

    /// <summary>Puts a binding into slot <paramref name="slot"/> of an action (appends when slot is past the end).
    /// <paramref name="exclusive"/>: the same binding is removed from the other actions (game buttons: one input = one button).</summary>
    public void Set(int action, int slot, Binding b, bool exclusive)
    {
        if (exclusive) // one input = one button of a console (the NES's turbo A and the Super NES's X may share one)
            for (int i = 0; i < Count; i++) if (i != action && InputSettings.SameConsole(i, action)) Lists[i].RemoveAll(x => x.Equals(b));
        var l = Lists[action];
        int dup = l.FindIndex(x => x.Equals(b));
        if (dup >= 0) { if (slot >= l.Count || dup == slot) return; l.RemoveAt(dup); if (dup < slot) slot--; }
        if (slot < l.Count) l[slot] = b;
        else if (l.Count < MaxPerAction) l.Add(b);
        else l[^1] = b;
    }

    public void RemoveAt(int action, int slot) { if (slot >= 0 && slot < Lists[action].Count) Lists[action].RemoveAt(slot); }
    public void Clear(int action) => Lists[action].Clear();

    /// <summary>"up=k19,a16-;down=..." (every action, empty list = cleared).</summary>
    public string Serialize() => string.Join(";", Ids.Select((id, i) => id + "=" + string.Join(",", Lists[i])));

    /// <summary>Reads a serialized table over <paramref name="defaults"/>: actions missing from the text keep their default
    /// (actions added by a later version), unknown ids and unreadable bindings are skipped.</summary>
    public static BindingTable Parse(string? text, BindingTable defaults)
    {
        var t = defaults.Clone();
        if (string.IsNullOrEmpty(text)) return t;
        foreach (var entry in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = entry.IndexOf('=');
            if (eq <= 0) continue;
            int i = Array.IndexOf(t.Ids, entry[..eq].Trim());
            if (i < 0) continue;
            t.Lists[i].Clear();
            foreach (var bs in entry[(eq + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var b = ParseBinding(bs);
                if (b != null && t.Lists[i].Count < MaxPerAction && !t.Lists[i].Contains(b)) t.Lists[i].Add(b);
            }
        }
        return t;
    }

    /// <summary>Parses "k109+k103" / "a1++k103" (an axis part keeps its sign; '+' after a sign is the separator).</summary>
    static Binding? ParseBinding(string s)
    {
        var parts = new List<InputRef>();
        int i = 0;
        while (i < s.Length)
        {
            int j = i + 1;
            if (s[i] == 'a')
            {
                while (j < s.Length && char.IsDigit(s[j])) j++;
                if (j < s.Length) j++; // the sign
            }
            else while (j < s.Length && s[j] != '+') j++;
            if (!InputRef.TryParse(s[i..j], out var r)) return null;
            parts.Add(r);
            i = j;
            if (i < s.Length && s[i] == '+') i++;
        }
        return parts.Count == 0 ? null : new Binding(parts.ToArray());
    }

    public static Binding? ParseOne(string s) => ParseBinding(s);
}

/// <summary>Which devices drive a player. Pad: a remembered controller (auto-claimed, or Locked = chosen by the user).
/// Keyboard: a specific keyboard / mouse (null = any keyboard).</summary>
public sealed class PlayerSlot
{
    public string? PadDesc, PadName;
    public bool Locked;
    public string? KbDesc, KbName;
    public PlayerSlot Clone() => (PlayerSlot)MemberwiseClone();
}

/// <summary>Minimal key/value store (SharedPreferences on Android, a dictionary in the tests).</summary>
public interface IInputStore
{
    bool Contains(string key);
    string? GetString(string key);
    int GetInt(string key, int def);
    /// <summary>null removes the key.</summary>
    void PutString(string key, string? value);
    void Commit();
}

public sealed class InputSettings
{
    /// <summary>Players 1-8 (5-8 for the multitaps; settings saved for four load with the others at their defaults).</summary>
    public const int Players = 8;
    public const int Version = 2;

    public static readonly string[] ActionIds = { "up", "down", "left", "right", "a", "b", "select", "start", "turboa", "turbob", "snesa", "snesb", "snesx", "snesy", "l", "r",
        "vbrup", "vbrdown", "vbrleft", "vbrright", "pmshake",
        "mja", "mjb", "mjc", "mjd", "mje", "mjf", "mjg", "mjh", "mji", "mjj", "mjk", "mjl", "mjm", "mjn", "mjkan", "mjpon", "mjchii", "mjriichi", "mjron",
        "psl1", "psr1", "psl2", "psr2", "psl3", "psr3", "psanalog", "pslup", "psldown", "pslleft", "pslright", "psrup", "psrdown", "psrleft", "psrright" };
    public static readonly string[] ActionNames = { "Up", "Down", "Left", "Right", "A", "B", "Select", "Start", "Turbo A", "Turbo B", "Super NES A", "Super NES B", "Super NES X", "Super NES Y", "L", "R",
        "Right d-pad Up", "Right d-pad Down", "Right d-pad Left", "Right d-pad Right", "Shake (Pokémon Mini)",
        "Mahjong A", "Mahjong B", "Mahjong C", "Mahjong D", "Mahjong E", "Mahjong F", "Mahjong G", "Mahjong H", "Mahjong I", "Mahjong J",
        "Mahjong K", "Mahjong L", "Mahjong M", "Mahjong N", "Mahjong Kan", "Mahjong Pon", "Mahjong Chii", "Mahjong Riichi", "Mahjong Ron",
        "PlayStation L1", "PlayStation R1", "PlayStation L2", "PlayStation R2", "PlayStation L3", "PlayStation R3", "PlayStation Analog",
        "Left stick Up", "Left stick Down", "Left stick Left", "Left stick Right", "Right stick Up", "Right stick Down", "Right stick Left", "Right stick Right" };

    static readonly GameAction[] NesRows = [GameAction.Up, GameAction.Down, GameAction.Left, GameAction.Right, GameAction.A, GameAction.B, GameAction.Select, GameAction.Start, GameAction.TurboA, GameAction.TurboB];
    static readonly GameAction[] SnesRows = [GameAction.Up, GameAction.Down, GameAction.Left, GameAction.Right, GameAction.SnesA, GameAction.SnesB, GameAction.SnesX, GameAction.SnesY, GameAction.L, GameAction.R, GameAction.Select, GameAction.Start];
    // the Mega Drive reads the Super NES buttons: its A / B / C on the Super NES's Y / B / A (the bottom row of a modern pad),
    // X / Y / Z on L / X / R, Mode on Select
    static readonly GameAction[] MdRows = [GameAction.Up, GameAction.Down, GameAction.Left, GameAction.Right, GameAction.SnesY, GameAction.SnesB, GameAction.SnesA, GameAction.L, GameAction.SnesX, GameAction.R, GameAction.Start, GameAction.Select];
    // the PC Engine reads the NES buttons (I on A, II on B, Run on Start, the turbo switches on the turbo buttons) and, for
    // six-button pads, III / IV on the Super NES's Y / X and V / VI on L / R
    // the PC Engine on the Super NES rows (as the Mega Drive): no turbo rows, whose defaults are the Super NES X / Y buttons
    static readonly GameAction[] PceRows = [GameAction.Up, GameAction.Down, GameAction.Left, GameAction.Right, GameAction.SnesA, GameAction.SnesB, GameAction.Select, GameAction.Start, GameAction.SnesY, GameAction.SnesX, GameAction.L, GameAction.R];
    static readonly GameAction[] GbaRows = [GameAction.Up, GameAction.Down, GameAction.Left, GameAction.Right, GameAction.A, GameAction.B, GameAction.L, GameAction.R, GameAction.Select, GameAction.Start];
    static readonly GameAction[] VbRows = [GameAction.Up, GameAction.Down, GameAction.Left, GameAction.Right,
        GameAction.VbRightUp, GameAction.VbRightDown, GameAction.VbRightLeft, GameAction.VbRightRight,
        GameAction.SnesA, GameAction.SnesB, GameAction.L, GameAction.R, GameAction.Select, GameAction.Start];
    static readonly GameAction[] PmRows = [.. NesRows, GameAction.PmShake];
    // the Jissen Mahjong controller in the order its buttons sit: the tiles, then Select, Start and the calls
    static readonly GameAction[] MahjongRows = [GameAction.MjA, GameAction.MjB, GameAction.MjC, GameAction.MjD, GameAction.MjE, GameAction.MjF, GameAction.MjG,
        GameAction.MjH, GameAction.MjI, GameAction.MjJ, GameAction.MjK, GameAction.MjL, GameAction.MjM, GameAction.MjN, GameAction.Select, GameAction.Start,
        GameAction.MjKan, GameAction.MjPon, GameAction.MjChii, GameAction.MjRiichi, GameAction.MjRon];
    // the PlayStation pad: the d-pad, Cross / Circle / Square / Triangle on the Super NES buttons by position, the shoulders, the
    // stick clicks, Select, Start, Analog and the sticks
    static readonly GameAction[] Ps1Rows = [GameAction.Up, GameAction.Down, GameAction.Left, GameAction.Right,
        GameAction.SnesB, GameAction.SnesA, GameAction.SnesY, GameAction.SnesX, GameAction.PsL1, GameAction.PsR1, GameAction.PsL2, GameAction.PsR2,
        GameAction.PsL3, GameAction.PsR3, GameAction.Select, GameAction.Start, GameAction.PsAnalog,
        GameAction.PsLStickUp, GameAction.PsLStickDown, GameAction.PsLStickLeft, GameAction.PsLStickRight,
        GameAction.PsRStickUp, GameAction.PsRStickDown, GameAction.PsRStickLeft, GameAction.PsRStickRight];

    // the Saturn pad (on the PlayStation's rows, as on the desktop): the d-pad, A B C on Cross / Circle / R1, X Y Z on Square /
    // Triangle / L1, L R on L2 / R2, Start
    static readonly GameAction[] SaturnRows = [GameAction.Up, GameAction.Down, GameAction.Left, GameAction.Right,
        GameAction.SnesB, GameAction.SnesA, GameAction.PsR1, GameAction.SnesY, GameAction.SnesX, GameAction.PsL1, GameAction.PsL2, GameAction.PsR2, GameAction.Start];

    // the Nintendo 64 pad (on the PlayStation's rows, as on the desktop): the d-pad, A, B, Z, L, R, Start, the stick and the C buttons
    static readonly GameAction[] N64Rows = [GameAction.Up, GameAction.Down, GameAction.Left, GameAction.Right,
        GameAction.SnesB, GameAction.SnesY, GameAction.PsL2, GameAction.PsL1, GameAction.PsR1, GameAction.Start,
        GameAction.PsLStickUp, GameAction.PsLStickDown, GameAction.PsLStickLeft, GameAction.PsLStickRight,
        GameAction.PsRStickUp, GameAction.PsRStickDown, GameAction.PsRStickLeft, GameAction.PsRStickRight];

    /// <summary>The buttons a console reads, in the order the setup screen lists them: the NES and Game Boy the NES pad with turbo;
    /// the Super NES the D-pad, A B X Y, L R, Select, Start (its face buttons are rows of their own, so their defaults sit where
    /// the Super NES pad has them); the Game Boy Advance the NES's A / B plus L / R; the Virtual Boy the D-pad as its left d-pad,
    /// its right d-pad, the Super NES's A / B (by position), L / R, Select, Start; the Pokémon Mini the NES pad (Select = C,
    /// Start = the power button) and its shake; the Game &amp; Watch the NES pad (A = Action, B = Time, Start = Game A, Select =
    /// Game B, Turbo B = Alarm).</summary>
    public static IReadOnlyList<GameAction> RowsFor(ConsoleSystem system) => system switch
    {
        ConsoleSystem.SuperNes => SnesRows,
        ConsoleSystem.GameBoyAdvance => GbaRows,
        ConsoleSystem.VirtualBoy => VbRows,
        ConsoleSystem.PokemonMini => PmRows,
        ConsoleSystem.MegaDrive => MdRows,
        ConsoleSystem.PcEngine => PceRows,
        ConsoleSystem.PlayStation => Ps1Rows,
        ConsoleSystem.Nintendo64 => N64Rows,
        ConsoleSystem.Saturn => SaturnRows,
        JissenMahjong.SetupId => MahjongRows,
        _ => NesRows,
    };

    /// <summary>The <see cref="JissenMahjong.Buttons"/> bit a button sets (-1: none).</summary>
    public static int MahjongBit(int a) => a switch
    {
        >= (int)GameAction.MjA and <= (int)GameAction.MjN => a - (int)GameAction.MjA,
        (int)GameAction.Select => JissenMahjong.Select, (int)GameAction.Start => JissenMahjong.Start,
        >= (int)GameAction.MjKan and <= (int)GameAction.MjRon => JissenMahjong.Kan + (a - (int)GameAction.MjKan),
        _ => -1,
    };

    /// <summary>A button's name on a console's own pad ("A" for <see cref="GameAction.SnesA"/> on the Super NES). The Sega 8-bit
    /// consoles read the NES buttons: B is button 1, A button 2, Start (and Select) the Master System's Pause or the Game Gear's
    /// Start (SmsCore.SegaInput).</summary>
    public static string ActionLabel(int a, ConsoleSystem system)
    {
        if (system == JissenMahjong.SetupId && MahjongBit(a) is var mj and >= 0) return JissenMahjong.Names[mj];
        if (system == ConsoleSystem.SuperNes && a is >= (int)GameAction.SnesA and <= (int)GameAction.SnesY) return ActionNames[a][^1..];
        if (system == ConsoleSystem.VirtualBoy) // the Virtual Boy pad's own names (VbCore.VbInputLayout)
            switch (a)
            {
                case (int)GameAction.Up: return "Left Up";
                case (int)GameAction.Down: return "Left Down";
                case (int)GameAction.Left: return "Left Left";
                case (int)GameAction.Right: return "Left Right";
                case (int)GameAction.VbRightUp: return "Right Up";
                case (int)GameAction.VbRightDown: return "Right Down";
                case (int)GameAction.VbRightLeft: return "Right Left";
                case (int)GameAction.VbRightRight: return "Right Right";
                case (int)GameAction.SnesA: return "A";
                case (int)GameAction.SnesB: return "B";
            }
        if (system == ConsoleSystem.PokemonMini) // PmCore.PmNesPad
            switch (a)
            {
                case (int)GameAction.Select: return "C";
                case (int)GameAction.Start: return "Power";
                case (int)GameAction.PmShake: return "Shake";
            }
        if (system == ConsoleSystem.GameAndWatch) // GwCore.GwNesPad: the turbo B row is the Alarm key
            switch (a)
            {
                case (int)GameAction.A: return "Action";
                case (int)GameAction.B: return "Time";
                case (int)GameAction.Start: return "Game A";
                case (int)GameAction.Select: return "Game B";
                case (int)GameAction.TurboA: return "Turbo Action";
                case (int)GameAction.TurboB: return "Alarm";
            }
        if (system == ConsoleSystem.MegaDrive)
            switch (a)
            {
                case (int)GameAction.SnesY: return "A";
                case (int)GameAction.SnesB: return "B";
                case (int)GameAction.SnesA: return "C";
                case (int)GameAction.L: return "X";
                case (int)GameAction.SnesX: return "Y";
                case (int)GameAction.R: return "Z";
                case (int)GameAction.Select: return "Mode";
            }
        if (system == ConsoleSystem.PcEngine)
            switch (a)
            {
                case (int)GameAction.SnesA: return "I";
                case (int)GameAction.SnesB: return "II";
                case (int)GameAction.Start: return "Run";
                case (int)GameAction.SnesY: return "III";
                case (int)GameAction.SnesX: return "IV";
                case (int)GameAction.L: return "V";
                case (int)GameAction.R: return "VI";
            }
        if (system == ConsoleSystem.PlayStation) // Ps1Core.Playstation.PadButtons
            switch (a)
            {
                case (int)GameAction.SnesB: return "Cross";
                case (int)GameAction.SnesA: return "Circle";
                case (int)GameAction.SnesY: return "Square";
                case (int)GameAction.SnesX: return "Triangle";
                case >= (int)GameAction.PsL1 and <= (int)GameAction.PsAnalog: return ActionNames[a]["PlayStation ".Length..];
            }
        if (system == ConsoleSystem.Saturn) // SaturnCore.Saturn.PadButtons
            switch (a)
            {
                case (int)GameAction.SnesB: return "A";
                case (int)GameAction.SnesA: return "B";
                case (int)GameAction.PsR1: return "C";
                case (int)GameAction.SnesY: return "X";
                case (int)GameAction.SnesX: return "Y";
                case (int)GameAction.PsL1: return "Z";
                case (int)GameAction.PsL2: return "L";
                case (int)GameAction.PsR2: return "R";
            }
        if (system == ConsoleSystem.Nintendo64) // N64Core.Nintendo64.PadButtons
            switch (a)
            {
                case (int)GameAction.SnesB: return "A";
                case (int)GameAction.SnesY: return "B";
                case (int)GameAction.PsL2: return "Z";
                case (int)GameAction.PsL1: return "L";
                case (int)GameAction.PsR1: return "R";
                case (int)GameAction.PsLStickUp: return "Stick Up";
                case (int)GameAction.PsLStickDown: return "Stick Down";
                case (int)GameAction.PsLStickLeft: return "Stick Left";
                case (int)GameAction.PsLStickRight: return "Stick Right";
                case (int)GameAction.PsRStickUp: return "C Up";
                case (int)GameAction.PsRStickDown: return "C Down";
                case (int)GameAction.PsRStickLeft: return "C Left";
                case (int)GameAction.PsRStickRight: return "C Right";
            }
        if (RomFiles.IsSega8(system))
        {
            string start = system == ConsoleSystem.GameGear ? "Start" : "Pause";
            switch (a)
            {
                case (int)GameAction.A: return "2";
                case (int)GameAction.B: return "1";
                case (int)GameAction.TurboA: return "Turbo 2";
                case (int)GameAction.TurboB: return "Turbo 1";
                case (int)GameAction.Start: return start;
                case (int)GameAction.Select: return start + " (second key)";
            }
        }
        return ActionNames[a];
    }

    /// <summary>Consoles reading a button (bit 0 the NES and Game Boy (and the consoles that read the NES pad: the Sega 8-bit ones,
    /// the Pokémon Mini, whose shake counts with them), 1 the Super NES, 2 the GBA, 3 the Mega Drive, 4 the Virtual Boy, 5 the PC Engine,
    /// 6 the Jissen Mahjong controller, which player 1's bindings drive instead of pad 1 while it is plugged in, 7 the PlayStation).</summary>
    static int ConsolesOf(int a) => a switch
    {
        (int)GameAction.A or (int)GameAction.B => 1 | 4,
        (int)GameAction.TurboA or (int)GameAction.TurboB => 1,
        (int)GameAction.SnesA or (int)GameAction.SnesB => 2 | 8 | 16 | 32 | 128,
        (int)GameAction.SnesX or (int)GameAction.SnesY => 2 | 8 | 32 | 128,
        (int)GameAction.L or (int)GameAction.R => 2 | 4 | 8 | 16 | 32,
        >= (int)GameAction.VbRightUp and <= (int)GameAction.VbRightRight => 16,
        (int)GameAction.PmShake => 1,
        >= (int)GameAction.MjA and <= (int)GameAction.MjRon => 64,
        >= (int)GameAction.PsL1 and <= (int)GameAction.PsRStickRight => 128,
        (int)GameAction.Select or (int)GameAction.Start => 255,
        _ => 63 | 128,
    };

    /// <summary>Some console reads both buttons (one input on both is a conflict; on two consoles' buttons it is not).</summary>
    public static bool SameConsole(int a, int b) => (ConsolesOf(a) & ConsolesOf(b)) != 0;
    public static readonly string[] HotkeyIds = { "menu", "ff", "fftoggle", "rewind", "pause", "save", "load", "nextslot", "prevslot", "screenshot", "reset", "coin", "mic", "video",
        "volumeup", "volumedown", "mute", "nextfilter", "prevfilter", "nextsignal", "prevsignal", "nextpalette", "prevpalette", "nexttvframe", "prevtvframe" };
    public static readonly string[] HotkeyNames =
    {
        "Open menu", "Fast-forward (hold)", "Fast-forward on / off", "Rewind (hold)", "Pause / resume", "Save state", "Load state",
        "Next state slot", "Previous state slot", "Screenshot", "Reset", "Insert coin (Vs.)", "Microphone (hold)",
        "Record video (start / stop)",
        "Volume up", "Volume down", "Mute / unmute", "Next filter", "Previous filter", "Next video signal", "Previous video signal",
        "Next NES palette", "Previous NES palette", "Next TV frame", "Previous TV frame",
    };
    /// <summary>Hotkeys that act while held (the rest fire once when pressed).</summary>
    public static bool IsHold(HotkeyAction h) => h is HotkeyAction.FastForward or HotkeyAction.Rewind or HotkeyAction.Microphone;

    public readonly BindingTable[] Pad = new BindingTable[Players];
    public readonly BindingTable[] Kb = new BindingTable[Players];
    public BindingTable Hot = DefaultHot();
    public readonly PlayerSlot[] Slots = new PlayerSlot[Players];
    /// <summary>Analog stick / trigger threshold (0..1) for counting as pressed.</summary>
    public float DeadZone = 0.5f;
    /// <summary>On-screen controls: 0 = hide when a controller is used (touch brings them back), 1 = always shown, 2 = never shown.
    /// Not saved yet: <see cref="TvMode.DefaultTouchMode"/> (never shown on a TV or without a touch screen).</summary>
    public int TouchMode;
    /// <summary>A TV remote's D-pad and OK button play as player 1 (<see cref="RemotePad"/>); off: the remote only opens the
    /// menu (Back / Menu) while a game runs.</summary>
    public bool RemoteAsPad = true;
    /// <summary>What L1 / R1 do on a console whose pad has no button on them (NesCore.ShoulderRole). Off by default: L1 / R1 are
    /// the rewind / fast-forward hotkeys already, and a hotkey binding always wins.</summary>
    public ShoulderRole UpperShoulders = ShoulderRole.None;
    /// <summary>What L2 / R2 (and the triggers) do on a console whose pad has no button on them: rewind / fast-forward by default.</summary>
    public ShoulderRole LowerShoulders = ShoulderRole.RewindFastForward;

    public InputSettings()
    {
        for (int p = 0; p < Players; p++) { Pad[p] = DefaultPad(); Kb[p] = DefaultKb(p); Slots[p] = new PlayerSlot(); }
    }

    static Binding B(params InputRef[] r) => new(r);
    static InputRef K(int c) => InputRef.Key(c);

    /// <summary>Controller defaults (as before remapping existed): D-pad keys, hat and left stick; NES A = pad B / Y, NES B = pad A / X.</summary>
    public static BindingTable DefaultPad()
    {
        var t = new BindingTable(ActionIds);
        t[(int)GameAction.Up].AddRange(new[] { B(K(AKey.DpadUp)), B(InputRef.Axis(AKey.HatY, -1)), B(InputRef.Axis(AKey.AxisY, -1)) });
        t[(int)GameAction.Down].AddRange(new[] { B(K(AKey.DpadDown)), B(InputRef.Axis(AKey.HatY, 1)), B(InputRef.Axis(AKey.AxisY, 1)) });
        t[(int)GameAction.Left].AddRange(new[] { B(K(AKey.DpadLeft)), B(InputRef.Axis(AKey.HatX, -1)), B(InputRef.Axis(AKey.AxisX, -1)) });
        t[(int)GameAction.Right].AddRange(new[] { B(K(AKey.DpadRight)), B(InputRef.Axis(AKey.HatX, 1)), B(InputRef.Axis(AKey.AxisX, 1)) });
        t[(int)GameAction.A].AddRange(new[] { B(K(AKey.ButtonB)), B(K(AKey.ButtonY)) });
        t[(int)GameAction.B].AddRange(new[] { B(K(AKey.ButtonA)), B(K(AKey.ButtonX)) });
        t[(int)GameAction.Select].Add(B(K(AKey.Select)));
        t[(int)GameAction.Start].Add(B(K(AKey.Start)));
        // Super NES by position (its A is the right button, B the bottom, X the top, Y the left); L / R on the triggers, as
        // L1 / R1 are the rewind / fast-forward hotkeys by default (the GBA's L / R the same)
        t[(int)GameAction.SnesA].Add(B(K(AKey.ButtonB)));
        t[(int)GameAction.SnesB].Add(B(K(AKey.ButtonA)));
        t[(int)GameAction.SnesX].Add(B(K(AKey.ButtonY)));
        t[(int)GameAction.SnesY].Add(B(K(AKey.ButtonX)));
        t[(int)GameAction.L].AddRange(new[] { B(K(AKey.L2)), B(InputRef.Axis(AKey.LTrigger, 1)), B(InputRef.Axis(AKey.Brake, 1)) });
        t[(int)GameAction.R].AddRange(new[] { B(K(AKey.R2)), B(InputRef.Axis(AKey.RTrigger, 1)), B(InputRef.Axis(AKey.Gas, 1)) });
        // the Virtual Boy's right d-pad: the right stick (Z / RZ, Android's standard mapping; RX / RY are triggers on some pads)
        t[(int)GameAction.VbRightUp].Add(B(InputRef.Axis(AKey.AxisRz, -1)));
        t[(int)GameAction.VbRightDown].Add(B(InputRef.Axis(AKey.AxisRz, 1)));
        t[(int)GameAction.VbRightLeft].Add(B(InputRef.Axis(AKey.AxisZ, -1)));
        t[(int)GameAction.VbRightRight].Add(B(InputRef.Axis(AKey.AxisZ, 1)));
        // the PlayStation: its shoulders on the pad's (L1 / R1 are also the rewind / fast-forward hotkeys: on the PlayStation the
        // button wins, InputRouter.FireHotkeys), L2 / R2 on the triggers too, the stick clicks, the sticks on the sticks; Analog
        // has no button of its own on a modern pad (Settings > PlayStation can start the pads in analog mode)
        t[(int)GameAction.PsL1].Add(B(K(AKey.L1)));
        t[(int)GameAction.PsR1].Add(B(K(AKey.R1)));
        t[(int)GameAction.PsL2].AddRange(new[] { B(K(AKey.L2)), B(InputRef.Axis(AKey.LTrigger, 1)), B(InputRef.Axis(AKey.Brake, 1)) });
        t[(int)GameAction.PsR2].AddRange(new[] { B(K(AKey.R2)), B(InputRef.Axis(AKey.RTrigger, 1)), B(InputRef.Axis(AKey.Gas, 1)) });
        t[(int)GameAction.PsL3].Add(B(K(AKey.ThumbL)));
        t[(int)GameAction.PsR3].Add(B(K(AKey.ThumbR)));
        t[(int)GameAction.PsLStickUp].Add(B(InputRef.Axis(AKey.AxisY, -1)));
        t[(int)GameAction.PsLStickDown].Add(B(InputRef.Axis(AKey.AxisY, 1)));
        t[(int)GameAction.PsLStickLeft].Add(B(InputRef.Axis(AKey.AxisX, -1)));
        t[(int)GameAction.PsLStickRight].Add(B(InputRef.Axis(AKey.AxisX, 1)));
        t[(int)GameAction.PsRStickUp].Add(B(InputRef.Axis(AKey.AxisRz, -1)));
        t[(int)GameAction.PsRStickDown].Add(B(InputRef.Axis(AKey.AxisRz, 1)));
        t[(int)GameAction.PsRStickLeft].Add(B(InputRef.Axis(AKey.AxisZ, -1)));
        t[(int)GameAction.PsRStickRight].Add(B(InputRef.Axis(AKey.AxisZ, 1)));
        return t;
    }

    /// <summary>Keyboard defaults: player 1 = arrows / WASD, X = A, Z = B, Enter = Start, Shift / Space = Select (the old fixed keys).
    /// Other players start empty (a keyboard only drives them once keys are bound or the keyboard is assigned to them).</summary>
    public static BindingTable DefaultKb(int player)
    {
        var t = new BindingTable(ActionIds);
        if (player != 0) return t;
        t[(int)GameAction.Up].AddRange(new[] { B(K(AKey.DpadUp)), B(K(AKey.W)) });
        t[(int)GameAction.Down].AddRange(new[] { B(K(AKey.DpadDown)), B(K(AKey.S)) });
        t[(int)GameAction.Left].AddRange(new[] { B(K(AKey.DpadLeft)), B(K(AKey.A)) });
        t[(int)GameAction.Right].AddRange(new[] { B(K(AKey.DpadRight)), B(K(AKey.D)) });
        t[(int)GameAction.A].Add(B(K(AKey.X)));
        t[(int)GameAction.B].Add(B(K(AKey.Z)));
        t[(int)GameAction.Start].AddRange(new[] { B(K(AKey.Enter)), B(K(AKey.NumpadEnter)) });
        t[(int)GameAction.Select].AddRange(new[] { B(K(AKey.ShiftRight)), B(K(AKey.ShiftLeft)), B(K(AKey.Space)) });
        t[(int)GameAction.SnesA].Add(B(K(AKey.X)));
        t[(int)GameAction.SnesB].Add(B(K(AKey.Z)));
        t[(int)GameAction.SnesX].Add(B(K(AKey.V)));
        t[(int)GameAction.SnesY].Add(B(K(AKey.C)));
        t[(int)GameAction.L].Add(B(K(AKey.Q)));
        t[(int)GameAction.R].Add(B(K(AKey.E)));
        t[(int)GameAction.VbRightUp].Add(B(K(AKey.I))); // the Virtual Boy's right d-pad
        t[(int)GameAction.VbRightDown].Add(B(K(AKey.K)));
        t[(int)GameAction.VbRightLeft].Add(B(K(AKey.J)));
        t[(int)GameAction.VbRightRight].Add(B(K(AKey.L)));
        t[(int)GameAction.PmShake].Add(B(K(AKey.V))); // the Pokémon Mini's shake (as on the desktop; V is the Super NES's X too)
        // the Jissen Mahjong controller as on the desktop: each tile on its letter but M on O; the calls on Q W T R U
        for (int i = 0; i < 14; i++) t[(int)GameAction.MjA + i].Add(B(K(AKey.A + (i == 12 ? 'O' - 'A' : i))));
        t[(int)GameAction.MjKan].Add(B(K(AKey.A + ('Q' - 'A'))));
        t[(int)GameAction.MjPon].Add(B(K(AKey.A + ('W' - 'A'))));
        t[(int)GameAction.MjChii].Add(B(K(AKey.A + ('T' - 'A'))));
        t[(int)GameAction.MjRiichi].Add(B(K(AKey.A + ('R' - 'A'))));
        t[(int)GameAction.MjRon].Add(B(K(AKey.A + ('U' - 'A'))));
        // the PlayStation as on the desktop where it can be: L1 / R1 on Q / E (the Super NES's L / R), L2 / R2 on R / T, L3 / R3 on
        // F / G, Analog on B, the right stick on I / K / J / L (the arrows and WASD are the d-pad)
        t[(int)GameAction.PsL1].Add(B(K(AKey.Q)));
        t[(int)GameAction.PsR1].Add(B(K(AKey.E)));
        t[(int)GameAction.PsL2].Add(B(K(AKey.A + ('R' - 'A'))));
        t[(int)GameAction.PsR2].Add(B(K(AKey.A + ('T' - 'A'))));
        t[(int)GameAction.PsL3].Add(B(K(AKey.A + ('F' - 'A'))));
        t[(int)GameAction.PsR3].Add(B(K(AKey.A + ('G' - 'A'))));
        t[(int)GameAction.PsAnalog].Add(B(K(AKey.A + ('B' - 'A'))));
        t[(int)GameAction.PsRStickUp].Add(B(K(AKey.I)));
        t[(int)GameAction.PsRStickDown].Add(B(K(AKey.K)));
        t[(int)GameAction.PsRStickLeft].Add(B(K(AKey.J)));
        t[(int)GameAction.PsRStickRight].Add(B(K(AKey.L)));
        return t;
    }

    /// <summary>A TV remote as player 1 (fixed, not remappable: a remote has only these keys): the D-pad, OK (D-pad centre or
    /// Enter) as A (the Super NES's A too) and Play / Pause as Start. Back and Menu stay with the app (they open the menu).</summary>
    public static readonly BindingTable RemotePad = MakeRemotePad();

    static BindingTable MakeRemotePad()
    {
        var t = new BindingTable(ActionIds);
        t[(int)GameAction.Up].Add(B(K(AKey.DpadUp)));
        t[(int)GameAction.Down].Add(B(K(AKey.DpadDown)));
        t[(int)GameAction.Left].Add(B(K(AKey.DpadLeft)));
        t[(int)GameAction.Right].Add(B(K(AKey.DpadRight)));
        foreach (var a in new[] { GameAction.A, GameAction.SnesA })
            t[(int)a].AddRange(new[] { B(K(AKey.DpadCenter)), B(K(AKey.Enter)), B(K(AKey.NumpadEnter)) });
        t[(int)GameAction.Start].Add(B(K(AKey.MediaPlayPause)));
        return t;
    }

    /// <summary>Hotkey defaults: Mode or both sticks pressed = menu, R1 = fast forward (hold), L1 = rewind (hold). The stick
    /// combo is there for TVs, where the system often takes the Mode (home) button for itself.</summary>
    public static BindingTable DefaultHot()
    {
        var t = new BindingTable(HotkeyIds);
        t[(int)HotkeyAction.Menu].Add(B(K(AKey.Mode)));
        t[(int)HotkeyAction.Menu].Add(B(K(AKey.ThumbL), K(AKey.ThumbR)));
        t[(int)HotkeyAction.FastForward].Add(B(K(AKey.R1)));
        t[(int)HotkeyAction.Rewind].Add(B(K(AKey.L1)));
        return t;
    }

    // ---------------------------------------------------------------- persistence
    // v1 (before this model): map{p}_{i} = one custom key code per old action (0 = none; custom wins, defaults for the rest),
    //   old actions: Up Down Left Right A B Select Start Rewind Menu FastForward TurboA TurboB; slot{p} = remembered pad descriptor.
    // v2: input_v = 2, pad{p} / kb{p} / hot = BindingTable text, lock{p} / name{p} / kbdev{p} / kbname{p}, deadzone, touch_mode.
    //   slot{p} keeps its meaning, so slot assignments carry over as they are.
    const int OldCount = 13, OldRewind = 8, OldMenu = 9, OldFastForward = 10, OldTurboA = 11, OldTurboB = 12;

    /// <summary>Old action index -> new game action (-1 = it was a hotkey).</summary>
    static int OldToGame(int i) => i switch { < 8 => i, OldTurboA => (int)GameAction.TurboA, OldTurboB => (int)GameAction.TurboB, _ => -1 };
    static int OldToHot(int i) => i switch { OldRewind => (int)HotkeyAction.Rewind, OldMenu => (int)HotkeyAction.Menu, OldFastForward => (int)HotkeyAction.FastForward, _ => -1 };

    public static InputSettings Load(IInputStore s)
    {
        var r = new InputSettings();
        for (int p = 0; p < Players; p++)
        {
            var sl = r.Slots[p];
            sl.PadDesc = s.GetString("slot" + p);
            sl.PadName = s.GetString("name" + p);
            sl.Locked = s.GetString("lock" + p) == "1" && sl.PadDesc != null;
            sl.KbDesc = s.GetString("kbdev" + p);
            sl.KbName = s.GetString("kbname" + p);
        }
        if (float.TryParse(s.GetString("deadzone"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float dz))
            r.DeadZone = Math.Clamp(dz, 0.05f, 0.95f);
        if (int.TryParse(s.GetString("touch_mode"), out int tm)) r.TouchMode = Math.Clamp(tm, 0, 2);
        if (s.GetString("remote_pad") is { } rp) r.RemoteAsPad = rp != "0";
        if (Enum.TryParse<ShoulderRole>(s.GetString("shoulder_upper"), true, out var up) && Enum.IsDefined(up)) r.UpperShoulders = up;
        if (Enum.TryParse<ShoulderRole>(s.GetString("shoulder_lower"), true, out var low) && Enum.IsDefined(low)) r.LowerShoulders = low;

        if (s.GetString("input_v") != null)
        {
            for (int p = 0; p < Players; p++)
            {
                r.Pad[p] = BindingTable.Parse(s.GetString("pad" + p), DefaultPad());
                r.Kb[p] = BindingTable.Parse(s.GetString("kb" + p), DefaultKb(p));
            }
            r.Hot = BindingTable.Parse(s.GetString("hot"), DefaultHot());
            return r;
        }
        // v1 migration: rebuild the same key -> action table the old resolver produced.
        var old = new int[Players, OldCount];
        for (int p = 0; p < Players; p++)
            for (int i = 0; i < OldCount; i++) old[p, i] = s.GetInt($"map{p}_{i}", 0);
        for (int p = 0; p < Players; p++)
        {
            var t = r.Pad[p];
            for (int i = 0; i < OldCount; i++)
            {
                int k = old[p, i];
                if (k == 0) continue;
                var b = B(K(k));
                for (int a = 0; a < t.Count; a++) t[a].RemoveAll(x => x.Equals(b)); // the custom binding wins over the defaults
                int g = OldToGame(i);
                if (g >= 0) t[g].Insert(0, b);
            }
        }
        // Old hotkeys lived in each player's map; they are global now: P1's map decides which default keys were taken over,
        // and a custom hotkey key of any player keeps working.
        var hot = r.Hot;
        for (int i = 0; i < OldCount; i++)
        {
            int k = old[0, i];
            if (k == 0) continue;
            var b = B(K(k));
            for (int h = 0; h < hot.Count; h++) hot[h].RemoveAll(x => x.Equals(b));
        }
        for (int p = 0; p < Players; p++)
            for (int i = 0; i < OldCount; i++)
            {
                int h = OldToHot(i), k = old[p, i];
                if (h < 0 || k == 0) continue;
                var b = B(K(k));
                if (!hot[h].Contains(b) && hot[h].Count < BindingTable.MaxPerAction) hot[h].Insert(0, b);
            }
        return r;
    }

    public void SaveSlots(IInputStore s)
    {
        for (int p = 0; p < Players; p++)
        {
            var sl = Slots[p];
            s.PutString("slot" + p, sl.PadDesc);
            s.PutString("name" + p, sl.PadDesc == null ? null : sl.PadName);
            s.PutString("lock" + p, sl.Locked && sl.PadDesc != null ? "1" : null);
            s.PutString("kbdev" + p, sl.KbDesc);
            s.PutString("kbname" + p, sl.KbDesc == null ? null : sl.KbName);
        }
        s.Commit();
    }

    /// <summary>Writes everything (the first save turns migrated v1 data into v2).</summary>
    public void SaveAll(IInputStore s)
    {
        s.PutString("input_v", Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        for (int p = 0; p < Players; p++) { s.PutString("pad" + p, Pad[p].Serialize()); s.PutString("kb" + p, Kb[p].Serialize()); }
        s.PutString("hot", Hot.Serialize());
        s.PutString("deadzone", DeadZone.ToString(System.Globalization.CultureInfo.InvariantCulture));
        s.PutString("touch_mode", TouchMode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        s.PutString("remote_pad", RemoteAsPad ? "1" : "0");
        s.PutString("shoulder_upper", UpperShoulders.ToString());
        s.PutString("shoulder_lower", LowerShoulders.ToString());
        SaveSlots(s);
    }

    /// <summary>The bit a button sets on a console (0: the console does not read it): the NES / Game Boy their Controller bits
    /// (turbo: 0x100 / 0x200), the Super NES its pad bits (B Y Select Start Up Down Left Right A X L R), the GBA its KEYINPUT bits
    /// (A B Select Start Right Left Up Down R L), the Virtual Boy its pad bits (VbCore.VbInputLayout), the Pokémon Mini the NES
    /// bits plus <see cref="InputRouter.ShakeBit"/>.</summary>
    public static int ActionBit(int a, ConsoleSystem system) => system switch
    {
        ConsoleSystem.SuperNes => a switch
        {
            (int)GameAction.SnesB => 1 << 0, (int)GameAction.SnesY => 1 << 1, (int)GameAction.Select => 1 << 2, (int)GameAction.Start => 1 << 3,
            (int)GameAction.Up => 1 << 4, (int)GameAction.Down => 1 << 5, (int)GameAction.Left => 1 << 6, (int)GameAction.Right => 1 << 7,
            (int)GameAction.SnesA => 1 << 8, (int)GameAction.SnesX => 1 << 9, (int)GameAction.L => 1 << 10, (int)GameAction.R => 1 << 11,
            _ => 0,
        },
        ConsoleSystem.MegaDrive => a switch
        {
            (int)GameAction.Up => 1, (int)GameAction.Down => 2, (int)GameAction.Left => 4, (int)GameAction.Right => 8,
            (int)GameAction.SnesY => 0x10, (int)GameAction.SnesB => 0x20, (int)GameAction.SnesA => 0x40, (int)GameAction.Start => 0x80,
            (int)GameAction.L => 0x100, (int)GameAction.SnesX => 0x200, (int)GameAction.R => 0x400, (int)GameAction.Select => 0x800,
            _ => 0,
        },
        // PceCore.Pce.Button*: Up Down Left Right I II Select Run III IV V VI Turbo I Turbo II
        ConsoleSystem.PcEngine => a switch
        {
            (int)GameAction.Up => 1, (int)GameAction.Down => 2, (int)GameAction.Left => 4, (int)GameAction.Right => 8,
            (int)GameAction.SnesA => 0x10, (int)GameAction.SnesB => 0x20, (int)GameAction.Select => 0x40, (int)GameAction.Start => 0x80,
            (int)GameAction.SnesY => 0x100, (int)GameAction.SnesX => 0x200, (int)GameAction.L => 0x400, (int)GameAction.R => 0x800,
            _ => 0,
        },
        ConsoleSystem.GameBoyAdvance => a switch
        {
            (int)GameAction.A => 1 << 0, (int)GameAction.B => 1 << 1, (int)GameAction.Select => 1 << 2, (int)GameAction.Start => 1 << 3,
            (int)GameAction.Right => 1 << 4, (int)GameAction.Left => 1 << 5, (int)GameAction.Up => 1 << 6, (int)GameAction.Down => 1 << 7,
            (int)GameAction.R => 1 << 8, (int)GameAction.L => 1 << 9,
            _ => 0,
        },
        ConsoleSystem.VirtualBoy => a switch
        {
            (int)GameAction.Up => 1 << 0, (int)GameAction.Down => 1 << 1, (int)GameAction.Left => 1 << 2, (int)GameAction.Right => 1 << 3,
            (int)GameAction.VbRightUp => 1 << 4, (int)GameAction.VbRightDown => 1 << 5, (int)GameAction.VbRightLeft => 1 << 6, (int)GameAction.VbRightRight => 1 << 7,
            (int)GameAction.SnesA => 1 << 8, (int)GameAction.SnesB => 1 << 9, (int)GameAction.L => 1 << 10, (int)GameAction.R => 1 << 11,
            (int)GameAction.Start => 1 << 12, (int)GameAction.Select => 1 << 13,
            _ => 0,
        },
        // Ps1Core.Playstation.PadButtons (Up Down Left Right Cross Circle Square Triangle Start Select L1 R1 L2 R2 L3 R3), then
        // InputRouter.Ps1AnalogBit; the stick directions set no bit (InputRouter.Ps1Sticks reads them)
        ConsoleSystem.PlayStation => a switch
        {
            (int)GameAction.Up => 1 << 0, (int)GameAction.Down => 1 << 1, (int)GameAction.Left => 1 << 2, (int)GameAction.Right => 1 << 3,
            (int)GameAction.SnesB => 1 << 4, (int)GameAction.SnesA => 1 << 5, (int)GameAction.SnesY => 1 << 6, (int)GameAction.SnesX => 1 << 7,
            (int)GameAction.Start => 1 << 8, (int)GameAction.Select => 1 << 9,
            >= (int)GameAction.PsL1 and <= (int)GameAction.PsR3 => 1 << (10 + a - (int)GameAction.PsL1),
            (int)GameAction.PsAnalog => InputRouter.Ps1AnalogBit,
            _ => 0,
        },
        // N64Core.Nintendo64.PadButtons (A B Z Start Up Down Left Right L R C-Up C-Down C-Left C-Right); the stick's directions
        // set no bit (InputRouter.Ps1Sticks reads them, as the PlayStation's)
        ConsoleSystem.Nintendo64 => a switch
        {
            (int)GameAction.SnesB => 1 << 0, (int)GameAction.SnesY => 1 << 1, (int)GameAction.PsL2 => 1 << 2, (int)GameAction.Start => 1 << 3,
            (int)GameAction.Up => 1 << 4, (int)GameAction.Down => 1 << 5, (int)GameAction.Left => 1 << 6, (int)GameAction.Right => 1 << 7,
            (int)GameAction.PsL1 => 1 << 8, (int)GameAction.PsR1 => 1 << 9,
            >= (int)GameAction.PsRStickUp and <= (int)GameAction.PsRStickRight => 1 << (10 + a - (int)GameAction.PsRStickUp),
            _ => 0,
        },
        // SaturnCore.Saturn.PadButtons (Up Down Left Right A B C X Y Z L R Start), by SaturnRows
        ConsoleSystem.Saturn => Array.IndexOf(SaturnRows, (GameAction)a) is var i and >= 0 ? 1 << i : 0,
        ConsoleSystem.PokemonMini when a == (int)GameAction.PmShake => InputRouter.ShakeBit,
        _ => ActionBit(a),
    };

    /// <summary>NES button bit for a game action (turbo: 0x100 / 0x200; 0 for the other consoles' buttons).</summary>
    public static int ActionBit(int a) => a switch
    {
        (int)GameAction.Up => Controller.Up, (int)GameAction.Down => Controller.Down,
        (int)GameAction.Left => Controller.Left, (int)GameAction.Right => Controller.Right,
        (int)GameAction.A => Controller.A, (int)GameAction.B => Controller.B,
        (int)GameAction.Select => Controller.Select, (int)GameAction.Start => Controller.Start,
        (int)GameAction.TurboA => InputRouter.TurboABit, (int)GameAction.TurboB => InputRouter.TurboBBit,
        _ => 0,
    };

    // ---------------------------------------------------------------- conflicts
    /// <summary>Human-readable conflicts: an input on two game buttons of one profile, a hotkey input that is also a game button,
    /// the same hotkey binding twice, and a single-input hotkey that is also part of a combo.</summary>
    public List<string> Conflicts(int players)
    {
        var res = new List<string>();
        for (int p = 0; p < Players && p < players; p++)
        {
            ProfileConflicts(Pad[p], $"P{p + 1} controller", false, res);
            ProfileConflicts(Kb[p], $"P{p + 1} keyboard", true, res);
        }
        for (int h = 0; h < Hot.Count; h++)
            foreach (var b in Hot[h])
            {
                for (int h2 = h + 1; h2 < Hot.Count; h2++)
                    if (Hot[h2].Contains(b)) res.Add($"{InputNames.Binding(b, false)}: {HotkeyNames[h]} and {HotkeyNames[h2]}");
                if (b.IsCombo) continue;
                var who = GameUsers(b.Parts[0], players);
                if (who.Count > 0) res.Add($"{InputNames.Binding(b, false)}: {HotkeyNames[h]} and {string.Join(", ", who)}");
            }
        return res;
    }

    /// <summary>A d-pad row and a PlayStation stick row: on a controller they may share a stick direction (the default left
    /// stick), as on the PlayStation the stick takes it and elsewhere the stick rows are unused (<see cref="InputRouter"/>).</summary>
    static bool StickShared(int a, int b) =>
        InputRouter.IsPs1Stick(a) && b <= (int)GameAction.Right || InputRouter.IsPs1Stick(b) && a <= (int)GameAction.Right;

    static void ProfileConflicts(BindingTable t, string who, bool kb, List<string> res)
    {
        for (int a = 0; a < t.Count; a++)
            foreach (var b in t[a])
                for (int a2 = a + 1; a2 < t.Count; a2++)
                    if (SameConsole(a, a2) && t[a2].Contains(b) && !(!kb && StickShared(a, a2))) res.Add($"{who}: {InputNames.Binding(b, kb)} is {ActionNames[a]} and {ActionNames[a2]}");
    }

    /// <summary>"P1 B" etc. for every game button bound to this single input. The PlayStation's own buttons on a controller are
    /// left out: there the button wins over a single-input hotkey (InputRouter.FireHotkeys), so the two never both happen.</summary>
    public List<string> GameUsers(InputRef r, int players)
    {
        var res = new List<string>();
        var b = new Binding(r);
        for (int p = 0; p < Players && p < players; p++)
            for (int a = 0; a < ActionIds.Length; a++)
            {
                if (Pad[p][a].Contains(b)) { if (ConsolesOf(a) != 128) res.Add($"P{p + 1} {ActionNames[a]}"); }
                else if (Kb[p][a].Contains(b)) res.Add($"P{p + 1} {ActionNames[a]} (keyboard)");
            }
        return res;
    }

    /// <summary>Conflict note for one hotkey row (null = none).</summary>
    public string? HotkeyConflict(int h, int players)
    {
        var notes = new List<string>();
        foreach (var b in Hot[h])
        {
            for (int h2 = 0; h2 < Hot.Count; h2++)
                if (h2 != h && Hot[h2].Contains(b)) notes.Add($"{InputNames.Binding(b, false)} is also {HotkeyNames[h2]}");
            if (!b.IsCombo)
            {
                var who = GameUsers(b.Parts[0], players);
                if (who.Count > 0) notes.Add($"{InputNames.Binding(b, false)} also presses {string.Join(", ", who)}");
            }
        }
        return notes.Count == 0 ? null : string.Join("; ", notes);
    }

    /// <summary>Conflict note for one game button row: the same input as a hotkey (both happen).</summary>
    public string? ActionConflict(BindingTable t, int a, bool kb)
    {
        var notes = new List<string>();
        foreach (var b in t[a])
            for (int h = 0; h < Hot.Count; h++)
                if (Hot[h].Contains(b))
                    notes.Add(!kb && ConsolesOf(a) == 128 && !b.IsCombo
                        ? $"{InputNames.Binding(b, kb)} is also the {HotkeyNames[h]} hotkey, which the PlayStation leaves to the button"
                        : $"{InputNames.Binding(b, kb)} is also the {HotkeyNames[h]} hotkey");
        return notes.Count == 0 ? null : string.Join("; ", notes);
    }
}

/// <summary>Display names for inputs. Android sets <see cref="KeyName"/> to KeyEvent.keyCodeToString for keys not in the table.</summary>
public static class InputNames
{
    public static Func<int, string>? KeyName;

    /// <summary>Button names used where no single controller is in question (binding chips, conflict notes): the family
    /// every connected controller shares, else generic. Set by GamepadInput when controllers come and go.</summary>
    public static PadFamily Family = PadFamily.Generic;

    public static string Ref(InputRef r, bool keyboard) => Ref(r, keyboard, Family);

    /// <summary>Name of an input; pad buttons and triggers as labelled on a controller of family <paramref name="family"/>
    /// (Android reports them by position: BUTTON_A is the bottom face button on every pad).</summary>
    public static string Ref(InputRef r, bool keyboard, PadFamily family)
    {
        if (!keyboard && FamilyName(r, family) is string named) return named;
        switch (r.Kind)
        {
            case RefKind.Key:
                return r.Code switch
                {
                    AKey.DpadUp => keyboard ? "↑ key" : "D-pad ↑", AKey.DpadDown => keyboard ? "↓ key" : "D-pad ↓",
                    AKey.DpadLeft => keyboard ? "← key" : "D-pad ←", AKey.DpadRight => keyboard ? "→ key" : "D-pad →",
                    AKey.DpadCenter => "D-pad centre",
                    AKey.ButtonA => "Pad A", AKey.ButtonB => "Pad B", AKey.ButtonC => "Pad C", AKey.ButtonX => "Pad X", AKey.ButtonY => "Pad Y",
                    AKey.ButtonZ => "Pad Z", AKey.L1 => "L1", AKey.R1 => "R1", AKey.L2 => "L2", AKey.R2 => "R2",
                    AKey.ThumbL => "L3", AKey.ThumbR => "R3", AKey.Start => "Start", AKey.Select => "Select", AKey.Mode => "Mode",
                    AKey.Enter => "Enter", AKey.Space => "Space", AKey.ShiftLeft => "L-Shift", AKey.ShiftRight => "R-Shift", AKey.NumpadEnter => "Num Enter",
                    AKey.Escape => "Esc", AKey.Back => "Back", AKey.Menu => "Menu key",
                    _ => Pretty(KeyName?.Invoke(r.Code) ?? ("Key " + r.Code)),
                };
            case RefKind.Axis:
                string d = r.Dir < 0 ? "-" : "+";
                return r.Code switch
                {
                    AKey.AxisX => r.Dir < 0 ? "Stick ←" : "Stick →",
                    AKey.AxisY => r.Dir < 0 ? "Stick ↑" : "Stick ↓",
                    AKey.HatX => r.Dir < 0 ? "Hat ←" : "Hat →",
                    AKey.HatY => r.Dir < 0 ? "Hat ↑" : "Hat ↓",
                    AKey.AxisZ => r.Dir < 0 ? "R-stick ←" : "R-stick →",
                    AKey.AxisRz => r.Dir < 0 ? "R-stick ↑" : "R-stick ↓",
                    AKey.AxisRx => "RX" + d, AKey.AxisRy => "RY" + d,
                    AKey.LTrigger => "LT" + (r.Dir < 0 ? "-" : ""), AKey.RTrigger => "RT" + (r.Dir < 0 ? "-" : ""),
                    AKey.Brake => "Brake" + (r.Dir < 0 ? "-" : ""), AKey.Gas => "Gas" + (r.Dir < 0 ? "-" : ""),
                    _ => "Axis " + r.Code + d,
                };
            case RefKind.Mouse:
                return r.Code switch
                {
                    AKey.MousePrimary => "Mouse left", AKey.MouseSecondary => "Mouse right", AKey.MouseTertiary => "Mouse middle",
                    AKey.MouseBack => "Mouse back", AKey.MouseForward => "Mouse fwd", _ => "Mouse " + r.Code,
                };
        }
        return "?";
    }

    static string Pretty(string n) => n.StartsWith("KEYCODE_", StringComparison.Ordinal) ? n[8..] : n;

    static string? FamilyName(InputRef r, PadFamily f)
    {
        if (r.Kind == RefKind.Axis)
            return (f, r.Code) switch
            {
                (PadFamily.DualShock4 or PadFamily.DualSense, AKey.LTrigger) => "L2" + (r.Dir < 0 ? "-" : ""),
                (PadFamily.DualShock4 or PadFamily.DualSense, AKey.RTrigger) => "R2" + (r.Dir < 0 ? "-" : ""),
                (PadFamily.Nintendo, AKey.LTrigger) => "ZL" + (r.Dir < 0 ? "-" : ""),
                (PadFamily.Nintendo, AKey.RTrigger) => "ZR" + (r.Dir < 0 ? "-" : ""),
                _ => null,
            };
        if (r.Kind != RefKind.Key) return null;
        return f switch
        {
            PadFamily.DualShock4 or PadFamily.DualSense => r.Code switch
            {
                AKey.ButtonA => "Cross \u2715", AKey.ButtonB => "Circle \u25CB", AKey.ButtonX => "Square \u25A1", AKey.ButtonY => "Triangle \u25B3",
                AKey.Select => f == PadFamily.DualSense ? "Create" : "Share", AKey.Start => "Options", AKey.Mode => "PS",
                _ => null,
            },
            PadFamily.Nintendo => r.Code switch
            {
                AKey.ButtonA => "B", AKey.ButtonB => "A", AKey.ButtonX => "Y", AKey.ButtonY => "X",
                AKey.L1 => "L", AKey.R1 => "R", AKey.L2 => "ZL", AKey.R2 => "ZR",
                AKey.Select => "\u2212 (Minus)", AKey.Start => "+ (Plus)", AKey.Mode => "Home",
                _ => null,
            },
            PadFamily.Xbox => r.Code switch
            {
                AKey.L1 => "LB", AKey.R1 => "RB", AKey.L2 => "LT", AKey.R2 => "RT", AKey.ThumbL => "LS", AKey.ThumbR => "RS",
                AKey.Select => "View", AKey.Start => "Menu", AKey.Mode => "Xbox",
                _ => null,
            },
            _ => null,
        };
    }

    public static string Binding(Binding b, bool keyboard) => string.Join(" + ", b.Parts.Select(p => Ref(p, keyboard)));
}

/// <summary>Records the next input(s) for a binding. Single: the first press. Combo: every input pressed until one of them
/// is released (so "hold Select, press R1, let go" gives Select + R1). Releases of inputs held before the capture are ignored.</summary>
public sealed class BindCapture
{
    readonly bool _combo;
    readonly List<InputRef> _down = new();
    public BindCapture(bool combo) => _combo = combo;
    public IReadOnlyList<InputRef> Pressed => _down;

    /// <summary>Feed every input transition; returns the binding once complete.</summary>
    public Binding? Feed(InputRef r, bool down)
    {
        if (down)
        {
            if (!_combo) return new Binding(r);
            if (!_down.Contains(r)) _down.Add(r);
            return _down.Count >= Binding.MaxParts ? new Binding(_down.ToArray()) : null;
        }
        return _down.Contains(r) ? new Binding(_down.ToArray()) : null;
    }
}

public enum DevKind : byte { Pad, Keyboard, Mouse }

/// <summary>A device seen by the router (key = platform id + class, e.g. "p12" / "k3"; Desc = stable descriptor across reconnects).</summary>
public sealed class InputDev
{
    public required string Key;
    public required string Desc;
    public string Name = "";
    public DevKind Kind;
    /// <summary>Which kind of controller (button names only).</summary>
    public PadFamily Family;
    public readonly HashSet<InputRef> Held = new();
    /// <summary>Inputs taken by a combo hotkey: no game button until they are released.</summary>
    public readonly HashSet<InputRef> Suppressed = new();
    internal readonly Dictionary<int, int> AxisDir = new();
    /// <summary>The last value of each axis (-1..1): the PlayStation's sticks follow them (<see cref="InputRouter.Ps1Sticks"/>).</summary>
    internal readonly Dictionary<int, float> AxisValue = new();
    /// <summary>Axes that rest at -1 (their "-" direction is never a press).</summary>
    internal readonly HashSet<int> RestNegative = new();
    internal readonly List<(Binding b, int hot)> Active = new();
    /// <summary>Buttons this device currently presses on the running console (for the live view): bit n = <see cref="GameAction"/> n.</summary>
    public long Buttons;
    public bool IsKeyboardLike => Kind != DevKind.Pad;
    /// <summary>A TV remote (a keyboard-class device with a D-pad but no letter keys, <see cref="TvMode.IsRemote"/>): it drives
    /// player 1 through <see cref="InputSettings.RemotePad"/> when <see cref="InputSettings.RemoteAsPad"/> is on, else nothing.</summary>
    public bool Remote;
}

public struct InputOutput
{
    public int P1, P2, P3, P4;
    /// <summary>Players 5-8 (the multitaps: EmulatorHost.FillSampler gives them to the devices' ports).</summary>
    public int P5, P6, P7, P8;
    /// <summary>The Jissen Mahjong controller's held buttons (<see cref="JissenMahjong.Buttons"/> bits; with <see cref="InputRouter.Mahjong"/>).</summary>
    public int Mahjong;
    /// <summary>Turbo A/B held per player (2 bits per player, P1 in bits 0-1).</summary>
    public int Turbo;
    public bool FastForward, Rewind, Mic;
    /// <summary>The PlayStation's sticks of players 1 and 2 (left X, Y, right X, Y: signed bytes, up and left negative).</summary>
    public int Sticks1, Sticks2;
    public readonly int this[int p] => p switch { 0 => P1, 1 => P2, 2 => P3, 3 => P4, 4 => P5, 5 => P6, 6 => P7, _ => P8 };
}

/// <summary>
/// Turns input transitions from any number of devices into per-player NES buttons and hotkeys.
/// Controllers get a player on their first press (the first free one, preferring the one they had before, by descriptor)
/// unless the user assigned them; keyboards / mice drive player 1 (and any player whose keyboard profile has bindings)
/// unless the user assigned a specific keyboard to a player. Hotkeys work from every device.
/// </summary>
public sealed class InputRouter
{
    public const int TurboABit = 0x100, TurboBBit = 0x200;
    /// <summary>The Pokémon Mini's shake held (player 1): reported as <see cref="InputOutput.Mic"/>, the flag the core reads as its shake.</summary>
    public const int ShakeBit = 0x400;
    /// <summary>The PlayStation's Analog button held (above its 16 pad bits).</summary>
    public const int Ps1AnalogBit = 0x10000;
    public readonly InputSettings S;
    readonly string?[] _claim = new string?[InputSettings.Players];
    readonly Dictionary<string, InputDev> _devs = new();

    public InputRouter(InputSettings s) => S = s;

    /// <summary>2, or 4 with a Four Score / Famicom 4-player adapter: controllers claim P3/P4 only then.</summary>
    public int PlayerCount = 2;
    /// <summary>The running console: which buttons count and the bits <see cref="Output"/> holds (<see cref="InputSettings.ActionBit(int, ConsoleSystem)"/>).</summary>
    public ConsoleSystem System { get => _system; set { if (_system == value) return; _system = value; Recompute(); } }
    /// <summary>The Jissen Mahjong controller is plugged in (an NES game): player 1's bindings drive it (<see cref="InputOutput.Mahjong"/>)
    /// instead of pad 1.</summary>
    public bool Mahjong { get => _mahjong; set { if (_mahjong == value) return; _mahjong = value; Recompute(); } }
    bool _mahjong;
    ConsoleSystem _system = ConsoleSystem.Nes;
    /// <summary>Setup screen: inputs are tracked (live view, slot claims) but hotkeys and "pad used" do not fire.</summary>
    public bool Monitoring;

    public Action<HotkeyAction>? HotkeyPressed;
    public Action? PadUsed;
    /// <summary>Every raw transition (setup screen: capture, press-a-button detection, live view).</summary>
    public Action<InputDev, InputRef, bool>? Raw;
    /// <summary>The player assignment changed (persist the slots).</summary>
    public Action? SlotsChanged;
    public InputOutput Output;

    public IEnumerable<InputDev> Devices => _devs.Values;
    int Players => Math.Clamp(PlayerCount, 2, InputSettings.Players);

    // ---------------------------------------------------------------- devices
    public InputDev Device(string key, string desc, string name, DevKind kind)
    {
        if (!_devs.TryGetValue(key, out var d) || d.Desc != desc || d.Kind != kind)
        {
            if (d != null) Disconnected(key);
            _devs[key] = d = new InputDev { Key = key, Desc = desc, Kind = kind };
        }
        d.Name = name;
        return d;
    }

    public InputDev? Find(string key) => _devs.TryGetValue(key, out var d) ? d : null;
    public bool IsConnected(string? desc, bool pad) => desc != null && _devs.Values.Any(d => d.Desc == desc && (d.Kind == DevKind.Pad) == pad);

    public void Disconnected(string key)
    {
        if (!_devs.Remove(key, out var d)) return;
        for (int s = 0; s < _claim.Length; s++)
        {
            if (_claim[s] != key) continue;
            _claim[s] = null;
            // P1's (auto-assigned) controller vanished and another one is connected: the first of them becomes P1;
            // the old P1 is remembered in that one's slot.
            if (s == 0 && !S.Slots[0].Locked)
                for (int j = 1; j < _claim.Length; j++)
                    if (_claim[j] != null && !S.Slots[j].Locked)
                    {
                        (_claim[0], _claim[j]) = (_claim[j], null);
                        var a = S.Slots[0]; var b = S.Slots[j];
                        (a.PadDesc, b.PadDesc) = (b.PadDesc, a.PadDesc);
                        (a.PadName, b.PadName) = (b.PadName, a.PadName);
                        SlotsChanged?.Invoke();
                        break;
                    }
        }
        Recompute();
    }

    // ---------------------------------------------------------------- players
    bool SlotFree(int s) => _claim[s] == null || !_devs.ContainsKey(_claim[s]!);

    /// <summary>Player of a controller, -1 = none. <paramref name="assign"/>: claim a free player (a real press).</summary>
    public int PadPlayer(InputDev d, bool assign)
    {
        for (int i = 0; i < _claim.Length; i++) if (_claim[i] == d.Key) return i;
        for (int i = 0; i < _claim.Length; i++)
            if (S.Slots[i].Locked && S.Slots[i].PadDesc == d.Desc)
            {
                if (!SlotFree(i)) return -1; // the same controller twice (same descriptor): the first one has it
                _claim[i] = d.Key;
                return i;
            }
        if (!assign) return -1;
        int s = -1, n = Players;
        for (int i = 0; i < n && s < 0; i++) if (!S.Slots[i].Locked && S.Slots[i].PadDesc == d.Desc && SlotFree(i)) s = i;
        for (int i = 0; i < n && s < 0; i++) if (!S.Slots[i].Locked && SlotFree(i)) s = i;
        if (s < 0) return -1;
        for (int o = 0; o < _claim.Length; o++)
        {
            if (o == s) continue;
            if (!S.Slots[o].Locked && S.Slots[o].PadDesc == d.Desc) { S.Slots[o].PadDesc = null; S.Slots[o].PadName = null; }
        }
        _claim[s] = d.Key;
        S.Slots[s].PadDesc = d.Desc; S.Slots[s].PadName = d.Name;
        SlotsChanged?.Invoke();
        return s;
    }

    /// <summary>Players a keyboard / mouse drives: those it is assigned to; else P1 plus any player with keyboard bindings
    /// that has no specific keyboard of its own.</summary>
    public List<int> KbPlayers(InputDev d)
    {
        var res = new List<int>();
        for (int i = 0; i < InputSettings.Players; i++) if (S.Slots[i].KbDesc == d.Desc) res.Add(i);
        if (res.Count > 0) return res;
        for (int i = 0; i < InputSettings.Players; i++)
            if (S.Slots[i].KbDesc == null && (i == 0 || !S.Kb[i].IsEmpty)) res.Add(i);
        return res;
    }

    public InputDev? ClaimedBy(int p) => _claim[p] != null && _devs.TryGetValue(_claim[p]!, out var d) ? d : null;

    /// <summary>"Press a button" for player <paramref name="p"/>: the device becomes this player's (a controller is taken
    /// away from any other player; a keyboard / mouse drives only the players it is assigned to).</summary>
    public void AssignToPlayer(InputDev d, int p)
    {
        if (d.Kind == DevKind.Pad)
        {
            for (int o = 0; o < _claim.Length; o++)
            {
                if (o == p) continue;
                if (_claim[o] == d.Key) _claim[o] = null;
                if (S.Slots[o].PadDesc == d.Desc) { S.Slots[o].PadDesc = S.Slots[o].PadName = null; S.Slots[o].Locked = false; }
            }
            _claim[p] = d.Key;
            S.Slots[p].PadDesc = d.Desc; S.Slots[p].PadName = d.Name; S.Slots[p].Locked = true;
        }
        else
        {
            for (int o = 0; o < InputSettings.Players; o++)
                if (S.Slots[o].KbDesc == d.Desc) S.Slots[o].KbDesc = S.Slots[o].KbName = null;
            S.Slots[p].KbDesc = d.Desc; S.Slots[p].KbName = d.Name;
        }
        SlotsChanged?.Invoke();
        Recompute();
    }

    public void Swap(int a, int b)
    {
        if (a == b) return;
        (S.Slots[a], S.Slots[b]) = (S.Slots[b], S.Slots[a]);
        (_claim[a], _claim[b]) = (_claim[b], _claim[a]);
        SlotsChanged?.Invoke();
        Recompute();
    }

    /// <summary>Back to "any unassigned controller / any keyboard".</summary>
    public void Forget(int p)
    {
        S.Slots[p] = new PlayerSlot();
        _claim[p] = null;
        SlotsChanged?.Invoke();
        Recompute();
    }

    /// <summary>Player list for menus: "Touch + Xbox Wireless Controller + any keyboard".</summary>
    public string Describe(int p)
    {
        var parts = new List<string>();
        if (p == 0 && S.TouchMode != 2) parts.Add("Touch");
        var sl = S.Slots[p];
        var c = ClaimedBy(p);
        if (c != null) parts.Add(c.Name);
        else if (sl.PadDesc != null) parts.Add((sl.PadName ?? "controller") + (IsConnected(sl.PadDesc, true) ? "" : " (disconnected)"));
        else if (p < Players) parts.Add("any controller");
        if (sl.KbDesc != null) parts.Add((sl.KbName ?? "keyboard") + (IsConnected(sl.KbDesc, false) ? "" : " (disconnected)"));
        else if (p == 0 || !S.Kb[p].IsEmpty) parts.Add("any keyboard");
        return parts.Count == 0 ? "nothing" : string.Join(" + ", parts);
    }

    // ---------------------------------------------------------------- input
    /// <summary>A press / release. Returns true when the input means something here (a game button of the device's
    /// player or a hotkey), i.e. the platform should not handle it.</summary>
    public bool Input(InputDev d, InputRef r, bool down)
    {
        if (down)
        {
            if (!d.Held.Add(r)) return IsBound(d, r); // key repeat
            int player = d.Kind == DevKind.Pad ? PadPlayer(d, true) : 0;
            Raw?.Invoke(d, r, true);
            bool bound = IsBound(d, r);
            if (!Monitoring) { FireHotkeys(d, r); FireShoulder(d, r); }
            if (d.Kind == DevKind.Pad && player >= 0 && bound && !Monitoring) PadUsed?.Invoke();
            Recompute();
            return bound;
        }
        if (!d.Held.Remove(r)) return IsBound(d, r);
        d.Suppressed.Remove(r);
        d.Active.RemoveAll(x => x.b.Contains(r));
        Raw?.Invoke(d, r, false);
        Recompute();
        return IsBound(d, r);
    }

    /// <summary>An axis value (-1..1): crossing the dead zone presses / releases its direction (hats: fixed 0.5).</summary>
    public void Axis(InputDev d, int axis, float v)
    {
        float dz = axis == AKey.HatX || axis == AKey.HatY ? 0.5f : S.DeadZone;
        int dir = v >= dz ? 1 : v <= -dz ? -1 : 0;
        if (!d.AxisDir.TryGetValue(axis, out int old))
        {
            // first value of a trigger-like axis (not a stick / hat) at -1: that is where it rests (some triggers rest at -1)
            if (v < -0.95f && axis is not (AKey.AxisX or AKey.AxisY or AKey.HatX or AKey.HatY)) d.RestNegative.Add(axis);
            old = 0;
        }
        if (dir < 0 && d.RestNegative.Contains(axis)) dir = 0;
        d.AxisValue[axis] = v;
        if (dir == old)
        {
            // the PlayStation's sticks move with the stick, not only when it crosses the dead zone
            if (_system is ConsoleSystem.PlayStation or ConsoleSystem.Nintendo64 && d.Kind == DevKind.Pad)
            {
                var o = Output;
                o.Sticks1 = Ps1Sticks(0); o.Sticks2 = Ps1Sticks(1);
                Output = o;
            }
            return;
        }
        d.AxisDir[axis] = dir;
        if (old != 0) Input(d, InputRef.Axis(axis, old), false);
        if (dir != 0) Input(d, InputRef.Axis(axis, dir), true);
    }

    /// <summary>
    /// A PlayStation player's sticks, packed (left X, Y, right X, Y: signed bytes, up and left negative): a stick direction held
    /// by a key or button pushes the stick all the way; one bound to an axis moves it as far as that axis is moved (also inside
    /// the dead zone: the games have their own).
    /// </summary>
    public int Ps1Sticks(int player)
    {
        int Amount(GameAction row)
        {
            float best = 0;
            foreach (var d in _devs.Values)
            {
                bool pad = d.Kind == DevKind.Pad;
                if (pad ? PadPlayer(d, false) != player : d.Remote || !KbPlayers(d).Contains(player)) continue;
                foreach (var b in (pad ? S.Pad[player] : S.Kb[player])[(int)row])
                {
                    if (b.Parts.Length == 1 && b.Parts[0].Kind == RefKind.Axis)
                    {
                        if (d.AxisValue.TryGetValue(b.Parts[0].Code, out float v)) best = Math.Max(best, v * b.Parts[0].Dir);
                    }
                    else if (b.HeldIn(d.Held)) best = 1;
                }
            }
            return (int)(Math.Clamp(best, 0, 1) * 127);
        }
        int packed = 0;
        for (int a = 0; a < 4; a++)
        {
            var neg = a switch { 0 => GameAction.PsLStickLeft, 1 => GameAction.PsLStickUp, 2 => GameAction.PsRStickLeft, _ => GameAction.PsRStickUp };
            var pos = a switch { 0 => GameAction.PsLStickRight, 1 => GameAction.PsLStickDown, 2 => GameAction.PsRStickRight, _ => GameAction.PsRStickDown };
            packed |= ((Amount(pos) - Amount(neg)) & 0xFF) << (8 * a);
        }
        return packed;
    }

    // ---------------------------------------------------------------- shoulder roles
    /// <summary>Which shoulder a pad input is: 0 none, else 1 (left) or 2 (right), with <paramref name="lower"/> for L2 / R2 and
    /// the triggers (key, trigger axis, or the brake / gas axes some pads send them as).</summary>
    public static int ShoulderSide(InputRef r, out bool lower)
    {
        lower = false;
        if (r.Kind == RefKind.Key)
        {
            if (r.Code is AKey.L1 or AKey.R1) return r.Code == AKey.L1 ? 1 : 2;
            lower = true;
            return r.Code == AKey.L2 ? 1 : r.Code == AKey.R2 ? 2 : 0;
        }
        lower = true;
        if (r.Kind == RefKind.Axis && r.Dir > 0) return r.Code is AKey.LTrigger or AKey.Brake ? 1 : r.Code is AKey.RTrigger or AKey.Gas ? 2 : 0;
        return 0;
    }

    /// <summary>The role a shoulder input has on the running console, or <see cref="ShoulderRole.None"/>: its pair's role when it
    /// is free, i.e. bound to no button the console reads for the controller's player and to no hotkey (L1 / R1 are the rewind /
    /// fast-forward hotkeys by default, so they keep that; on the Super NES the triggers are its L / R).</summary>
    public ShoulderRole ShoulderOf(InputDev d, InputRef r, out bool left)
    {
        left = false;
        if (d.Kind != DevKind.Pad) return ShoulderRole.None;
        int side = ShoulderSide(r, out bool lower);
        var role = side == 0 ? ShoulderRole.None : lower ? S.LowerShoulders : S.UpperShoulders;
        if (role == ShoulderRole.None) return role;
        foreach (var l in S.Hot.Lists) foreach (var b in l) if (b.Contains(r)) return ShoulderRole.None;
        int p = PadPlayer(d, false);
        if (p < 0) return ShoulderRole.None;
        foreach (var row in InputSettings.RowsFor(_system)) foreach (var b in S.Pad[p][(int)row]) if (b.Contains(r)) return ShoulderRole.None;
        left = side == 1;
        return role;
    }

    /// <summary>A shoulder press with the save / load role fires that hotkey once: not again while another input of the same
    /// shoulder is held (a trigger often sends a key and an axis together).</summary>
    void FireShoulder(InputDev d, InputRef r)
    {
        if (ShoulderOf(d, r, out bool left) != ShoulderRole.SaveLoadState) return;
        int side = ShoulderSide(r, out bool lower);
        foreach (var o in d.Held)
            if (o != r && ShoulderSide(o, out bool ol) == side && ol == lower) return;
        HotkeyPressed?.Invoke(left ? HotkeyAction.LoadState : HotkeyAction.SaveState);
    }

    bool IsBound(InputDev d, InputRef r)
    {
        foreach (var l in S.Hot.Lists) foreach (var b in l) if (b.Contains(r)) return true;
        if (ShoulderOf(d, r, out _) != ShoulderRole.None) return true;
        if (d.Kind == DevKind.Pad)
        {
            int p = PadPlayer(d, false);
            return p >= 0 && TableHas(S.Pad[p], r);
        }
        if (d.Remote) return S.RemoteAsPad && TableHas(InputSettings.RemotePad, r);
        foreach (int p in KbPlayers(d)) if (TableHas(S.Kb[p], r)) return true;
        return false;
    }

    static bool TableHas(BindingTable t, InputRef r)
    {
        foreach (var l in t.Lists) foreach (var b in l) if (b.Contains(r)) return true;
        return false;
    }

    /// <summary>The longest hotkey bindings that contain this input and are now fully held fire (Select + R1 beats R1 alone).</summary>
    void FireHotkeys(InputDev d, InputRef r)
    {
        int best = 0;
        var hits = new List<(Binding, int)>();
        var hot = S.Hot;
        for (int h = 0; h < hot.Count; h++)
            foreach (var b in hot[h])
            {
                if (!b.Contains(r) || !b.HeldIn(d.Held)) continue;
                if (!b.IsCombo && PlaysButton(d, r)) continue; // the PlayStation's L1 / R1 (the rewind / fast-forward hotkeys' buttons)
                if (b.Parts.Length > best) { best = b.Parts.Length; hits.Clear(); }
                if (b.Parts.Length == best) hits.Add((b, h));
            }
        foreach (var (b, h) in hits)
        {
            d.Active.Add((b, h));
            if (b.IsCombo) foreach (var p in b.Parts) d.Suppressed.Add(p);
            if (!InputSettings.IsHold((HotkeyAction)h)) HotkeyPressed?.Invoke((HotkeyAction)h);
        }
    }

    /// <summary>On the PlayStation, whose pad has a button everywhere a modern pad has one, a controller input bound to one of
    /// its buttons for the controller's player plays that button and not a single-input hotkey on it (L1 / R1 are rewind /
    /// fast-forward by default). Other consoles keep both, as before.</summary>
    bool PlaysButton(InputDev d, InputRef r)
    {
        if (_system != ConsoleSystem.PlayStation || d.Kind != DevKind.Pad) return false;
        int p = PadPlayer(d, false);
        if (p < 0) return false;
        var single = new Binding(r);
        foreach (var row in InputSettings.RowsFor(ConsoleSystem.PlayStation))
            if (S.Pad[p][(int)row].Contains(single)) return true;
        return false;
    }

    /// <summary>True if this single input (no combo) is bound to the hotkey (menu panel: the menu button closes it again).</summary>
    public bool IsSingleHotkey(InputRef r, HotkeyAction h) => S.Hot[(int)h].Any(b => !b.IsCombo && b.Parts[0] == r);

    public void ReleaseAll()
    {
        foreach (var d in _devs.Values) { d.Held.Clear(); d.Suppressed.Clear(); d.Active.Clear(); d.AxisDir.Clear(); d.AxisValue.Clear(); d.Buttons = 0; }
        Recompute();
    }

    /// <summary>The buttons of <paramref name="rows"/> the device holds: bit n = <see cref="GameAction"/> n.</summary>
    public static long Held(BindingTable t, InputDev d, IReadOnlyList<GameAction> rows, bool ps1 = false)
    {
        long held = 0;
        foreach (var row in rows)
        {
            int a = (int)row;
            foreach (var b in t[a])
            {
                if (!b.HeldIn(d.Held)) continue;
                if (ps1 && !IsPs1Stick(a) && StickTaken(t, b)) continue; // on the PlayStation a stick row's axis moves the stick only

                bool sup = false;
                foreach (var p in b.Parts) if (d.Suppressed.Contains(p)) { sup = true; break; }
                if (!sup) { held |= 1L << a; break; }
            }
        }
        return held;
    }

    /// <summary>A PlayStation stick row (left or right stick, any direction).</summary>
    public static bool IsPs1Stick(int a) => a is >= (int)GameAction.PsLStickUp and <= (int)GameAction.PsRStickRight;

    /// <summary>A single stick or trigger direction also bound to a PlayStation stick row of <paramref name="t"/>: the d-pad rows'
    /// defaults share the left stick for the other consoles, and on the PlayStation the stick takes it.</summary>
    static bool StickTaken(BindingTable t, Binding b)
    {
        if (b.Parts.Length != 1 || b.Parts[0].Kind != RefKind.Axis) return false;
        for (int s = (int)GameAction.PsLStickUp; s <= (int)GameAction.PsRStickRight; s++)
            if (t[s].Contains(b)) return true;
        return false;
    }

    /// <summary>The console's bits for a held-button mask.</summary>
    static int Bits(long held, ConsoleSystem system)
    {
        int bits = 0;
        for (int a = 0; held >> a != 0; a++) if ((held >> a & 1) != 0) bits |= InputSettings.ActionBit(a, system);
        return bits;
    }

    public void Recompute()
    {
        var m = new int[InputSettings.Players];
        var o = new InputOutput();
        var sys = _system;
        var rows = InputSettings.RowsFor(sys);
        bool mahjong = _mahjong && sys == ConsoleSystem.Nes;
        var mjRows = InputSettings.RowsFor(JissenMahjong.SetupId);
        long mj = 0;
        foreach (var d in _devs.Values)
        {
            foreach (var (_, h) in d.Active)
                switch ((HotkeyAction)h)
                {
                    case HotkeyAction.FastForward: o.FastForward = true; break;
                    case HotkeyAction.Rewind: o.Rewind = true; break;
                    case HotkeyAction.Microphone: o.Mic = true; break;
                }
            d.Buttons = 0;
            if (d.Held.Count == 0) { if (d.Kind == DevKind.Pad) PadPlayer(d, false); continue; }
            if (d.Kind == DevKind.Pad && !Monitoring)
                foreach (var r in d.Held)
                    if (ShoulderOf(d, r, out bool left) == ShoulderRole.RewindFastForward) { if (left) o.Rewind = true; else o.FastForward = true; }
            if (d.Kind == DevKind.Pad)
            {
                int p = PadPlayer(d, false);
                if (p < 0) continue;
                if (p == 0 && mahjong) { d.Buttons = Held(S.Pad[p], d, mjRows); mj |= d.Buttons; continue; }
                d.Buttons = Held(S.Pad[p], d, rows, sys is ConsoleSystem.PlayStation or ConsoleSystem.Nintendo64);
                m[p] |= Bits(d.Buttons, sys);
            }
            else if (d.Remote)
            {
                if (!S.RemoteAsPad) continue;
                d.Buttons = Held(InputSettings.RemotePad, d, rows);
                m[0] |= Bits(d.Buttons, sys);
            }
            else
                foreach (int p in KbPlayers(d))
                {
                    if (p == 0 && mahjong) { long k = Held(S.Kb[p], d, mjRows); d.Buttons |= k; mj |= k; continue; }
                    long b = Held(S.Kb[p], d, rows);
                    d.Buttons |= b;
                    m[p] |= Bits(b, sys);
                }
        }
        if (sys is ConsoleSystem.SuperNes or ConsoleSystem.GameBoyAdvance or ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X or ConsoleSystem.SegaCd or ConsoleSystem.VirtualBoy or ConsoleSystem.PcEngine or ConsoleSystem.PlayStation or ConsoleSystem.Nintendo64 or ConsoleSystem.Saturn)
        {
            // the console's own pad bits (12 / 10 / 14 / 17 of them); no turbo buttons
            o.P1 = m[0]; o.P2 = m[1]; o.P3 = m[2]; o.P4 = m[3]; o.P5 = m[4]; o.P6 = m[5]; o.P7 = m[6]; o.P8 = m[7];
            if (sys is ConsoleSystem.PlayStation or ConsoleSystem.Nintendo64) { o.Sticks1 = Ps1Sticks(0); o.Sticks2 = Ps1Sticks(1); }
        }
        else
        {
            o.P1 = m[0] & 0xFF; o.P2 = m[1] & 0xFF; o.P3 = m[2] & 0xFF; o.P4 = m[3] & 0xFF;
            o.P5 = m[4] & 0xFF; o.P6 = m[5] & 0xFF; o.P7 = m[6] & 0xFF; o.P8 = m[7] & 0xFF;
            if ((m[0] & ShakeBit) != 0) o.Mic = true; // the Pokémon Mini's shake travels as the microphone flag (PmCore.PmNesPad)
            for (int i = 0; i < 4; i++) o.Turbo |= ((m[i] >> 8) & 3) << (i * 2); // the NES's four players' turbo
        }
        for (int a = 0; mj >> a != 0; a++) if ((mj >> a & 1) != 0 && InputSettings.MahjongBit(a) is var bit and >= 0) o.Mahjong |= 1 << bit;
        Output = o;
    }
}
