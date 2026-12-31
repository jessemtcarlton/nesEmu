using NesAndroid;
using NesCore;

/// <summary>
/// Android controller mapping (src/NesAndroid/InputMap.cs, compiled in): defaults == the old fixed behaviour, migration of
/// old map{p}_{i} preferences, multi-binding, combo hotkeys, player assignment by descriptor across reorder / hot-plug,
/// keyboards, dead zone, capture and serialization.
/// </summary>
static class AndroidInputTest
{
    sealed class Store : IInputStore
    {
        public readonly Dictionary<string, object> D = new();
        public bool Contains(string key) => D.ContainsKey(key);
        public string? GetString(string key) => D.TryGetValue(key, out var v) ? v as string : null;
        public int GetInt(string key, int def) => D.TryGetValue(key, out var v) && v is int i ? i : def;
        public void PutString(string key, string? value) { if (value == null) D.Remove(key); else D[key] = value; }
        public void Commit() { }
    }

    // ---------------------------------------------------------------- the old resolver (GamepadInput.cs before the rework)
    const int OldRewindBit = 0x100, OldFfBit = 0x200, OldTurboA = 0x400, OldTurboB = 0x800, OldMenu = 0x1000;

    static int OldDefault(int k) => k switch
    {
        AKey.DpadUp => 0, AKey.DpadDown => 1, AKey.DpadLeft => 2, AKey.DpadRight => 3,
        AKey.ButtonB or AKey.ButtonY => 4, AKey.ButtonA or AKey.ButtonX => 5,
        AKey.Select => 6, AKey.Start => 7, AKey.L1 => 8, AKey.Mode => 9, AKey.R1 => 10, _ => -1,
    };

    static int OldResolve(int[] keys, int k)
    {
        if (k == 0) return -1;
        for (int i = 0; i < 13; i++) if (keys[i] == k) return i;
        return OldDefault(k);
    }

    static int OldBit(int a) => a switch
    {
        0 => Controller.Up, 1 => Controller.Down, 2 => Controller.Left, 3 => Controller.Right, 4 => Controller.A, 5 => Controller.B,
        6 => Controller.Select, 7 => Controller.Start, 8 => OldRewindBit, 9 => OldMenu, 10 => OldFfBit, 11 => OldTurboA, 12 => OldTurboB, _ => 0,
    };

    static int OldKeyboardBit(int k) => k switch
    {
        AKey.DpadUp or AKey.W => Controller.Up, AKey.DpadDown or AKey.S => Controller.Down,
        AKey.DpadLeft or AKey.A => Controller.Left, AKey.DpadRight or AKey.D => Controller.Right,
        AKey.X => Controller.A, AKey.Z => Controller.B, AKey.Enter or AKey.NumpadEnter => Controller.Start,
        AKey.ShiftRight or AKey.ShiftLeft or AKey.Space => Controller.Select, _ => 0,
    };

    static void OldBind(int[] keys, int action, int k) { for (int i = 0; i < 13; i++) if (keys[i] == k) keys[i] = 0; keys[action] = k; }

    /// <summary>Everything one held pad key does through the new router, in the old bit layout.</summary>
    static int NewPadPress(InputRouter r, InputDev d, int k, int player)
    {
        int menu = 0;
        r.HotkeyPressed = h => { if (h == HotkeyAction.Menu) menu = OldMenu; };
        r.Input(d, InputRef.Key(k), true);
        var o = r.Output;
        int bits = o[player] | (o.Rewind ? OldRewindBit : 0) | (o.FastForward ? OldFfBit : 0) | menu;
        int t = (o.Turbo >> (player * 2)) & 3;
        if ((t & 1) != 0) bits |= OldTurboA;
        if ((t & 2) != 0) bits |= OldTurboB;
        r.Input(d, InputRef.Key(k), false);
        r.HotkeyPressed = null;
        return bits;
    }

    public static int Run()
    {
        int fail = 0;
        void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} {extra}"); if (!ok) fail++; }

        // ---- defaults == old behaviour (pad keys, keyboard keys, stick / hat)
        {
            // the old resolver had no shoulder roles: L2 / R2 did nothing on the NES (their new default is checked in Shoulders)
            var r = new InputRouter(new InputSettings { LowerShoulders = ShoulderRole.None });
            var pad = r.Device("p5", "descA", "Pad A", DevKind.Pad);
            var kb = r.Device("k1", "kbd", "Keyboard", DevKind.Keyboard);
            int bad = 0, badKb = 0;
            var none = new int[13];
            for (int k = 1; k < 300; k++)
            {
                int ob = OldResolve(none, k) is int a and >= 0 ? OldBit(a) : 0;
                if (NewPadPress(r, pad, k, 0) != ob) bad++;
                int okb = OldKeyboardBit(k);
                r.Input(kb, InputRef.Key(k), true);
                int nkb = r.Output.P1 | (r.Output.FastForward || r.Output.Rewind ? 0x1000 : 0);
                r.Input(kb, InputRef.Key(k), false);
                // the keyboard had no hotkeys before; the default hotkeys are pad buttons, which keyboards do not send
                if (nkb != okb && !(k >= AKey.ButtonA && k <= AKey.Mode)) badKb++;
            }
            Check("defaults: pad keys 1-299 = old resolver", bad == 0, $"({bad} differ)");
            Check("defaults: keyboard keys 1-299 = old fixed keys", badKb == 0, $"({badKb} differ)");
            int Stick(int axis, float v)
            {
                r.Axis(pad, axis, v);
                int b = r.Output.P1;
                r.Axis(pad, axis, 0);
                return b;
            }
            Check("defaults: stick / hat directions (0.5 threshold)",
                Stick(AKey.AxisX, -0.6f) == Controller.Left && Stick(AKey.AxisX, 0.6f) == Controller.Right &&
                Stick(AKey.AxisY, -0.6f) == Controller.Up && Stick(AKey.AxisY, 0.6f) == Controller.Down &&
                Stick(AKey.HatX, -1f) == Controller.Left && Stick(AKey.HatY, 1f) == Controller.Down &&
                Stick(AKey.AxisX, 0.4f) == 0);
            Check("defaults: pad claimed P1, keyboard on P1", r.PadPlayer(pad, false) == 0 && r.KbPlayers(kb).SequenceEqual(new[] { 0 }));
        }

        // ---- migration from v1 preferences (random old maps, compared with the old resolver key by key)
        {
            var rnd = new Random(1234);
            int[] pool = { AKey.ButtonA, AKey.ButtonB, AKey.ButtonX, AKey.ButtonY, AKey.L1, AKey.R1, AKey.L2, AKey.R2, AKey.Select, AKey.Start,
                           AKey.Mode, AKey.ThumbL, AKey.ThumbR, AKey.DpadUp, AKey.DpadDown, AKey.DpadLeft, AKey.DpadRight, AKey.ButtonC, AKey.ButtonZ };
            int mismatches = 0, cases = 0;
            for (int trial = 0; trial < 300; trial++)
            {
                var maps = new int[2][];
                var st = new Store();
                for (int p = 0; p < 2; p++)
                {
                    maps[p] = new int[13];
                    int n = rnd.Next(0, 6);
                    for (int j = 0; j < n; j++)
                    {
                        int act = rnd.Next(13);
                        if (p > 0 && act is 8 or 9 or 10) act = rnd.Next(8); // other players' old hotkeys are global now (checked separately)
                        OldBind(maps[p], act, pool[rnd.Next(pool.Length)]);
                    }
                    for (int i = 0; i < 13; i++) if (maps[p][i] != 0 || rnd.Next(2) == 0) st.D[$"map{p}_{i}"] = maps[p][i];
                }
                var ls = InputSettings.Load(st);
                ls.LowerShoulders = ShoulderRole.None; // compared with the old resolver, which had no shoulder roles
                var r = new InputRouter(ls);
                var p1 = r.Device("p1", "d1", "one", DevKind.Pad);
                var p2 = r.Device("p2", "d2", "two", DevKind.Pad);
                r.Input(p1, InputRef.Key(AKey.ButtonC + 50), true); r.Input(p1, InputRef.Key(AKey.ButtonC + 50), false); // claim P1
                r.Input(p2, InputRef.Key(AKey.ButtonC + 50), true); r.Input(p2, InputRef.Key(AKey.ButtonC + 50), false); // claim P2
                for (int p = 0; p < 2; p++)
                    foreach (int k in pool)
                    {
                        int a = OldResolve(maps[p], k);
                        int ob = a >= 0 ? OldBit(a) : 0;
                        int nb = NewPadPress(r, p == 0 ? p1 : p2, k, p);
                        // hotkeys are global now: P1's map decides which default hotkey keys were taken over,
                        // and a custom hotkey of any player works on every pad. Compare game buttons for P2 only where P1 agrees.
                        int hotMask = OldRewindBit | OldFfBit | OldMenu;
                        if (p == 0) { if (nb != ob) { mismatches++; if (mismatches < 4) Console.WriteLine($"     P1 key {k}: old {ob:X} new {nb:X} map [{string.Join(",", maps[0])}]"); } }
                        else if ((nb & ~hotMask) != (ob & ~hotMask)) { mismatches++; if (mismatches < 4) Console.WriteLine($"     P2 key {k}: old {ob:X} new {nb:X}"); }
                        cases++;
                    }
            }
            Check("migration: random old maps resolve like the old code", mismatches == 0, $"({cases} key checks, {mismatches} differ)");

            var s2 = new Store();
            s2.D["map0_4"] = AKey.ButtonX;   // A = pad X (takes X away from B)
            s2.D["map0_8"] = AKey.L2;        // rewind = L2 (L1 keeps rewinding: defaults stay for unbound keys)
            s2.D["map0_11"] = AKey.R1;       // turbo A = R1 (no more fast forward on R1)
            s2.D["slot0"] = "descB"; s2.D["slot1"] = "descA";
            var set = InputSettings.Load(s2);
            Check("migration: custom key moved from B to A", set.Pad[0][(int)GameAction.A][0].Equals(new Binding(InputRef.Key(AKey.ButtonX)))
                && !set.Pad[0][(int)GameAction.B].Contains(new Binding(InputRef.Key(AKey.ButtonX))));
            Check("migration: hotkeys", set.Hot[(int)HotkeyAction.Rewind].Contains(new Binding(InputRef.Key(AKey.L2)))
                && set.Hot[(int)HotkeyAction.Rewind].Contains(new Binding(InputRef.Key(AKey.L1)))
                && set.Hot[(int)HotkeyAction.FastForward].Count == 0
                && set.Pad[0][(int)GameAction.TurboA].Contains(new Binding(InputRef.Key(AKey.R1))));
            Check("migration: slot descriptors kept", set.Slots[0].PadDesc == "descB" && set.Slots[1].PadDesc == "descA" && !set.Slots[0].Locked);
            // first v2 save materializes the same table; a reload gives the same result
            set.SaveAll(s2);
            var again = InputSettings.Load(s2);
            bool same = true;
            for (int p = 0; p < 4; p++) same &= again.Pad[p].Serialize() == set.Pad[p].Serialize() && again.Kb[p].Serialize() == set.Kb[p].Serialize();
            same &= again.Hot.Serialize() == set.Hot.Serialize();
            Check("v2 save / load round trip", same && s2.GetString("input_v") == "2");
            Check("v2 ignores old map keys once saved", InputSettings.Load(s2).Pad[0].Serialize() == set.Pad[0].Serialize());
        }

        // ---- serialization details
        {
            var t = InputSettings.DefaultPad();
            t.Set((int)GameAction.A, 5, new Binding(InputRef.Axis(AKey.RTrigger, 1)), true);
            var text = t.Serialize();
            var back = BindingTable.Parse(text, InputSettings.DefaultPad());
            Check("table text round trip", back.Serialize() == text, text.Length > 60 ? text[..60] + "…" : text);
            var hot = InputSettings.DefaultHot();
            hot.Set((int)HotkeyAction.Screenshot, 0, new Binding(InputRef.Axis(AKey.AxisY, 1), InputRef.Key(AKey.R1)), false);
            var hb = BindingTable.Parse(hot.Serialize(), InputSettings.DefaultHot());
            Check("combo with an axis part round trip", hb[(int)HotkeyAction.Screenshot][0].Equals(new Binding(InputRef.Key(AKey.R1), InputRef.Axis(AKey.AxisY, 1))),
                hot.Serialize().Split(';').First(x => x.StartsWith("screenshot")));
            var junk = BindingTable.Parse("up=k19,zz,a1-;bogus=k5;b=;start=m1", InputSettings.DefaultPad());
            Check("tolerant parse (junk skipped, missing ids keep defaults, empty = cleared)",
                junk[(int)GameAction.Up].Count == 2 && junk[(int)GameAction.B].Count == 0 && junk[(int)GameAction.Start][0].Parts[0] == InputRef.Mouse(1)
                && junk[(int)GameAction.A].Count == 2);
            var excl = InputSettings.DefaultPad();
            excl.Set((int)GameAction.TurboB, 0, new Binding(InputRef.Key(AKey.ButtonX)), true);
            Check("binding a button to another NES button moves it", excl[(int)GameAction.B].Count == 1 && excl[(int)GameAction.TurboB].Count == 1);
        }

        // ---- multi-binding
        {
            var s = new InputSettings();
            s.Pad[0].Set((int)GameAction.A, 2, new Binding(InputRef.Axis(AKey.RTrigger, 1)), true);
            var r = new InputRouter(s);
            var d = r.Device("p1", "d", "pad", DevKind.Pad);
            r.Input(d, InputRef.Key(AKey.ButtonB), true);
            bool a1 = r.Output.P1 == Controller.A;
            r.Axis(d, AKey.RTrigger, 0.9f);
            r.Input(d, InputRef.Key(AKey.ButtonB), false);
            bool a2 = r.Output.P1 == Controller.A; // still held through the trigger
            r.Axis(d, AKey.RTrigger, 0.1f);
            Check("multi-binding: two inputs for A, either holds it", a1 && a2 && r.Output.P1 == 0);
            s.DeadZone = 0.3f;
            r.Axis(d, AKey.AxisX, 0.35f);
            bool dz = r.Output.P1 == Controller.Right;
            r.Axis(d, AKey.AxisX, 0.2f);
            Check("dead zone setting", dz && r.Output.P1 == 0);
            // trigger resting at -1 is not a press of "LT-"
            var d2 = r.Device("p2", "d2", "pad2", DevKind.Pad);
            int raw = 0;
            r.Raw = (_, _, down) => { if (down) raw++; };
            r.Axis(d2, AKey.LTrigger, -1f);
            r.Axis(d2, AKey.LTrigger, -1f);
            Check("axis resting at -1 is not a press", raw == 0);
            r.Axis(d2, AKey.LTrigger, 1f);
            Check("...but pulling it is", raw == 1);
            r.Raw = null;
            // turbo bits
            s.Pad[0].Set((int)GameAction.TurboB, 0, new Binding(InputRef.Key(AKey.L2)), true);
            r.Input(d, InputRef.Key(AKey.L2), true);
            Check("turbo B on P1", r.Output.Turbo == 2 && r.Output.P1 == 0);
            r.Input(d, InputRef.Key(AKey.L2), false);
        }

        // ---- combo hotkeys
        {
            var s = new InputSettings();
            s.Hot.Set((int)HotkeyAction.Screenshot, 0, new Binding(InputRef.Key(AKey.Select), InputRef.Key(AKey.R1)), false);
            var r = new InputRouter(s);
            var d = r.Device("p1", "d", "pad", DevKind.Pad);
            var fired = new List<HotkeyAction>();
            r.HotkeyPressed = fired.Add;
            r.Input(d, InputRef.Key(AKey.Select), true);
            bool selFirst = r.Output.P1 == Controller.Select;
            r.Input(d, InputRef.Key(AKey.R1), true);
            bool shot = fired.SequenceEqual(new[] { HotkeyAction.Screenshot });
            bool noFf = !r.Output.FastForward; // R1 alone is fast forward, but the longer combo wins
            bool selSup = r.Output.P1 == 0;    // Select taken by the combo
            r.Input(d, InputRef.Key(AKey.R1), false);
            bool stillSup = r.Output.P1 == 0;  // until Select itself is released
            r.Input(d, InputRef.Key(AKey.Select), false);
            r.Input(d, InputRef.Key(AKey.R1), true);
            bool ff = r.Output.FastForward && fired.Count == 1;
            r.Input(d, InputRef.Key(AKey.R1), false);
            Check("combo: Select+R1 screenshot beats R1 fast forward", selFirst && shot && noFf && selSup && stillSup && ff && !r.Output.FastForward);
            // R1 first, then Select: fast forward is running, the combo still fires
            r.Input(d, InputRef.Key(AKey.R1), true);
            r.Input(d, InputRef.Key(AKey.Select), true);
            Check("combo: other press order", fired.Count == 2 && fired[1] == HotkeyAction.Screenshot);
            r.ReleaseAll();
            // hold-type combo
            s.Hot.Set((int)HotkeyAction.Rewind, 0, new Binding(InputRef.Key(AKey.Select), InputRef.Key(AKey.L1)), false);
            s.Hot[(int)HotkeyAction.Rewind].RemoveAll(b => !b.IsCombo);
            r.Input(d, InputRef.Key(AKey.L1), true);
            bool noRw = !r.Output.Rewind;
            r.Input(d, InputRef.Key(AKey.Select), true);
            bool rw = r.Output.Rewind;
            r.Input(d, InputRef.Key(AKey.L1), false);
            Check("combo: hold hotkey active while the combo is held", noRw && rw && !r.Output.Rewind);
            r.ReleaseAll();
            // monitoring (setup screen): no hotkeys
            r.Monitoring = true;
            r.Input(d, InputRef.Key(AKey.Mode), true);
            r.Input(d, InputRef.Key(AKey.Mode), false);
            Check("monitoring: hotkeys do not fire", fired.Count == 2);
            r.Monitoring = false;
            // conflicts
            s.Pad[0].Set((int)GameAction.B, 0, new Binding(InputRef.Key(AKey.R1)), true);
            var c = s.Conflicts(2);
            Check("conflict: hotkey input that is also a game button", c.Any(x => x.Contains("Fast-forward") && x.Contains("P1 B")), string.Join(" | ", c));
            Check("conflict note per hotkey row", s.HotkeyConflict((int)HotkeyAction.FastForward, 2) != null && s.HotkeyConflict((int)HotkeyAction.Screenshot, 2) == null);
        }

        // ---- capture
        {
            var one = new BindCapture(false);
            Check("capture: single = first press", one.Feed(InputRef.Key(AKey.ButtonA), true)?.ToString() == "k96");
            var combo = new BindCapture(true);
            bool a = combo.Feed(InputRef.Key(AKey.ButtonA), false) == null; // release of something held before the capture
            bool b = combo.Feed(InputRef.Key(AKey.Select), true) == null;
            bool c = combo.Feed(InputRef.Key(AKey.R1), true) == null;
            var res = combo.Feed(InputRef.Key(AKey.R1), false);
            Check("capture: combo = everything held until the first release", a && b && c && res != null && res.Equals(new Binding(InputRef.Key(AKey.R1), InputRef.Key(AKey.Select))));
        }

        // ---- player assignment by descriptor: reorder, hot-plug, locks, swap, forget
        {
            var st = new Store();
            var s = new InputSettings();
            var r = new InputRouter(s);
            r.SlotsChanged = () => s.SaveSlots(st);
            void Press(InputDev d) { r.Input(d, InputRef.Key(AKey.ButtonA), true); r.Input(d, InputRef.Key(AKey.ButtonA), false); }
            var a = r.Device("p10", "descA", "Pad A", DevKind.Pad);
            var b = r.Device("p11", "descB", "Pad B", DevKind.Pad);
            Press(b); Press(a);
            Check("first press claims: B = P1, A = P2", r.PadPlayer(b, false) == 0 && r.PadPlayer(a, false) == 1);
            // both disconnect; they come back with new ids, A first
            r.Disconnected("p10"); r.Disconnected("p11");
            var a2 = r.Device("p20", "descA", "Pad A", DevKind.Pad);
            var b2 = r.Device("p21", "descB", "Pad B", DevKind.Pad);
            Press(a2);
            Check("reconnect in another order: A gets its P2 back", r.PadPlayer(a2, false) == 1);
            Press(b2);
            Check("...and B its P1", r.PadPlayer(b2, false) == 0);
            // persisted: a new router (app restart) keeps the descriptors
            var r2 = new InputRouter(InputSettings.Load(st));
            var a3 = r2.Device("p30", "descA", "Pad A", DevKind.Pad);
            r2.Input(a3, InputRef.Key(AKey.ButtonA), true);
            Check("restart: A still P2", r2.PadPlayer(a3, false) == 1);
            // third pad with two players: ignored, but a Four Score opens P3
            var c = r.Device("p22", "descC", "Pad C", DevKind.Pad);
            Press(c);
            bool none3 = r.PadPlayer(c, false) == -1;
            r.PlayerCount = 4;
            Press(c);
            Check("third pad: no player with 2, P3 with 4", none3 && r.PadPlayer(c, false) == 2);
            r.PlayerCount = 2;
            // P1 (auto) unplugged: the other connected pad slides to P1 (old behaviour)
            r.Disconnected("p21");
            Check("P1 unplugged: P2's pad becomes P1", r.PadPlayer(a2, false) == 0 && s.Slots[1].PadDesc == "descB");
            // lock: assign B to P1 explicitly; A is moved out
            var b4 = r.Device("p23", "descB", "Pad B", DevKind.Pad);
            r.AssignToPlayer(b4, 0);
            Press(a2);
            Check("assign B to P1: A gets P2", r.PadPlayer(b4, false) == 0 && r.PadPlayer(a2, false) == 1 && s.Slots[0].Locked);
            // B unplugged: P1 stays reserved for it, A stays P2, a new pad D cannot take P1
            r.Disconnected("p23");
            var dd = r.Device("p24", "descD", "Pad D", DevKind.Pad);
            Press(dd);
            Check("locked P1 survives unplug (no slide, no stealing)", r.PadPlayer(a2, false) == 1 && r.PadPlayer(dd, false) == -1 && s.Slots[0].PadDesc == "descB");
            Check("describe disconnected", r.Describe(0).Contains("Pad B (disconnected)"), r.Describe(0));
            // B is back with a new id: P1 at once (locked devices need no press)
            var b5 = r.Device("p25", "descB", "Pad B", DevKind.Pad);
            r.Recompute();
            Check("locked pad back: P1 without a press", r.PadPlayer(b5, false) == 0);
            r.Swap(0, 1);
            Check("swap P1 / P2", r.PadPlayer(a2, false) == 0 && r.PadPlayer(b5, false) == 1 && s.Slots[1].Locked && !s.Slots[0].Locked);
            r.Forget(1);
            Check("forget: B unassigned until it presses again", r.PadPlayer(b5, false) == -1 && s.Slots[1].PadDesc == null);
            Press(b5);
            Check("...then takes the free P2", r.PadPlayer(b5, false) == 1);
            var re = InputSettings.Load(st);
            Check("slots persisted", re.Slots[0].PadDesc == "descA" && re.Slots[1].PadDesc == "descB" && !re.Slots[1].Locked);
        }

        // ---- keyboards
        {
            var s = new InputSettings();
            var r = new InputRouter(s);
            var k1 = r.Device("k1", "kb1", "Keyboard 1", DevKind.Keyboard);
            var k2 = r.Device("k2", "kb2", "Keyboard 2", DevKind.Keyboard);
            r.Input(k2, InputRef.Key(AKey.X), true);
            bool anyP1 = r.Output.P1 == Controller.A;
            r.Input(k2, InputRef.Key(AKey.X), false);
            // a second keyboard profile: P2 on IJKL from the same keyboard
            s.Kb[1].Set((int)GameAction.Up, 0, new Binding(InputRef.Key(37)), true); // I
            r.Input(k1, InputRef.Key(37), true);
            bool p2 = r.Output.P2 == Controller.Up && r.Output.P1 == 0;
            r.Input(k1, InputRef.Key(37), false);
            // keyboard 2 assigned to P2: only P2 from it, with P2's keyboard profile; keyboard 1 still P1 (+P2 profile)
            r.AssignToPlayer(k2, 1);
            r.Input(k2, InputRef.Key(AKey.X), true);
            bool k2NotP1 = r.Output.P1 == 0;
            r.Input(k2, InputRef.Key(AKey.X), false);
            r.Input(k2, InputRef.Key(37), true);
            bool k2p2 = r.Output.P2 == Controller.Up;
            r.Input(k2, InputRef.Key(37), false);
            Check("keyboards: any keyboard = P1, second profile, assigned keyboard", anyP1 && p2 && k2NotP1 && k2p2);
            var m = r.Device("m3", "mouse", "Mouse", DevKind.Mouse);
            s.Kb[0].Set((int)GameAction.B, 0, new Binding(InputRef.Mouse(AKey.MouseSecondary)), true);
            bool consumed = r.Input(m, InputRef.Mouse(AKey.MouseSecondary), true);
            Check("mouse button bound to B", consumed && r.Output.P1 == Controller.B);
            r.Input(m, InputRef.Mouse(AKey.MouseSecondary), false);
            Check("unbound keyboard key is not consumed (Back still works)", !r.Input(k1, InputRef.Key(AKey.Back), true));
            Check("describe P1", r.Describe(0) == "Touch + any controller + any keyboard", r.Describe(0));
        }

        fail += SnesGba();
        fail += Ps1Multitap();
        fail += MenuScopeTest.Run(); // the in-game menu shows only the running system's sections (MenuScopeTest.cs)
        fail += SettingsPagesTest.Run([]); // the Settings screen's pages are the model's, every row bound once (SettingsPagesTest.cs)

        Console.WriteLine(fail == 0 ? "androidinputtest: all passed" : $"androidinputtest: {fail} FAILED");
        return fail == 0 ? 0 : 1;
    }

    /// <summary>Super NES / GBA: the running console's bits, face buttons by position, L / R on the triggers, no turbo.</summary>
    static int SnesGba()
    {
        int fail = 0;
        void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} {extra}"); if (!ok) fail++; }
        var s = new InputSettings();
        var r = new InputRouter(s);
        var d = r.Device("p1", "d", "pad", DevKind.Pad);
        int Press(InputRef x) { r.Input(d, x, true); int v = r.Output.P1; r.Input(d, x, false); return v; }
        r.System = NesCore.Systems.ConsoleSystem.SuperNes;
        Check("Super NES: pad B (right) = A, pad A (bottom) = B, pad Y (top) = X, pad X (left) = Y",
            Press(InputRef.Key(AKey.ButtonB)) == 1 << 8 && Press(InputRef.Key(AKey.ButtonA)) == 1 << 0
            && Press(InputRef.Key(AKey.ButtonY)) == 1 << 9 && Press(InputRef.Key(AKey.ButtonX)) == 1 << 1);
        r.Axis(d, AKey.RTrigger, 0.9f);
        bool rt = r.Output.P1 == 1 << 11;
        r.Axis(d, AKey.RTrigger, 0f);
        Check("Super NES: L2 = L, right trigger = R, Start / D-pad bits", Press(InputRef.Key(AKey.L2)) == 1 << 10 && rt
            && Press(InputRef.Key(AKey.Start)) == 1 << 3 && Press(InputRef.Key(AKey.DpadUp)) == 1 << 4);
        r.Input(d, InputRef.Key(AKey.R1), true);
        Check("Super NES: R1 stays fast-forward", r.Output.FastForward && r.Output.P1 == 0);
        r.Input(d, InputRef.Key(AKey.R1), false);
        r.System = NesCore.Systems.ConsoleSystem.GameBoyAdvance;
        Check("GBA: A / B as the NES's, L / R, Right", Press(InputRef.Key(AKey.ButtonB)) == 1 << 0 && Press(InputRef.Key(AKey.ButtonA)) == 1 << 1
            && Press(InputRef.Key(AKey.L2)) == 1 << 9 && Press(InputRef.Key(AKey.R2)) == 1 << 8 && Press(InputRef.Key(AKey.DpadRight)) == 1 << 4);
        s.Pad[0].Set((int)GameAction.TurboA, 0, new Binding(InputRef.Key(AKey.L2)), true);
        Check("GBA: no turbo; a turbo binding on L2 keeps L2 on L (no console reads both)", Press(InputRef.Key(AKey.L2)) == 1 << 9 && r.Output.Turbo == 0
            && s.Pad[0][(int)GameAction.L].Contains(new Binding(InputRef.Key(AKey.L2))));
        s.Pad[0].Set((int)GameAction.SnesX, 0, new Binding(InputRef.Key(AKey.ButtonB)), true);
        Check("binding is exclusive within a console only", !s.Pad[0][(int)GameAction.SnesA].Contains(new Binding(InputRef.Key(AKey.ButtonB)))
            && s.Pad[0][(int)GameAction.A].Contains(new Binding(InputRef.Key(AKey.ButtonB))));
        Check("Super NES rows and labels", InputSettings.RowsFor(NesCore.Systems.ConsoleSystem.SuperNes).Count == 12
            && InputSettings.ActionLabel((int)GameAction.SnesX, NesCore.Systems.ConsoleSystem.SuperNes) == "X");
        {
            var vs = new InputSettings();
            var vr = new InputRouter(vs);
            var vd = vr.Device("p1", "d", "pad", DevKind.Pad);
            int VPress(InputRef x) { vr.Input(vd, x, true); int v = vr.Output.P1; vr.Input(vd, x, false); return v; }
            int VAxis(int axis, float v) { vr.Axis(vd, axis, v); int o = vr.Output.P1; vr.Axis(vd, axis, 0f); return o; }
            vr.System = NesCore.Systems.ConsoleSystem.VirtualBoy;
            Check("Virtual Boy: D-pad = left d-pad, pad B (right) = A, pad A (bottom) = B, L2 = L, Start, Select",
                VPress(InputRef.Key(AKey.DpadUp)) == 1 << 0 && VPress(InputRef.Key(AKey.DpadRight)) == 1 << 3 && VPress(InputRef.Key(AKey.ButtonB)) == 1 << 8
                && VPress(InputRef.Key(AKey.ButtonA)) == 1 << 9 && VPress(InputRef.Key(AKey.L2)) == 1 << 10 && VPress(InputRef.Key(AKey.Start)) == 1 << 12
                && VPress(InputRef.Key(AKey.Select)) == 1 << 13);
            Check("Virtual Boy: right stick = right d-pad", VAxis(AKey.AxisRz, -0.9f) == 1 << 4 && VAxis(AKey.AxisRz, 0.9f) == 1 << 5
                && VAxis(AKey.AxisZ, -0.9f) == 1 << 6 && VAxis(AKey.AxisZ, 0.9f) == 1 << 7);
            var kd = vr.Device("k1", "k", "keyboard", DevKind.Keyboard);
            int KPress(int key) { vr.Input(kd, InputRef.Key(key), true); int v = vr.Output.P1; vr.Input(kd, InputRef.Key(key), false); return v; }
            Check("Virtual Boy: keyboard I / K / J / L = right d-pad", KPress(AKey.I) == 1 << 4 && KPress(AKey.K) == 1 << 5 && KPress(AKey.J) == 1 << 6 && KPress(AKey.L) == 1 << 7);
            Check("Virtual Boy rows and labels", InputSettings.RowsFor(NesCore.Systems.ConsoleSystem.VirtualBoy).Count == 14
                && InputSettings.ActionLabel((int)GameAction.VbRightUp, NesCore.Systems.ConsoleSystem.VirtualBoy) == "Right Up"
                && InputSettings.ActionLabel((int)GameAction.SnesA, NesCore.Systems.ConsoleSystem.VirtualBoy) == "A"
                && vs.Conflicts(1).Count == 0 && vs.Conflicts(2).Count == 0, string.Join("; ", vs.Conflicts(1).Concat(vs.Conflicts(2))));
        }
        {
            // the PlayStation: its own bits (Ps1Core.Playstation.PadButtons), L1 / R1 on the shoulders winning over the rewind /
            // fast-forward hotkeys there, the sticks following the controller's sticks
            var ps1 = NesCore.Systems.ConsoleSystem.PlayStation;
            var qs = new InputSettings();
            var qr = new InputRouter(qs) { System = ps1 };
            var qd = qr.Device("p1", "d", "pad", DevKind.Pad);
            bool rewind = false;
            int QPress(InputRef x) { qr.Input(qd, x, true); int v = qr.Output.P1; rewind |= qr.Output.Rewind; qr.Input(qd, x, false); return v; }
            Check("PlayStation: Cross bottom, Circle right, Square left, Triangle top, Start, Select",
                QPress(InputRef.Key(AKey.ButtonA)) == 1 << 4 && QPress(InputRef.Key(AKey.ButtonB)) == 1 << 5 && QPress(InputRef.Key(AKey.ButtonX)) == 1 << 6
                && QPress(InputRef.Key(AKey.ButtonY)) == 1 << 7 && QPress(InputRef.Key(AKey.Start)) == 1 << 8 && QPress(InputRef.Key(AKey.Select)) == 1 << 9);
            Check("PlayStation: L1 / R1 / L2 / R2 / L3 / R3 on the shoulders and stick clicks; L1 does not rewind there",
                QPress(InputRef.Key(AKey.L1)) == 1 << 10 && QPress(InputRef.Key(AKey.R1)) == 1 << 11 && QPress(InputRef.Key(AKey.L2)) == 1 << 12
                && QPress(InputRef.Key(AKey.R2)) == 1 << 13 && QPress(InputRef.Key(AKey.ThumbL)) == 1 << 14 && QPress(InputRef.Key(AKey.ThumbR)) == 1 << 15 && !rewind);
            qr.Axis(qd, AKey.AxisX, 0.25f); // inside the dead zone: the stick still moves
            qr.Axis(qd, AKey.AxisY, -1f);
            qr.Axis(qd, AKey.AxisZ, -0.5f);
            int st = qr.Output.Sticks1;
            Check("PlayStation: the sticks follow the controller's (inside the dead zone too), up and left negative; the left stick presses no d-pad there",
                (sbyte)st == 31 && (sbyte)(st >> 8) == -127 && (sbyte)(st >> 16) == -63 && (sbyte)(st >> 24) == 0 && (qr.Output.P1 & 0xF) == 0, $"{st:X8} {qr.Output.P1:X}");
            qr.Axis(qd, AKey.AxisX, 0f); qr.Axis(qd, AKey.AxisY, 0f); qr.Axis(qd, AKey.AxisZ, 0f);
            Check("PlayStation: sticks back at the centre", qr.Output.Sticks1 == 0, $"{qr.Output.Sticks1:X8}");
            var qk = qr.Device("k1", "k", "keyboard", DevKind.Keyboard);
            qr.Input(qk, InputRef.Key(AKey.I), true);
            Check("PlayStation: a key pushes the right stick all the way up", (sbyte)(qr.Output.Sticks1 >> 24) == -127, $"{qr.Output.Sticks1:X8}");
            qr.Input(qk, InputRef.Key(AKey.I), false);
            qr.Input(qk, InputRef.Key(AKey.A + ('B' - 'A')), true);
            Check("PlayStation: Analog on B", qr.Output.P1 == InputRouter.Ps1AnalogBit);
            qr.Input(qk, InputRef.Key(AKey.A + ('B' - 'A')), false);
            Check("PlayStation rows and labels, no conflicts", InputSettings.RowsFor(ps1).Count == 25
                && InputSettings.ActionLabel((int)GameAction.SnesB, ps1) == "Cross" && InputSettings.ActionLabel((int)GameAction.PsR2, ps1) == "R2"
                && qs.Conflicts(1).Count == 0 && qs.Conflicts(2).Count == 0, string.Join("; ", qs.Conflicts(1).Concat(qs.Conflicts(2))));
            var nr = new InputRouter(new InputSettings()) { System = NesCore.Systems.ConsoleSystem.SuperNes };
            var nd = nr.Device("p1", "d", "pad", DevKind.Pad);
            nr.Input(nd, InputRef.Key(AKey.L1), true);
            Check("Super NES: L1 still rewinds", nr.Output.Rewind);
        }
        {
            // the Pokémon Mini: the NES pad (Select = C, Start = power) and its shake (keyboard V, reported as the microphone flag)
            var ps = new InputSettings();
            var pr = new InputRouter(ps);
            pr.System = NesCore.Systems.ConsoleSystem.PokemonMini;
            var pd = pr.Device("p1", "d", "pad", DevKind.Pad);
            int PPress(InputRef x) { pr.Input(pd, x, true); int v = pr.Output.P1; pr.Input(pd, x, false); return v; }
            Check("Pokémon Mini: the NES pad bits", PPress(InputRef.Key(AKey.ButtonB)) == NesCore.Controller.A && PPress(InputRef.Key(AKey.Select)) == NesCore.Controller.Select
                && PPress(InputRef.Key(AKey.Start)) == NesCore.Controller.Start);
            var kd = pr.Device("k1", "k", "keyboard", DevKind.Keyboard);
            pr.Input(kd, InputRef.Key(AKey.V), true);
            bool shake = pr.Output.Mic && pr.Output.P1 == 0;
            pr.Input(kd, InputRef.Key(AKey.V), false);
            Check("Pokémon Mini: keyboard V = shake (the microphone flag), released again", shake && !pr.Output.Mic);
            pr.System = NesCore.Systems.ConsoleSystem.Nes;
            pr.Input(kd, InputRef.Key(AKey.V), true);
            Check("NES: V shakes nothing", !pr.Output.Mic && pr.Output.P1 == 0);
            pr.Input(kd, InputRef.Key(AKey.V), false);
            var pm = NesCore.Systems.ConsoleSystem.PokemonMini;
            Check("Pokémon Mini rows and labels", InputSettings.RowsFor(pm).Count == 11 && InputSettings.RowsFor(pm)[^1] == GameAction.PmShake
                && InputSettings.ActionLabel((int)GameAction.Select, pm) == "C" && InputSettings.ActionLabel((int)GameAction.Start, pm) == "Power"
                && InputSettings.ActionLabel((int)GameAction.PmShake, pm) == "Shake" && InputSettings.ActionIds.Length == InputSettings.ActionNames.Length
                && ps.Conflicts(1).Count == 0 && ps.Conflicts(2).Count == 0, string.Join("; ", ps.Conflicts(1).Concat(ps.Conflicts(2))));
            // the Game & Watch: the NES pad under its names, the turbo B row its Alarm key (GwCore.GwNesPad reads it)
            var gw = NesCore.Systems.ConsoleSystem.GameAndWatch;
            pr.System = gw;
            Check("Game & Watch: the NES pad bits", PPress(InputRef.Key(AKey.ButtonB)) == NesCore.Controller.A && PPress(InputRef.Key(AKey.Start)) == NesCore.Controller.Start);
            Check("Game & Watch rows and labels", InputSettings.RowsFor(gw).Count == 10 && InputSettings.ActionLabel((int)GameAction.A, gw) == "Action"
                && InputSettings.ActionLabel((int)GameAction.B, gw) == "Time" && InputSettings.ActionLabel((int)GameAction.Start, gw) == "Game A"
                && InputSettings.ActionLabel((int)GameAction.Select, gw) == "Game B" && InputSettings.ActionLabel((int)GameAction.TurboB, gw) == "Alarm"
                && InputSettings.ActionBit((int)GameAction.TurboB, gw) == InputRouter.TurboBBit);
            pr.System = NesCore.Systems.ConsoleSystem.Nes;
        }
        r.System = NesCore.Systems.ConsoleSystem.Nes;
        Check("NES: L2 is turbo A again", Press(InputRef.Key(AKey.L2)) == 0 && s.Conflicts(2).Count == 0, string.Join("; ", s.Conflicts(2)));
        fail += Shoulders();
        return fail;
    }

    /// <summary>The shoulder roles (InputSettings.UpperShoulders / LowerShoulders, InputRouter.ShoulderOf): L2 / R2 and the
    /// triggers rewind / fast-forward by default on a console without L / R; the Super NES keeps them as its L / R; L1 / R1 stay
    /// the rewind / fast-forward hotkeys; save / load fires once per press even when a trigger sends a key and an axis; the roles
    /// are saved.</summary>
    static int Shoulders()
    {
        int fail = 0;
        void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} {extra}"); if (!ok) fail++; }
        var s = new InputSettings();
        var r = new InputRouter(s) { System = NesCore.Systems.ConsoleSystem.Nes };
        var pad = r.Device("sp", "shoulderpad", "Pad", DevKind.Pad);
        (bool Rw, bool Ff, int P1) Hold(InputRef x)
        {
            r.Input(pad, x, true);
            var o = r.Output;
            r.Input(pad, x, false);
            return (o.Rewind, o.FastForward, o.P1);
        }
        bool L2Bound = r.Input(pad, InputRef.Key(AKey.L2), true); r.Input(pad, InputRef.Key(AKey.L2), false);
        Check("NES: L2 rewinds, R2 fast-forwards (and the platform does not get them)", Hold(InputRef.Key(AKey.L2)) == (true, false, 0) && Hold(InputRef.Key(AKey.R2)) == (false, true, 0) && L2Bound);
        Check("NES: the triggers' axes too", Hold(InputRef.Axis(AKey.LTrigger, 1)).Rw && Hold(InputRef.Axis(AKey.RTrigger, 1)).Ff && Hold(InputRef.Axis(AKey.Gas, 1)).Ff);
        Check("NES: L1 / R1 stay the rewind / fast-forward hotkeys", Hold(InputRef.Key(AKey.L1)).Rw && Hold(InputRef.Key(AKey.R1)).Ff);
        r.System = NesCore.Systems.ConsoleSystem.SuperNes;
        var sn = Hold(InputRef.Key(AKey.L2));
        Check("Super NES: L2 is its L, no rewind", !sn.Rw && sn.P1 == 1 << 10, $"(P1 {sn.P1:X})");
        r.System = NesCore.Systems.ConsoleSystem.MegaDrive;
        Check("Mega Drive: L2 is its X, no rewind", !Hold(InputRef.Key(AKey.L2)).Rw);
        r.System = NesCore.Systems.ConsoleSystem.GameBoy;
        s.LowerShoulders = ShoulderRole.SaveLoadState;
        var fired = new List<HotkeyAction>();
        r.HotkeyPressed = fired.Add;
        r.Input(pad, InputRef.Key(AKey.R2), true); r.Axis(pad, AKey.RTrigger, 1f); r.Axis(pad, AKey.RTrigger, 0f); r.Input(pad, InputRef.Key(AKey.R2), false);
        Check("save / load: R2 with its axis saves once", fired.SequenceEqual([HotkeyAction.SaveState]), string.Join(",", fired));
        fired.Clear();
        Hold(InputRef.Key(AKey.L2));
        Check("save / load: L2 loads, and holds nothing", fired.SequenceEqual([HotkeyAction.LoadState]) && !Hold(InputRef.Key(AKey.L2)).Rw);
        fired.Clear();
        s.LowerShoulders = ShoulderRole.None;
        s.UpperShoulders = ShoulderRole.SaveLoadState;
        Hold(InputRef.Key(AKey.L1)); Hold(InputRef.Key(AKey.L2));
        Check("L1 / R1 save / load: the L1 hotkey wins; L2 does nothing", fired.Count == 0 && Hold(InputRef.Key(AKey.L1)).Rw && !Hold(InputRef.Key(AKey.L2)).Rw);
        s.Hot[(int)HotkeyAction.Rewind].Clear();
        Hold(InputRef.Key(AKey.L1));
        Check("L1 / R1 save / load once the L1 hotkey is unbound: L1 loads", fired.SequenceEqual([HotkeyAction.LoadState]));
        r.HotkeyPressed = null;
        r.Monitoring = true;
        s.LowerShoulders = ShoulderRole.RewindFastForward;
        Check("the setup screen (monitoring): no rewind from a shoulder", !Hold(InputRef.Key(AKey.L2)).Rw);
        r.Monitoring = false;
        var st = new Store();
        s.UpperShoulders = ShoulderRole.RewindFastForward; s.LowerShoulders = ShoulderRole.SaveLoadState;
        s.SaveAll(st);
        var back = InputSettings.Load(st);
        Check("roles saved and loaded", back.UpperShoulders == ShoulderRole.RewindFastForward && back.LowerShoulders == ShoulderRole.SaveLoadState);
        var fresh = InputSettings.Load(new Store());
        st.D["shoulder_lower"] = "garbage";
        Check("no saved roles: L1 / R1 nothing, L2 / R2 rewind / fast-forward; junk keeps the default", fresh.UpperShoulders == ShoulderRole.None
            && fresh.LowerShoulders == ShoulderRole.RewindFastForward && InputSettings.Load(st).LowerShoulders == ShoulderRole.RewindFastForward);
        return fail;
    }

    /// <summary>The PlayStation's players 3-8 on two multitaps, the way the app sends them (the router's output, which
    /// GamepadInput.Publish copies to InputState, then EmulatorHost.MultitapPorts: DeviceSampler.SetMultitapPads with the 16-button
    /// mask, then Fill into the layout's ports): a button pressed on player N's pad reaches multitap socket N of the core. Pad 2's
    /// right stick: the router's Sticks2 is the sampler's Pad4, into the frame's bytes 51-52.</summary>
    static int Ps1Multitap()
    {
        int fail = 0;
        void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} {extra}"); if (!ok) fail++; }
        // wire bits (psx-spx "Controllers"): Cross 14, L1 10; 0 = pressed in the multitap's long reply
        const ushort Pressed = unchecked((ushort)(~(1 << 14 | 1 << 10) | 0x06)), Idle = 0xFFFF;
        for (int player = 2; player < 8; player++)
        {
            var r = new InputRouter(new InputSettings()) { System = NesCore.Systems.ConsoleSystem.PlayStation, PlayerCount = 8 };
            var pad = r.Device("p" + player, "desc" + player, "Pad", DevKind.Pad);
            r.AssignToPlayer(pad, player);
            r.Input(pad, InputRef.Key(AKey.ButtonA), true); // Cross
            r.Input(pad, InputRef.Key(AKey.L1), true);
            var o = r.Output;
            var dev = new DeviceSampler();
            dev.SetPlug(0, Ps1Core.Sio.PlugMultitap);
            dev.SetPlug(1, Ps1Core.Sio.PlugMultitap);
            dev.SetMultitapPads(Ps1Core.Ps1InputLayout.Instance, [o.P3, o.P4, o.P5, o.P6, o.P7, o.P8], InputSampler.Ps1MultitapMask);
            var s = new InputSampler { Ps1Pads = true, Pad1 = o.P1 & 0x1FFFF, Pad2 = o.P2 & 0x1FFFF, Pad3 = o.Sticks1, Pad4 = o.Sticks2 };
            var f = Ps1Core.Ps1PadFrame.Frame(s.Sample()).ToFrame();
            dev.Fill(ref f, Ps1Core.Ps1InputLayout.Instance);
            var ps = InputDevTest.Ps1With(f);
            bool others = true;
            for (int k = 2; k < 8; k++)
                if (k != player) others &= InputDevTest.Ps1SocketKeys(ps.Machine, k / 4, k % 4) == Idle;
            ushort got = InputDevTest.Ps1SocketKeys(ps.Machine, player / 4, player % 4);
            Check($"PlayStation: player {player + 1}'s Cross and L1 reach multitap {player / 4 + 1}'s socket {(char)('A' + player % 4)}", got == Pressed && others && r.PadPlayer(pad, false) == player, $"keys {got:X4}");
        }
        {
            var r = new InputRouter(new InputSettings()) { System = NesCore.Systems.ConsoleSystem.PlayStation };
            var a = r.Device("p1", "d1", "Pad 1", DevKind.Pad);
            var b = r.Device("p2", "d2", "Pad 2", DevKind.Pad);
            r.AssignToPlayer(a, 0); r.AssignToPlayer(b, 1);
            r.Axis(b, AKey.AxisZ, 0.5f); r.Axis(b, AKey.AxisRz, -1f); // pad 2's right stick: right a little, all the way up
            var o = r.Output;
            var f = Ps1Core.Ps1PadFrame.Frame(new InputSampler { Ps1Pads = true, Pad4 = o.Sticks2 }.Sample()).ToFrame();
            var ps = InputDevTest.Ps1With(f);
            Check("PlayStation: pad 2's right stick reaches the core (bytes 51-52)", (sbyte)f[51] > 0 && (sbyte)f[52] == -127 && ps.Machine.Sio.Sticks[5] == 0x80 - 127 && ps.Machine.Sio.Sticks[4] > 0x80,
                $"{(sbyte)f[51]} {(sbyte)f[52]}");
        }
        return fail;
    }
}
