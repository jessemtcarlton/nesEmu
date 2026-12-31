using System.Text.Json;
using NesCore;
using NesEmu;

/// <summary>
/// "inputmaptest": the desktop input bindings (src/BeamRacer.Host/InputMap.cs) without devices or windows.
/// - default bindings reproduce the original hard-coded input exactly (keyboard, XInput pads 1-4, turbo, hotkeys), checked
///   against a copy of the old code over random key / pad states;
/// - text and settings.json round trips, old settings files (no InputMap) and partial maps load with the defaults;
/// - conflict detection and the capture state machine (held keys ignored, Esc / Delete, modifiers, pad combos, mouse over target);
/// - player &lt;-&gt; controller assignment by id surviving reordering, hot-plug and a re-plug into another port (simulated devices);
/// - HID layout helpers (hat, axes, normalization) and no allocation per resolved frame.
/// </summary>
static class InputMapTest
{
    static int _fail, _checks;
    static void Check(bool ok, string what) { _checks++; if (!ok) { _fail++; Console.WriteLine("FAIL: " + what); } }

    sealed class FakeKeys : KeyReader
    {
        public readonly bool[] D = new bool[256];
        public override bool Down(int vk) => vk is > 0 and < 256 && D[vk];
        public FakeKeys Set(params int[] vks) { Array.Clear(D); foreach (var v in vks) D[v] = true; return this; }
    }

    public static int Run()
    {
        _fail = _checks = 0;
        DefaultsMatchOldKeyboard();
        DefaultsMatchOldPads();
        DefaultHotkeys();
        TextRoundTrip();
        SettingsRoundTrip();
        Conflicts();
        Capture();
        Assignment();
        Hid();
        NoAllocation();
        SnesGba();
        Shoulders();
        StepOneHotkeys();
        Console.WriteLine(_fail == 0 ? $"inputmaptest: all {_checks} checks ok" : $"inputmaptest: {_fail} of {_checks} checks FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- the menu audit's step 1
    /// <summary>The volume and cycle hotkeys (desktop and Android): named, unbound by default (so nothing they could collide
    /// with), every hotkey's name told apart; bound to a free key they fire and round-trip through the settings; bound to a key
    /// in use they collide.</summary>
    static void StepOneHotkeys()
    {
        var added = new[] { Hotkey.VolumeUp, Hotkey.VolumeDown, Hotkey.Mute, Hotkey.NextFilter, Hotkey.PreviousFilter, Hotkey.NextVideoSignal,
            Hotkey.PreviousVideoSignal, Hotkey.NextPalette, Hotkey.PreviousPalette, Hotkey.NextTvFrame, Hotkey.PreviousTvFrame };
        var m = InputMap.Defaults();
        Check(added.All(h => m.Hotkeys[(int)h, 0].IsNone && m.Hotkeys[(int)h, 1].IsNone), "the volume and cycle hotkeys are unbound by default");
        Check(added.All(h => InputMap.HotkeyName(h) != h.ToString()), "the volume and cycle hotkeys have names");
        var names = Enum.GetValues<Hotkey>().Select(InputMap.HotkeyName).ToList();
        Check(names.Distinct().Count() == names.Count, "every hotkey's name is its own: " + string.Join(", ", names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key)));
        m.Hotkeys[(int)Hotkey.Mute, 0] = Bind.Key('M', Bind.ModCtrl);
        m.Hotkeys[(int)Hotkey.NextFilter, 0] = Bind.Key(0xDD, Bind.ModCtrl); // Ctrl+]
        var r = new InputResolver(m);
        Check(r.MatchKey('M', Bind.ModCtrl, false) == (int)Hotkey.Mute && r.MatchKey(0xDD, Bind.ModCtrl, false) == (int)Hotkey.NextFilter, "bound, Mute and Next filter fire on their keys");
        var back = InputMap.FromSettings(JsonSerializer.Deserialize<InputMapSettings>(JsonSerializer.Serialize(m.ToSettings(), Settings.JsonOptions)));
        Check(back.Hotkeys[(int)Hotkey.Mute, 0] == Bind.Key('M', Bind.ModCtrl), "a bound Mute round-trips through the settings text");
        var ht = new BindTarget(BindTarget.HotkeyTable, (int)Hotkey.VolumeUp, 0);
        Check(InputConflicts.UsesOf(InputMap.Defaults(), ht, Bind.Key(0x74)).SequenceEqual(new[] { "Hotkey: Save state" }), "Volume up on F5 collides with Save state");
        Check(InputConflicts.UsesOf(InputMap.Defaults(), ht, Bind.Key(0xBB, Bind.ModCtrl)).Count == 0, "Volume up on Ctrl+= is free by default");
        // Android: the same hotkeys, named and stored under ids of their own
        Check(NesAndroid.InputSettings.HotkeyNames.Length == Enum.GetValues<NesAndroid.HotkeyAction>().Length
              && NesAndroid.InputSettings.HotkeyIds.Length == NesAndroid.InputSettings.HotkeyNames.Length
              && NesAndroid.InputSettings.HotkeyIds.Distinct().Count() == NesAndroid.InputSettings.HotkeyIds.Length
              && NesAndroid.InputSettings.HotkeyNames.Distinct().Count() == NesAndroid.InputSettings.HotkeyNames.Length,
            "Android: every hotkey has its own name and id");
        Check(NesAndroid.InputSettings.HotkeyNames[(int)NesAndroid.HotkeyAction.Mute] == InputMap.HotkeyName(Hotkey.Mute)
              && NesAndroid.InputSettings.HotkeyNames[(int)NesAndroid.HotkeyAction.NextPalette] == InputMap.HotkeyName(Hotkey.NextPalette)
              && NesAndroid.InputSettings.HotkeyNames[(int)NesAndroid.HotkeyAction.FastForwardToggle] == InputMap.HotkeyName(Hotkey.ToggleFastForward),
            "Android: the hotkeys' names are the desktop's");
    }

    // ---------------------------------------------------------------- Super NES and GBA buttons
    /// <summary>The same bindings give each console its own bits: the Super NES's face buttons by position on a pad, L / R; the
    /// GBA's A / B as the NES's plus L / R; opposite directions cancel on each console's bits.</summary>
    static void SnesGba()
    {
        var r = new InputResolver(InputMap.Defaults());
        var k = new FakeKeys();
        var snes = NesCore.Systems.ConsoleSystem.SuperNes;
        var gba = NesCore.Systems.ConsoleSystem.GameBoyAdvance;
        int R(NesCore.Systems.ConsoleSystem s, params int[] vks) => r.Resolve(0, k.Set(vks), 0, false, s);
        Check(R(snes, 'X') == 1 << 8 && R(snes, 'Z') == 1 << 0 && R(snes, 'S') == 1 << 9 && R(snes, 'A') == 1 << 1, "Super NES A B X Y on X Z S A");
        Check(R(snes, 'Q') == 1 << 10 && R(snes, 'W') == 1 << 11, "Super NES L R on Q W");
        Check(R(snes, Vk.Up) == 1 << 4 && R(snes, Vk.Return) == 1 << 3 && R(snes, Vk.RShift) == 1 << 2, "Super NES D-pad, Start, Select bits");
        Check(R(NesCore.Systems.ConsoleSystem.Nes, 'S') == InputResolver.TurboABit && R(NesCore.Systems.ConsoleSystem.Nes, 'Q') == 0, "the NES keeps turbo A on S, reads no L");
        Check(R(gba, 'X') == 1 << 0 && R(gba, 'Z') == 1 << 1 && R(gba, 'Q') == 1 << 9 && R(gba, 'W') == 1 << 8 && R(gba, Vk.Right) == 1 << 4 && R(gba, 'S') == 0,
            "GBA A B L R and Right; no turbo");
        ulong P(params int[] e) { ulong m = 0; foreach (int x in e) m |= 1UL << x; return m; }
        Check(r.Resolve(0, null, P(PadElem.A), false, snes) == 1 << 0 && r.Resolve(0, null, P(PadElem.B), false, snes) == 1 << 8
              && r.Resolve(0, null, P(PadElem.X), false, snes) == 1 << 1 && r.Resolve(0, null, P(PadElem.Y), false, snes) == 1 << 9,
            "Super NES face buttons by position on a pad (B bottom, A right, Y left, X top)");
        Check(r.Resolve(0, null, P(PadElem.LB), false, snes) == 1 << 10 && r.Resolve(0, null, P(PadElem.RT), false, snes) == 1 << 11
              && r.Resolve(0, null, P(PadElem.RB), false, gba) == 1 << 8, "L / R on the shoulder buttons and triggers");
        Check(InputResolver.Clean((1 << 4) | (1 << 5) | (1 << 8), snes) == 1 << 8 && InputResolver.Clean((1 << 6) | (1 << 7) | 1, gba) == 1, "opposite directions cancel");
        Check(!InputConflicts.All(InputMap.Defaults(), false).Any(c => c.Contains("Keyboard 1", StringComparison.Ordinal) && c.Contains("Super NES", StringComparison.Ordinal)),
            "keyboard 1's Super NES keys share keys only with buttons no console reads together");
        // the Virtual Boy: the D-pad is its left d-pad, I / K / J / L (keyboard 1), numpad 8 / 5 / 4 / 6 (keyboard 2) and the right
        // stick its right d-pad, the Super NES's A / B by position, L / R, Start, Select
        var vb = NesCore.Systems.ConsoleSystem.VirtualBoy;
        Check(R(vb, Vk.Up) == 1 << 0 && R(vb, Vk.Down) == 1 << 1 && R(vb, Vk.Left) == 1 << 2 && R(vb, Vk.Right) == 1 << 3, "Virtual Boy left d-pad on the arrows");
        Check(R(vb, 'I') == 1 << 4 && R(vb, 'K') == 1 << 5 && R(vb, 'J') == 1 << 6 && R(vb, 'L') == 1 << 7, "Virtual Boy right d-pad on I K J L");
        Check(R(vb, 'X') == 1 << 8 && R(vb, 'Z') == 1 << 9 && R(vb, 'Q') == 1 << 10 && R(vb, 'W') == 1 << 11 && R(vb, Vk.Return) == 1 << 12
              && R(vb, Vk.RShift) == 1 << 13 && R(vb, 'S') == 0 && R(vb, 'A') == 0, "Virtual Boy A B L R Start Select; no X / Y, no turbo");
        Check(R(NesCore.Systems.ConsoleSystem.Nes, 'I') == 0 && R(snes, 'L') == 0, "the other consoles read no right d-pad");
        Check(r.Resolve(0, null, P(PadElem.RStickUp), false, vb) == 1 << 4 && r.Resolve(0, null, P(PadElem.RStickRight), false, vb) == 1 << 7
              && r.Resolve(0, null, P(PadElem.B), false, vb) == 1 << 8 && r.Resolve(0, null, P(PadElem.A), false, vb) == 1 << 9,
            "Virtual Boy pad: right stick = right d-pad, A right / B bottom as the Super NES's");
        Check(InputResolver.Clean(0x30 | 0x100, vb) == 0x100 && InputResolver.Clean(0x3 | 0x40, vb) == 0x40, "Virtual Boy: opposite directions cancel on both d-pads");
        Check(InputMap.RowsFor(vb).Count == 14 && InputMap.ButtonLabel(NesButton.VbRightLeft, vb) == "Right Left" && InputMap.ButtonLabel(NesButton.Up, vb) == "Left Up",
            "Virtual Boy rows and labels");
        Check(!InputConflicts.All(InputMap.Defaults(), false).Any(c => c.Contains("Virtual Boy", StringComparison.Ordinal) || c.Contains("Right d-pad", StringComparison.Ordinal)),
            "the Virtual Boy defaults clash with nothing");
        // the Pokémon Mini reads the NES rows (Select = C, Start = power; PmCore.PmNesPad converts them) and holds its shake on V
        var pm = NesCore.Systems.ConsoleSystem.PokemonMini;
        Check(R(pm, 'X') == NesCore.Controller.A && R(pm, Vk.RShift) == NesCore.Controller.Select && R(pm, Vk.Return) == NesCore.Controller.Start
              && R(pm, 'S') == InputResolver.TurboABit, "Pokémon Mini: the NES keys (turbo too)");
        Check(InputMap.RowsFor(pm).Count == 10 && InputMap.ButtonLabel(NesButton.Select, pm) == "C" && InputMap.ButtonLabel(NesButton.Start, pm) == "Power"
              && InputMap.ButtonLabel(NesButton.A, pm) == "A", "Pokémon Mini rows and labels");
        var hr = new InputResolver(InputMap.Defaults());
        Check(hr.Held(Hotkey.PokemonMiniShake, k.Set('V'), 0, false) && !hr.Held(Hotkey.Microphone, k.Set('V'), 0, false)
              && InputMap.Defaults().HotkeyText(Hotkey.PokemonMiniShake) == "V", "V held = the Pokémon Mini's shake");
        Check(!InputConflicts.All(InputMap.Defaults(), false).Any(c => c.Contains("shake", StringComparison.OrdinalIgnoreCase)),
            "the shake key clashes with nothing: " + string.Join("; ", InputConflicts.All(InputMap.Defaults(), false)));
        // the Game & Watch reads the NES rows (GwCore.GwNesPad): A = Action, B = Time, Start = Game A, Select = Game B, Turbo B
        // (keyboard A) = Alarm
        var gw = NesCore.Systems.ConsoleSystem.GameAndWatch;
        Check(R(gw, 'X') == NesCore.Controller.A && R(gw, 'Z') == NesCore.Controller.B && R(gw, Vk.Return) == NesCore.Controller.Start
              && R(gw, 'A') == InputResolver.TurboBBit, "Game & Watch: the NES keys, turbo B on A");
        Check(InputMap.RowsFor(gw).Count == 10 && InputMap.ButtonLabel(NesButton.A, gw) == "Action" && InputMap.ButtonLabel(NesButton.B, gw) == "Time"
              && InputMap.ButtonLabel(NesButton.Start, gw) == "Game A" && InputMap.ButtonLabel(NesButton.Select, gw) == "Game B"
              && InputMap.ButtonLabel(NesButton.TurboB, gw) == "Alarm" && InputMap.ButtonLabel(NesButton.TurboA, gw) == "Turbo Action", "Game & Watch rows and labels");
        PlayStation(r, k, P);
    }

    /// <summary>The PlayStation's own rows: the face buttons on the Super NES rows by position, L1-R3 and Analog of its own, the
    /// sticks following the controller's sticks (and keys pushing them all the way), the frame the sampler and the host make.</summary>
    static void PlayStation(InputResolver r, FakeKeys k, Func<int[], ulong> P)
    {
        var ps = NesCore.Systems.ConsoleSystem.PlayStation;
        int R(params int[] vks) => r.Resolve(0, k.Set(vks), 0, false, ps);
        Check(NesCore.Systems.ConsoleSystems.InputFamily(ps) == ps && InputMap.RowsFor(ps).Count == 25 && ControllersEditor.ShownRows >= 25
              && ControllersEditor.Consoles.Any(c => c.System == ps), "PlayStation: rows of its own (25), shown in the controller settings");
        Check(R(Vk.Up) == 1 << 0 && R(Vk.Right) == 1 << 3 && R('Z') == 1 << 4 && R('X') == 1 << 5 && R('A') == 1 << 6 && R('S') == 1 << 7
              && R(Vk.Return) == 1 << 8 && R(Vk.RShift) == 1 << 9, "PlayStation: d-pad, Cross Circle Square Triangle on Z X A S, Start, Select");
        Check(R('Q') == 1 << 10 && R('W') == 1 << 11 && R('C') == 1 << 12 && R('F') == 1 << 13 && R('B') == 1 << 14 && R('N') == 1 << 15
              && R(0xBA) == InputResolver.Ps1AnalogBit, "PlayStation: L1 R1 L2 R2 L3 R3 on Q W C F B N, Analog on ;");
        Check(r.Resolve(0, null, P([PadElem.A]), false, ps) == 1 << 4 && r.Resolve(0, null, P([PadElem.B]), false, ps) == 1 << 5
              && r.Resolve(0, null, P([PadElem.X]), false, ps) == 1 << 6 && r.Resolve(0, null, P([PadElem.Y]), false, ps) == 1 << 7
              && r.Resolve(0, null, P([PadElem.LB]), false, ps) == 1 << 10 && r.Resolve(0, null, P([PadElem.RT]), false, ps) == 1 << 13
              && r.Resolve(0, null, P([PadElem.LS]), false, ps) == 1 << 14 && r.Resolve(0, null, P([PadElem.RS]), false, ps) == 1 << 15,
            "PlayStation pad: Cross bottom, Circle right, Square left, Triangle top; L1 on LB, R2 on RT, L3 / R3 on the stick clicks");
        Check(InputMap.ButtonLabel(NesButton.SnesB, ps) == "Cross" && InputMap.ButtonLabel(NesButton.SnesX, ps) == "Triangle"
              && InputMap.ButtonLabel(NesButton.PsR2, ps) == "R2" && InputMap.ButtonLabel(NesButton.PsLStickUp, ps) == "Left stick Up",
            "PlayStation labels");
        Check(!InputConflicts.All(InputMap.Defaults(), false).Any(c => c.Contains("PlayStation", StringComparison.Ordinal) || c.Contains("stick Up", StringComparison.Ordinal)
                || c.Contains("Cross", StringComparison.Ordinal)),
            "the PlayStation defaults clash with nothing: " + string.Join("; ", InputConflicts.All(InputMap.Defaults(), false)));
        Check(r.Shoulders(ps).Rewind == 0 && r.Shoulders(ps).FastForward == 0, "PlayStation: the triggers are L2 / R2, not rewind / fast-forward");
        // the sticks: half way on the controller's left stick is half way; a key pushes all the way
        var half = new PadState { LX = 16384, LY = -32768 }; // right half way, down all the way (Y up = positive)
        Check(r.AxisAmount(0, NesButton.PsLStickRight, half) == 16384 && r.AxisAmount(0, NesButton.PsLStickDown, half) == 32767
              && r.AxisAmount(0, NesButton.PsLStickLeft, half) == 0 && r.AxisAmount(0, NesButton.PsRStickUp, half) == 0,
            "PlayStation: a stick row follows the controller's stick by how far it is moved");
        ulong stick = r.Ps1StickElems(0);
        Check((stick >> PadElem.LStickUp & 1) != 0 && (stick >> PadElem.RStickLeft & 1) != 0 && (stick >> PadElem.DUp & 1) == 0
              && r.Resolve(0, null, P([PadElem.LStickUp]) & ~stick, false, ps) == 0 && r.Resolve(0, null, P([PadElem.DUp]) & ~stick, false, ps) == 1,
            "PlayStation: the left stick moves the stick and presses no d-pad (the d-pad rows share it for the other consoles); the d-pad still does");
        var s = new InputSampler { Ps1Pads = true, Pad1 = 0x1_0010, Pad2 = 1 << 15, Pad3 = 0x7F_81_40_C0, Pad4 = 0x80_7F };
        var f = Ps1Core.Ps1PadFrame.Frame(s.Sample() with { Flags = PortInput.FlagReset | PortInput.FlagTrigger }).ToFrame();
        Check(f[0] == 0x10 && f[1] == 0 && f[2] == 0 && f[3] == 0x80 && f[4] == 1 && (sbyte)f[5] == -64 && (sbyte)f[6] == 0x40
              && (sbyte)f[7] == -127 && f[8] == 0x7F && f[9] == 0x7F && f[10] == 0x80 && f[11] == PortInput.FlagReset,
            "PlayStation frame: pads in bytes 0-3, Analog in 4, sticks in 5-10, only reset / power in 11");
        var m = InputMap.Defaults();
        var t = new InputResolver(m);
        var frame = new NesCore.Systems.InputFrame();
        frame[0] = 0x10; frame[4] = 1; frame[5] = unchecked((byte)-64);
        Check(Ps1Core.Playstation.Layout.GetButtons(frame, 0) == 0x10 && Ps1Core.Playstation.Layout.Controls.First(c => c.Name == "Left stick X").Read(frame) == -64
              && t.Resolve(1, null, 0, false, ps) == 0, "PlayStation layout reads the frame the host makes");
    }

    // ---------------------------------------------------------------- the original Input.cs, as reference
    static byte OldKeyboard(KeyReader k)
    {
        byte b = 0;
        if (k.Down('X')) b |= Controller.A;
        if (k.Down('Z')) b |= Controller.B;
        if (k.Down(Vk.Return)) b |= Controller.Start;
        if (k.Down(Vk.RShift) || k.Down(Vk.Space)) b |= Controller.Select;
        if (k.Down(Vk.Up)) b |= Controller.Up;
        if (k.Down(Vk.Down)) b |= Controller.Down;
        if (k.Down(Vk.Left)) b |= Controller.Left;
        if (k.Down(Vk.Right)) b |= Controller.Right;
        return b;
    }

    static byte OldPad(ushort bt, short lx, short ly, out int turbo)
    {
        turbo = 0;
        if ((bt & 0x8000) != 0) turbo |= PortInput.TurboA;
        if ((bt & 0x0200) != 0) turbo |= PortInput.TurboB;
        byte b = 0;
        if ((bt & 0x0001) != 0 || ly > 16000) b |= Controller.Up;
        if ((bt & 0x0002) != 0 || ly < -16000) b |= Controller.Down;
        if ((bt & 0x0004) != 0 || lx < -16000) b |= Controller.Left;
        if ((bt & 0x0008) != 0 || lx > 16000) b |= Controller.Right;
        if ((bt & 0x0010) != 0) b |= Controller.Start;
        if ((bt & 0x0020) != 0) b |= Controller.Select;
        if ((bt & 0x1000) != 0) b |= Controller.A;
        if ((bt & 0x2000) != 0 || (bt & 0x4000) != 0) b |= Controller.B;
        return b;
    }

    static readonly int[] KeyPool = { 'X', 'Z', Vk.Return, Vk.RShift, Vk.LShift, Vk.Space, Vk.Up, Vk.Down, Vk.Left, Vk.Right, 'S', 'A', 'Q', 'W', 'D', 'M', Vk.Tab, '1', 'G', 'H' };

    static void DefaultsMatchOldKeyboard()
    {
        var r = new InputResolver(InputMap.Defaults());
        var rng = new Random(1);
        var k = new FakeKeys();
        int mism = 0;
        for (int i = 0; i < 20000; i++)
        {
            Array.Clear(k.D);
            foreach (var v in KeyPool) if (rng.Next(4) == 0) k.D[v] = true;
            bool powerPad = rng.Next(3) == 0;
            int oldTurbo = 0;
            if (!powerPad) { if (k.Down('S')) oldTurbo |= PortInput.TurboA; if (k.Down('A')) oldTurbo |= PortInput.TurboB; }
            int v1 = r.Resolve(0, k, 0, powerPad);
            int newTurbo = ((v1 & InputResolver.TurboABit) != 0 ? PortInput.TurboA : 0) | ((v1 & InputResolver.TurboBBit) != 0 ? PortInput.TurboB : 0);
            if (InputResolver.Clean(v1) != InputResolver.Clean(OldKeyboard(k)) || newTurbo != oldTurbo) mism++;
            for (int p = 1; p < 4; p++) if (r.Resolve(p, k, 0, powerPad) != 0) mism++; // keyboard drove player 1 only
        }
        Check(mism == 0, $"default keyboard = original keys (player 1 only, turbo S/A off with a Power Pad): {mism} mismatches");
        Check(r.Resolve(0, null, 0, false) == 0, "keyboard ignored when the window is not in front");
    }

    static void DefaultsMatchOldPads()
    {
        var map = InputMap.Defaults();
        var r = new InputResolver(map);
        var rng = new Random(2);
        int mism = 0;
        short Stick() => rng.Next(4) switch { 0 => (short)rng.Next(-32768, 32768), 1 => (short)(16000 + rng.Next(-2, 3)), 2 => (short)(-16000 + rng.Next(-2, 3)), _ => 0 };
        for (int i = 0; i < 20000; i++)
        {
            ushort bt = (ushort)rng.Next(0x10000);
            short lx = Stick(), ly = Stick(), rx = Stick(), ry = Stick();
            byte lt = (byte)rng.Next(256), rt = (byte)rng.Next(256);
            var st = XInputLayout.ToState(bt, lt, rt, lx, ly, rx, ry);
            byte old = OldPad(bt, lx, ly, out int oldTurbo);
            int p = rng.Next(4);
            int v = r.Resolve(p, null, st.Active(map.StickThreshold), false);
            int newTurbo = ((v & InputResolver.TurboABit) != 0 ? PortInput.TurboA : 0) | ((v & InputResolver.TurboBBit) != 0 ? PortInput.TurboB : 0);
            if (InputResolver.Clean(v) != InputResolver.Clean(old) || newTurbo != oldTurbo) mism++;
        }
        Check(mism == 0, $"default controller bindings = original XInput mapping (D-pad / left stick past 16000, A, B/X, Back, Start, Y / RB turbo): {mism} mismatches");
        // XInput slot n -> player n+1 for every combination of connected slots, as before
        int bad = 0;
        for (int mask = 0; mask < 16; mask++)
        {
            var pads = new List<PadInfo>();
            for (int s = 0; s < 4; s++) if ((mask >> s & 1) != 0) pads.Add(new PadInfo("xinput:" + s, "xinput", "x" + s));
            pads.Reverse(); // order must not matter
            var a = PadAssigner.Assign(pads, map);
            for (int s = 0; s < 4; s++)
            {
                bool want = (mask >> s & 1) != 0;
                bool got = a[s].Length == 1 && pads[a[s][0]].Id == "xinput:" + s;
                if (want != got || (!want && a[s].Length != 0)) bad++;
            }
        }
        Check(bad == 0, $"default assignment: XInput controller n drives player n+1 for all 16 slot combinations ({bad} wrong)");
    }

    static void DefaultHotkeys()
    {
        var r = new InputResolver(InputMap.Defaults());
        void Key(int vk, int mods, Hotkey? want, bool powerPad = false)
        {
            int h = r.MatchKey(vk, mods, powerPad);
            Check(want == null ? h < 0 : h == (int)want, $"key {Bind.Key(vk, mods).Display}{(powerPad ? " (Power Pad)" : "")} -> {(want?.ToString() ?? "nothing")}, got {(h < 0 ? "nothing" : ((Hotkey)h).ToString())}");
        }
        Key('P', 0, Hotkey.Pause); Key(Vk.Oem5, 0, Hotkey.ToggleSlowMotion); Key(Vk.Oemtilde, 0, Hotkey.ToggleFastForward); Key(Vk.Tab, Bind.ModShift, Hotkey.ToggleFastForward);
        for (int i = 0; i < 10; i++) Key(Vk.D0 + i, 0, Hotkey.Slot0 + i);
        Key(0x77, 0, Hotkey.NextSlot); Key(0x7A, 0, Hotkey.Fullscreen); Key(Vk.Return, Bind.ModAlt, Hotkey.Fullscreen); Key(0x7B, 0, Hotkey.Screenshot); Key(0x7B, Bind.ModShift, Hotkey.ScreenshotFiltered);
        Key(0x74, 0, Hotkey.SaveState); Key(0x76, 0, Hotkey.LoadState); Key(0x75, 0, Hotkey.FrameAdvance); Key('R', Bind.ModCtrl, Hotkey.Reset); Key(0x78, 0, Hotkey.SwitchDiskSide);
        Key('R', 0, null); Key(Vk.Return, 0, null); Key('X', 0, null); Key(Vk.Tab, 0, null); // Tab alone is the held fast forward, not a key event
        Key('1', 0, null, true); Key('4', 0, null, true); // Power Pad mat keys
        var k = new FakeKeys();
        Check(r.Held(Hotkey.FastForward, k.Set(Vk.Tab), 0, false) && r.Held(Hotkey.FastForward, k.Set(Vk.Tab, Vk.Shift), 0, false), "Tab held = fast forward");
        Check(!r.Held(Hotkey.FastForward, null, 0, false), "held hotkeys need the window in front");
        Check(r.Held(Hotkey.Rewind, k.Set(Vk.Back), 0, false), "Backspace held = rewind");
        Check(r.Held(Hotkey.VsCoin1, k.Set(0x71), 0, false) && r.Held(Hotkey.VsCoin2, k.Set(0x72), 0, false) && r.Held(Hotkey.VsService, k.Set(0x73), 0, false), "F2 / F3 / F4 = Vs. coins / service");
        Check(r.Held(Hotkey.Microphone, k.Set('M'), 0, false), "M = microphone");
        Check(!r.HasPadHotkeys, "no controller hotkeys by default (the UI timer stays off)");
        var m = InputMap.Defaults();
        Check(m.HotkeyText(Hotkey.Fullscreen) == "F11 / Alt+Enter" && m.HotkeyText(Hotkey.ToggleFastForward) == "` / Shift+Tab", "menu texts: " + m.HotkeyText(Hotkey.Fullscreen) + ", " + m.HotkeyText(Hotkey.ToggleFastForward));
        Check(m.ButtonText(0, NesButton.TurboA) == "S, Pad Y" && m.ButtonText(1, NesButton.TurboB) == "Pad RB", "turbo menu text: " + m.ButtonText(0, NesButton.TurboA) + " | " + m.ButtonText(1, NesButton.TurboB));
        // edges: controller hotkeys
        m.Hotkeys[(int)Hotkey.Pause, 0] = Bind.Pad(PadElem.RB);
        m.Hotkeys[(int)Hotkey.SaveState, 0] = Bind.Pad(PadElem.Back, PadElem.RB);
        m.Hotkeys[(int)Hotkey.FastForward, 0] = Bind.Pad(PadElem.RT);
        r = new InputResolver(m);
        ulong rb = 1UL << PadElem.RB, back = 1UL << PadElem.Back;
        Check(r.HasPadHotkeys, "controller hotkeys present");
        Check(r.PadEdges(0, rb) == UInt128.One << (int)Hotkey.Pause, "RB press fires pause");
        Check(r.PadEdges(rb, rb) == 0, "held RB does not repeat");
        Check(r.PadEdges(back, back | rb) == UInt128.One << (int)Hotkey.SaveState, "Back+RB fires save state only (combo suppresses the RB hotkey)");
        Check(r.Held(Hotkey.FastForward, null, 1UL << PadElem.RT, false), "RT held = fast forward (controller, window not in front)");
        Check(r.PadEdges(0, 1UL << PadElem.RT) == 0, "held hotkeys never fire as edges");
        // the last hotkey that fires on a press (held ones, the arcade switches at the end, never fire as edges)
        var last = (Hotkey)(InputMap.HotkeyCount - 1);
        while (InputMap.IsHeld(last)) last--;
        var lastHeld = (Hotkey)(InputMap.HotkeyCount - 1);
        var mHeld = InputMap.Defaults();
        mHeld.Hotkeys[(int)lastHeld, 0] = Bind.Pad(PadElem.LB);
        var rHeld = new InputResolver(mHeld);
        Check(InputMap.IsHeld(lastHeld) && rHeld.Held(lastHeld, null, 1UL << PadElem.LB, false) && rHeld.PadEdges(0, 1UL << PadElem.LB) == 0,
            $"the last hotkey ({InputMap.HotkeyName(lastHeld)}, number {(int)lastHeld}) is held from a controller, never an edge");
        var mLast = InputMap.Defaults();
        mLast.Hotkeys[(int)last, 0] = Bind.Pad(PadElem.LB);
        var rLast = new InputResolver(mLast);
        Check(rLast.PadEdges(0, 1UL << PadElem.LB) == UInt128.One << (int)last,
            $"the last hotkey ({InputMap.HotkeyName(last)}, number {(int)last}) fires from a controller and no other");
    }

    static void TextRoundTrip()
    {
        int bad = 0;
        for (int vk = 1; vk < 256; vk++)
            foreach (int mods in new[] { 0, 1, 2, 4, 7 })
            {
                var b = Bind.Key(vk, mods);
                if (Bind.Parse(b.ToString()) != b) { bad++; if (bad < 5) Console.WriteLine("  key round trip: " + b + " -> " + Bind.Parse(b.ToString())); }
            }
        for (int e = 0; e < PadElem.Count; e++)
            for (int f = -1; f < PadElem.Count; f += 7)
            {
                var b = Bind.Pad(e, f);
                if (Bind.Parse(b.ToString()) != b) { bad++; if (bad < 5) Console.WriteLine("  pad round trip: " + b); }
            }
        Check(bad == 0, $"binding text round trip (every key x modifiers, pad elements and combos): {bad} bad");
        Check(Bind.Parse("Ctrl+Num+") == Bind.Key(0x6B, Bind.ModCtrl), "Ctrl+Num+ parses");
        Check(Bind.Parse("shift+f12") == Bind.Key(0x7B, Bind.ModShift), "case-insensitive");
        Check(Bind.Parse("Mouse Left").IsMouse && Bind.Parse("Pad Back+RB").IsCombo, "mouse / combo parse");
        Check(Bind.Parse("nonsense").IsNone && Bind.Parse("Pad Nope").IsNone && Bind.Parse("Pad A+B+X").IsNone && Bind.Parse("").IsNone, "garbage parses to unbound");
    }

    static InputMap Custom()
    {
        var m = InputMap.Defaults();
        m.Player[0].Controller = @"hid:\\?\hid#vid_054c&pid_09cc&mi_03#8&1a2b3c&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        m.Player[0].ControllerName = "DualShock 4 - Wireless Controller";
        m.Player[1].Keyboard = 2;
        m.Player[1].Controller = "";
        m.Player[2].Controller = "xinput:3";
        m.Keyboard[0][(int)NesButton.A, 1] = Bind.Key(Vk.LButton);
        m.Keyboard[0][(int)NesButton.Select, 1] = default; // cleared
        m.Keyboard[1][(int)NesButton.Start, 0] = Bind.Key(Vk.Return);
        m.Player[3].Pad[(int)NesButton.A, 0] = Bind.Pad(PadElem.ExtraBase + 4);
        m.Player[3].Pad[(int)NesButton.B, 1] = Bind.Pad(PadElem.LT);
        m.Hotkeys[(int)Hotkey.Pause, 1] = Bind.Pad(PadElem.Back, PadElem.RB);
        m.Hotkeys[(int)Hotkey.Rewind, 0] = default;
        m.Hotkeys[(int)Hotkey.PreviousSlot, 0] = Bind.Key(0x77, Bind.ModShift);
        m.StickThreshold = 9000;
        m.BackgroundControllers = true;
        m.PlayerLights = false;
        return m;
    }

    static bool Same(InputMap a, InputMap b)
    {
        if (a.StickThreshold != b.StickThreshold || a.BackgroundControllers != b.BackgroundControllers || a.PlayerLights != b.PlayerLights) return false;
        for (int p = 0; p < 4; p++)
        {
            var x = a.Player[p]; var y = b.Player[p];
            if (x.Keyboard != y.Keyboard || x.Controller != y.Controller || x.ControllerName != y.ControllerName) return false;
            if (!x.Pad.Cast<Bind>().SequenceEqual(y.Pad.Cast<Bind>())) return false;
        }
        for (int k = 0; k < 2; k++) if (!a.Keyboard[k].Cast<Bind>().SequenceEqual(b.Keyboard[k].Cast<Bind>())) return false;
        return a.Hotkeys.Cast<Bind>().SequenceEqual(b.Hotkeys.Cast<Bind>());
    }

    static void SettingsRoundTrip()
    {
        var m = Custom();
        var json = JsonSerializer.Serialize(m.ToSettings(), Settings.JsonOptions);
        var back = InputMap.FromSettings(JsonSerializer.Deserialize<InputMapSettings>(json));
        Check(Same(m, back), "InputMap -> json -> InputMap");
        Check(Same(InputMap.Defaults(), InputMap.FromSettings(JsonSerializer.Deserialize<InputMapSettings>(JsonSerializer.Serialize(InputMap.Defaults().ToSettings())))), "defaults round trip");
        Check(json.Contains("\"Pad Back+RB\"") && json.Contains("\"Mouse Left\"") && json.Contains("\"Shift+F8\""), "readable binding text in settings.json");

        string dir = Path.Combine(Path.GetTempPath(), "nesinputmap_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string? oldDir = Settings.TestDir;
        try
        {
            Settings.TestDir = dir;
            // a settings.json from before remapping existed
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"RecentFiles\":[\"C:\\\\x.nes\"],\"Scale\":4,\"Port1\":0,\"Port2\":1,\"FourScore\":false,\"TurboRate\":20}");
            var old = Settings.Load();
            Check(old.Scale == 4 && old.Port2 == 1 && old.TurboRate == 20, "old settings file still loads");
            Check(old.InputMap == null && Same(InputMap.FromSettings(old.InputMap), InputMap.Defaults()), "old settings file -> default (original) bindings");
            // partial map: only one hotkey stored
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"InputMap\":{\"Hotkeys\":{\"Pause\":[\"F1\"],\"Bogus\":[\"X\"]},\"Players\":[{\"Keyboard\":1,\"Controller\":\"any\"}]}}");
            var part = InputMap.FromSettings(Settings.Load().InputMap);
            var want = InputMap.Defaults();
            want.Hotkeys[(int)Hotkey.Pause, 0] = Bind.Key(0x70); want.Hotkeys[(int)Hotkey.Pause, 1] = default;
            Check(Same(part, want), "partial map: missing entries keep their defaults, unknown names ignored");
            // full Settings save / load
            var s = new Settings { InputMap = m.ToSettings() };
            s.Save();
            var loaded = Settings.Load();
            Check(loaded.InputMap != null && Same(InputMap.FromSettings(loaded.InputMap), m), "Settings.Save / Load keeps the bindings");
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"InputMap\":{\"StickThreshold\":99999,\"Players\":[{\"Keyboard\":7,\"Controller\":null}]}}");
            var clamped = InputMap.FromSettings(Settings.Load().InputMap);
            Check(clamped.StickThreshold == 32000 && clamped.Player[0].Keyboard == 2 && clamped.Player[0].Controller.Length == 0, "out of range values clamped");
        }
        finally { Settings.TestDir = oldDir; try { Directory.Delete(dir, true); } catch { } }
    }

    static void Conflicts()
    {
        var m = InputMap.Defaults();
        var all = InputConflicts.All(m);
        Check(all.Count == 0, "defaults have no conflicts: " + string.Join("; ", all));
        m.Player[1].Keyboard = 2; // profile 2 (W/A/S/D) next to profile 1 (turbo S/A)
        all = InputConflicts.All(m);
        // S / A: keyboard 1's turbo keys (and the Super NES's X / Y on them), Q / W: its Super NES L / R and PlayStation L1 / R1,
        // E / Q: its Jissen Mahjong E and Kan (used only while that controller is plugged in)
        Check(all.Count == 10 && all.All(c => c.StartsWith("S:") || c.StartsWith("A:") || c.StartsWith("Q:") || c.StartsWith("W:") || c.StartsWith("E: Keyboard 1: Mahjong")),
            "keyboard 2 in use: S, A, Q, W and E collide with keyboard 1's turbo, Super NES, PlayStation and Jissen Mahjong keys: " + string.Join("; ", all));
        m = InputMap.Defaults();
        var t = new BindTarget(BindTarget.Keyboard1, (int)NesButton.B, 0);
        var uses = InputConflicts.UsesOf(m, t, Bind.Key('X'));
        Check(uses.Count == 1 && uses[0] == "Keyboard 1: A", "capturing X for B reports keyboard 1 A: " + string.Join(", ", uses));
        uses = InputConflicts.UsesOf(m, t, Bind.Key('Z'));
        Check(uses.Count == 0, "rebinding the same key in place is no conflict");
        uses = InputConflicts.UsesOf(m, t, Bind.Key('P'));
        Check(uses.SequenceEqual(new[] { "Hotkey: Pause / resume" }), "game key P collides with the Pause hotkey: " + string.Join(", ", uses));
        uses = InputConflicts.UsesOf(m, t, Bind.Key('R'));
        Check(uses.Count == 0, "game key R does not collide with Ctrl+R");
        var ht = new BindTarget(BindTarget.HotkeyTable, (int)Hotkey.Pause, 1);
        Check(InputConflicts.UsesOf(m, ht, Bind.Key(0x74)).SequenceEqual(new[] { "Hotkey: Save state" }), "hotkey F5 collides with Save state");
        Check(InputConflicts.UsesOf(m, ht, Bind.Key('O', Bind.ModCtrl)).Single().Contains("Open game"), "Ctrl+O is reserved");
        Check(InputConflicts.UsesOf(m, ht, Bind.Key('X')).SequenceEqual(new[] { "Keyboard 1: A", "Keyboard 1: Super NES A" }), "hotkey X collides with keyboard 1 A (NES and Super NES)");
        Check(InputConflicts.UsesOf(m, ht, Bind.Key('X', Bind.ModCtrl)).Count == 0, "hotkey Ctrl+X does not");
        var pt = new BindTarget(BindTarget.Pad1, (int)NesButton.Start, 1);
        Check(InputConflicts.UsesOf(m, pt, Bind.Pad(PadElem.A)).SequenceEqual(new[] { "Player 1 controller: A", "Player 1 controller: Super NES B" }),
            "same controller element twice for one player collides: " + string.Join(", ", InputConflicts.UsesOf(m, pt, Bind.Pad(PadElem.A))));
        Check(InputConflicts.UsesOf(m, ht, Bind.Pad(PadElem.Start)).Count == InputMap.Players, "a single controller hotkey on Start collides with every player's Start (all eight)");
        Check(InputConflicts.UsesOf(m, ht, Bind.Pad(PadElem.Back, PadElem.RB)).Count == 0, "a combo hotkey does not collide with game buttons");
        {
            var mp = InputMap.Defaults();
            for (int p = 0; p < InputMap.Players; p++) mp.Player[p].Pad[(int)NesButton.PsL3, 0] = default; // LS free: the PlayStation's L3 has it by default
            mp.Player[0].Pad[(int)NesButton.B, 1] = Bind.Pad(PadElem.LS);
            for (int p = 1; p < 4; p++) mp.Player[p].Pad[(int)NesButton.TurboB, 0] = Bind.Pad(PadElem.LS);
            var one = new bool[InputMap.Players]; one[0] = true; // players 1-8: only player 1 has a controller
            Check(InputConflicts.UsesOf(mp, ht, Bind.Pad(PadElem.LS), one).SequenceEqual(new[] { "Player 1 controller: B" }), "LS hotkey with one controller: only player 1 is reported");
            Check(InputConflicts.UsesOf(mp, ht, Bind.Pad(PadElem.LS), [false, true, false, false, false, false, false, false]).Count == 2, "LS hotkey: a connected player 2 is reported too");
            mp.Player[0].Controller = "";
            Check(InputConflicts.UsesOf(mp, ht, Bind.Pad(PadElem.LS), one).Count == 0, "player set to no controller is never reported");
            Check(InputConflicts.All(mp, padPlayers: one).Count == 0, "no clash list for unused players 2-8");
        }
        Check(InputConflicts.UsesOf(m, new BindTarget(BindTarget.Keyboard2, 0, 0), Bind.Key('X')).Count == 0, "keyboard 2 unused: no collision with keyboard 1");
    }

    static void Capture()
    {
        var k = new FakeKeys();
        ulong[] none = { 0, 0 };
        // the click that started the capture is ignored; X binds
        k.Set(Vk.LButton);
        var c = new CaptureTracker(CaptureTracker.Mode.Keyboard, k, none);
        Check(c.Feed(k, none, true) == CaptureTracker.State.Pending, "held mouse button at start ignored");
        k.Set(); c.Feed(k, none, true);
        k.Set('X');
        Check(c.Feed(k, none, true) == CaptureTracker.State.Done && c.Bind == Bind.Key('X'), "key X captured");
        // mouse button only over the target
        c = new CaptureTracker(CaptureTracker.Mode.Keyboard, k.Set(), none);
        k.Set(Vk.RButton);
        Check(c.Feed(k, none, false) == CaptureTracker.State.Pending, "mouse button away from the binding ignored");
        Check(c.Feed(k, none, true) == CaptureTracker.State.Done && c.Bind == Bind.Key(Vk.RButton), "mouse button over the binding captured");
        // Esc / Delete
        c = new CaptureTracker(CaptureTracker.Mode.Keyboard, k.Set(), none);
        Check(c.Feed(k.Set(Vk.Escape), none, false) == CaptureTracker.State.Cancelled, "Esc cancels");
        c = new CaptureTracker(CaptureTracker.Mode.Pad, k.Set(), none);
        Check(c.Feed(k.Set(Vk.Delete), none, false) == CaptureTracker.State.Cleared, "Delete clears");
        // Esc held when capture started (it opened nothing) is not a cancel until pressed again
        c = new CaptureTracker(CaptureTracker.Mode.Keyboard, k.Set(Vk.Escape), none);
        Check(c.Feed(k, none, false) == CaptureTracker.State.Pending, "Esc held at start ignored");
        // game keys: a modifier binds by itself (Right Shift = Select)
        c = new CaptureTracker(CaptureTracker.Mode.Keyboard, k.Set(), none);
        Check(c.Feed(k.Set(Vk.Shift, Vk.RShift), none, false) == CaptureTracker.State.Done && c.Bind == Bind.Key(Vk.RShift), "Right Shift captured as a game key");
        // hotkeys: Shift+F12; a modifier alone binds on release
        c = new CaptureTracker(CaptureTracker.Mode.Hotkey, k.Set(), none);
        Check(c.Feed(k.Set(Vk.Shift, Vk.LShift), none, false) == CaptureTracker.State.Pending, "hotkey: modifier waits");
        Check(c.Feed(k.Set(Vk.Shift, Vk.LShift, 0x7B), none, false) == CaptureTracker.State.Done && c.Bind == Bind.Key(0x7B, Bind.ModShift), "hotkey Shift+F12");
        c = new CaptureTracker(CaptureTracker.Mode.Hotkey, k.Set(), none);
        c.Feed(k.Set(Vk.Control, Vk.RControl), none, false);
        Check(c.Feed(k.Set(), none, false) == CaptureTracker.State.Done && c.Bind == Bind.Key(Vk.RControl), "hotkey: Right Ctrl alone");
        // controller: held element at start ignored, new one binds, pad index reported
        ulong a = 1UL << PadElem.A, rb = 1UL << PadElem.RB, back = 1UL << PadElem.Back, lstick = 1UL << PadElem.LStickLeft;
        c = new CaptureTracker(CaptureTracker.Mode.Pad, k.Set(), new[] { 0UL, lstick });
        Check(c.Feed(k, new[] { 0UL, lstick }, false) == CaptureTracker.State.Pending, "resting / held stick at start ignored");
        Check(c.Feed(k, new[] { 0UL, lstick | a }, false) == CaptureTracker.State.Done && c.Bind == Bind.Pad(PadElem.A) && c.PadIndex == 1, "pad A captured on pad 2");
        c = new CaptureTracker(CaptureTracker.Mode.Pad, k.Set(), none);
        Check(c.Feed(k.Set('X'), none, false) == CaptureTracker.State.Pending, "controller column ignores keys");
        c = new CaptureTracker(CaptureTracker.Mode.Keyboard, k.Set(), none);
        Check(c.Feed(k.Set(), new[] { a, 0UL }, false) == CaptureTracker.State.Pending, "keyboard column ignores controllers");
        // hotkey combo vs single
        c = new CaptureTracker(CaptureTracker.Mode.Hotkey, k.Set(), none);
        c.Feed(k, new[] { back, 0UL }, false);
        Check(c.Feed(k, new[] { back | rb, 0UL }, false) == CaptureTracker.State.Done && c.Bind == Bind.Pad(PadElem.Back, PadElem.RB), "hotkey combo Back+RB");
        c = new CaptureTracker(CaptureTracker.Mode.Hotkey, k.Set(), none);
        c.Feed(k, new[] { 0UL, rb }, false);
        Check(c.Feed(k, new[] { 0UL, 0UL }, false) == CaptureTracker.State.Done && c.Bind == Bind.Pad(PadElem.RB) && c.PadIndex == 1, "hotkey single RB on release");
        // player detect: the next key or controller button
        c = new CaptureTracker(CaptureTracker.Mode.AnyDevice, k.Set(), none);
        Check(c.Feed(k.Set(Vk.LButton), none, true) == CaptureTracker.State.Pending, "detect ignores the mouse");
        Check(c.Feed(k.Set(), new[] { 0UL, a }, false) == CaptureTracker.State.Done && c.PadIndex == 1, "detect: controller 2");
    }

    static void Assignment()
    {
        const string A = @"hid:\\?\hid#vid_054c&pid_09cc#7&aaaa&0&0000#{x}", B = @"hid:\\?\hid#vid_054c&pid_09cc#7&bbbb&0&0000#{x}", A2 = @"hid:\\?\hid#vid_054c&pid_09cc#7&cccc&0&0000#{x}";
        const string Sw = @"hid:\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002057e_pid&2009#9&zzz&0&0000#{x}";
        PadInfo P(string id) => new(id, PadAssigner.TypeOfId(id), id);
        Check(PadAssigner.TypeOfId(A) == "hid:054c:09cc" && PadAssigner.TypeOfId(Sw) == "hid:057e:2009" && PadAssigner.TypeOfId("xinput:2") == "xinput", "type keys (USB and Bluetooth paths): " + PadAssigner.TypeOfId(Sw));
        var m = InputMap.Defaults();
        m.Player[0].Controller = B; m.Player[1].Controller = A;
        string? Owner(int[][] asg, List<PadInfo> pads, int p) => asg[p].Length == 0 ? null : pads[asg[p][0]].Id;
        var pads = new List<PadInfo> { P("xinput:0"), P(A), P(B) };
        var asg = PadAssigner.Assign(pads, m);
        Check(Owner(asg, pads, 0) == B && Owner(asg, pads, 1) == A && Owner(asg, pads, 2) == "xinput:0" && asg[3].Length == 0, "explicit ids; the free XInput pad goes to the first 'any' player without one (3)");
        Check(asg[0].Length == 1, "player 1 has only its explicit pad");
        pads = new List<PadInfo> { P(B), P(A), P("xinput:0") };
        asg = PadAssigner.Assign(pads, m);
        Check(Owner(asg, pads, 0) == B && Owner(asg, pads, 1) == A, "reordered device list: same players");
        // B unplugged: player 1 has nothing (A belongs to player 2); XInput 0 still with nobody named -> leftover to the first 'any' player (3)
        pads = new List<PadInfo> { P(A), P("xinput:0") };
        asg = PadAssigner.Assign(pads, m);
        Check(asg[0].Length == 0 && Owner(asg, pads, 1) == A, "disconnected explicit pad: player keeps waiting, the other pad stays with player 2");
        Check(Owner(asg, pads, 2) == "xinput:0", "an 'any' player gets the free pad");
        // B re-plugged into another port (new id, same type): stands in for B
        pads = new List<PadInfo> { P(A2), P(A) };
        asg = PadAssigner.Assign(pads, m);
        Check(Owner(asg, pads, 0) == A2 && Owner(asg, pads, 1) == A, "same pad in another port (new id, same type) returns to player 1");
        // B back with its own id: exact match wins over the stand-in
        pads = new List<PadInfo> { P(A2), P(A), P(B) };
        asg = PadAssigner.Assign(pads, m);
        Check(Owner(asg, pads, 0) == B && Owner(asg, pads, 1) == A && Owner(asg, pads, 2) == A2, "exact id wins; the extra pad goes to an 'any' player");
        // 'any' dealing: XInput slot first, then others in order, leftovers to the first 'any' player
        m = InputMap.Defaults();
        pads = new List<PadInfo> { P(Sw), P("xinput:1"), P(A), P(B), P(A2) };
        asg = PadAssigner.Assign(pads, m);
        Check(Owner(asg, pads, 1) == "xinput:1" && Owner(asg, pads, 0) == Sw && Owner(asg, pads, 2) == A && Owner(asg, pads, 3) == B, "any: XInput 2 -> player 2, others dealt in order");
        Check(asg[4].Length == 1 && pads[asg[4][0]].Id == A2, "the fifth pad drives player 5");
        pads = [.. Enumerable.Range(0, 9).Select(i => P("hid:pad" + i))];
        asg = PadAssigner.Assign(pads, m);
        Check(asg[0].Length == 2 && pads[asg[0][1]].Id == "hid:pad8", "a ninth pad, past the eight players, also drives the first 'any' player");
        for (int o = 1; o < InputMap.Players; o++) m.Player[o].Controller = "";
        pads = new List<PadInfo> { P(A), P(B) };
        asg = PadAssigner.Assign(pads, m);
        Check(asg[0].Length == 2 && asg[1].Length == 0, "single 'any' player takes every unassigned pad");
        // hot-plug order changes do not move explicit pads; Resolve uses the player's pads only
        m = InputMap.Defaults();
        m.Player[0].Controller = A; m.Player[1].Controller = B;
        var r = new InputResolver(m);
        pads = new List<PadInfo> { P(B), P(A) };
        asg = PadAssigner.Assign(pads, m);
        ulong[] masks = { 1UL << PadElem.A, 0 }; // A button on pad B
        int Pl(int p) { ulong x = 0; foreach (int i in asg[p]) x |= masks[i]; return r.Resolve(p, null, x, false); }
        Check((Pl(1) & Controller.A) != 0 && Pl(0) == 0, "button on pad B reaches player 2 only");
        m.Player[0].Controller = "";
        Check(PadAssigner.Assign(pads, m)[0].Length == 0, "player with 'None' gets no controller");
    }

    static void Hid()
    {
        uint U = 1u << PadElem.DUp, R = 1u << PadElem.DRight, D = 1u << PadElem.DDown, L = 1u << PadElem.DLeft;
        Check(HidLayout.HatButtons(0, 0, 7) == U && HidLayout.HatButtons(1, 0, 7) == (U | R) && HidLayout.HatButtons(4, 0, 7) == D && HidLayout.HatButtons(7, 0, 7) == (L | U), "8-way hat");
        Check(HidLayout.HatButtons(8, 0, 7) == 0 && HidLayout.HatButtons(15, 0, 7) == 0, "hat null state = centred");
        Check(HidLayout.HatButtons(1, 1, 8) == U && HidLayout.HatButtons(3, 0, 3) == L, "hat with offset / 4-way hat");
        Check(HidLayout.Normalize(0, 0, 255, false, false) == -32768 && HidLayout.Normalize(255, 0, 255, false, false) == 32767, "axis range");
        Check(HidLayout.Normalize(0, 0, 255, true, false) == 32767 && HidLayout.Normalize(255, 0, 255, true, false) == -32768, "Y axis inverted (HID down = positive)");
        Check(Math.Abs(HidLayout.Normalize(128, 0, 255, false, false)) < 300 && HidLayout.Normalize(0, 0, 255, false, true) == 0 && HidLayout.Normalize(255, 0, 255, false, true) == 32767, "centre / trigger range");
        Check(HidLayout.AxisFor(HidLayout.UsageRx, true, true, true, true, out _, out bool trig) == PadElem.AxLT && trig, "DualShock 4: Rx = left trigger");
        Check(HidLayout.AxisFor(HidLayout.UsageRz, true, true, true, true, out bool inv, out _) == PadElem.AxRY && inv, "Rz = right stick Y");
        Check(HidLayout.AxisFor(HidLayout.UsageRx, false, false, true, true, out _, out trig) == PadElem.AxRX && !trig, "4-axis pad: Rx/Ry = right stick");
        Check(HidLayout.ButtonMap(0x054C, 0x09CC)[1] == PadElem.A && HidLayout.ButtonMap(0x054C, 0x09CC)[0] == PadElem.X && HidLayout.ButtonMap(0x054C, 0x09CC)[9] == PadElem.Start, "DualShock 4: Cross = A (bottom), Square = X, Options = Start");
        Check(HidLayout.ButtonMap(0x057E, 0x2009)[0] == PadElem.A && HidLayout.ButtonMap(0x057E, 0x2009)[8] == PadElem.Back, "Switch Pro: bottom button = A, Minus = Back");
        Check(HidLayout.ButtonMap(0x1234, 0x5678)[6] == PadElem.ExtraBase + 6 && HidLayout.ButtonMap(0x1234, 0x5678)[20] == -1, "unnamed buttons = Button n, beyond 16 dropped");
        var s = new PadState { LX = 16001, LY = -16001, LT = 20000 };
        ulong act = s.Active(16000);
        Check((act >> PadElem.LStickRight & 1) != 0 && (act >> PadElem.LStickDown & 1) != 0 && (act >> PadElem.LT & 1) != 0 && (act >> PadElem.LStickLeft & 1) == 0, "stick / trigger directions past the threshold");
        Check(new PadState { LX = 16000 }.Active(16000) == 0, "exactly at the threshold is not pressed (as before: > 16000)");
    }

    // ---------------------------------------------------------------- shoulder roles
    /// <summary>The shoulder buttons' roles (InputMap.UpperShoulders / LowerShoulders, InputResolver.Shoulders): LT / RT rewind and
    /// fast-forward by default where the console reads no L / R; a button a console reads (the NES's turbo B on RB, the Super NES's
    /// L / R) or a hotkey keeps its binding; the roles survive settings.json, and files without them get the defaults.</summary>
    static void Shoulders()
    {
        var nes = NesCore.Systems.ConsoleSystem.Nes;
        var snes = NesCore.Systems.ConsoleSystem.SuperNes;
        ulong B(int e) => 1UL << e;
        var d = new InputResolver(InputMap.Defaults());
        var m = d.Shoulders(nes);
        Check(m.Rewind == B(PadElem.LT) && m.FastForward == B(PadElem.RT) && m.Save == 0 && m.Load == 0, "NES: LT rewinds, RT fast-forwards by default; LB / RB do nothing");
        var s = d.Shoulders(snes);
        Check(s.Rewind == 0 && s.FastForward == 0 && s.Save == 0 && s.Load == 0, "Super NES: its L / R keep LB / LT and RB / RT");
        Check(d.Shoulders(NesCore.Systems.ConsoleSystem.GameBoyAdvance).Rewind == 0 && d.Shoulders(NesCore.Systems.ConsoleSystem.MasterSystem).Rewind == B(PadElem.LT),
            "GBA reads L / R (no role); the Master System does not (LT rewinds)");
        var up = InputMap.Defaults();
        up.UpperShoulders = ShoulderRole.SaveLoadState;
        up.LowerShoulders = ShoulderRole.None;
        var u = new InputResolver(up).Shoulders(nes);
        Check(u.Load == B(PadElem.LB) && u.Save == 0 && u.Rewind == 0 && u.FastForward == 0, "LB / RB save / load: LB loads, RB stays the NES's turbo B");
        var hot = InputMap.Defaults();
        hot.Hotkeys[(int)Hotkey.Screenshot, 1] = Bind.Pad(PadElem.LT);
        var h = new InputResolver(hot).Shoulders(nes);
        Check(h.Rewind == 0 && h.FastForward == B(PadElem.RT), "a hotkey on LT keeps it: no rewind there");
        var bound = InputMap.Defaults();
        bound.Player[1].Pad[(int)NesButton.A, 1] = Bind.Pad(PadElem.RT);
        Check(new InputResolver(bound).Shoulders(nes).FastForward == 0, "a NES button bound to RT for any player keeps it");
        var nopad = InputMap.Defaults();
        foreach (var p in nopad.Player) p.Controller = "";
        Check(new InputResolver(nopad).Shoulders(nes).Rewind == B(PadElem.LT), "players without a controller do not count");
        Check(d.Shoulders(nes) == m && d.Shoulders(snes) == s, "asking again gives the same answer (cached per console)");
        // settings.json
        var rt = InputMap.Defaults();
        rt.UpperShoulders = ShoulderRole.RewindFastForward; rt.LowerShoulders = ShoulderRole.SaveLoadState;
        var back = InputMap.FromSettings(JsonSerializer.Deserialize<InputMapSettings>(JsonSerializer.Serialize(rt.ToSettings())));
        Check(back.UpperShoulders == ShoulderRole.RewindFastForward && back.LowerShoulders == ShoulderRole.SaveLoadState && rt.Clone().LowerShoulders == ShoulderRole.SaveLoadState,
            "shoulder roles survive settings.json and Clone");
        var old = InputMap.FromSettings(JsonSerializer.Deserialize<InputMapSettings>("{\"StickThreshold\":16000}"));
        Check(old.UpperShoulders == ShoulderRole.None && old.LowerShoulders == ShoulderRole.RewindFastForward, "a settings file without them: LB / RB nothing, LT / RT rewind / fast-forward");
        var junk = InputMap.FromSettings(new InputMapSettings { UpperShoulders = "9", LowerShoulders = "Nonsense" });
        Check(junk.UpperShoulders == ShoulderRole.None && junk.LowerShoulders == ShoulderRole.RewindFastForward, "unknown role names keep the defaults");
        Check(!d.HasPadHotkeys && new InputResolver(up).HasPadHotkeys, "the UI polls controllers for hotkeys when a shoulder saves / loads");
    }

    static void NoAllocation()
    {
        var r = new InputResolver(InputMap.Defaults());
        var k = new FakeKeys().Set('X', Vk.Up);
        int sink = 0;
        for (int i = 0; i < 1000; i++) sink += r.Resolve(i & 3, k, (ulong)i, (i & 8) != 0) + (r.Held(Hotkey.FastForward, k, (ulong)i, false) ? 1 : 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100000; i++)
        {
            var st = new PadState { Buttons = (uint)i, LX = i - 50000 };
            sink += r.Resolve(i & 3, k, st.Active(16000), (i & 8) != 0) + InputResolver.Clean(i) + (r.Held(Hotkey.Rewind, k, (ulong)i, false) ? 1 : 0);
            sink += (int)(ulong)r.PadEdges((ulong)i, (ulong)(i + 1));
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(bytes == 0, $"resolving 100000 frames allocates nothing ({bytes} bytes; sink {sink & 1})");
    }
}
