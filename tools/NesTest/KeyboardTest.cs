using NesCore;
using NesCore.Scripting;
using NesCore.Systems;

/// <summary>
/// keyboardtest: emulated keyboards, system-neutral (the test core's small keyboard, <see cref="TestCore.Keyboard"/>): the
/// description's checks, typing plans (shift, case, Return), the typer's timing and cancel, host keys through the default and
/// changed bindings (positional), symbolic mode, locking and sticky on-screen modifiers, the bindings' text form, the frame's tail
/// through PortInput, movies (the "tail" block, and console movies unchanged), netplay merging every player's keys, rewind-free
/// determinism with keys, the input display (shown while a key is held) and the Lua API (input.layout().keyboard, input.presskey,
/// input.type). Exit code 1 on any failure. Each machine's own keyboard (matrix, every key reachable) is tested with its core.
/// </summary>
static class KeyboardTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    static readonly InputKeyboard Kb = TestCore.Keyboard;
    static int Bit(string name) => Kb.Find(name)!.Bit;

    public static int Run(string[] args)
    {
        _ = args;
        Description();
        Planning();
        Typer();
        HostKeys();
        Bindings();
        FrameTail();
        Movies();
        Netplay();
        Determinism();
        Display();
        Lua();
        Console.WriteLine(_fail == 0 ? "keyboardtest: all passed" : $"keyboardtest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static bool Throws(Action a)
    {
        try { a(); return false; }
        catch (ArgumentException) { return true; }
    }

    static void Description()
    {
        Check(Kb.Offset == 12 && Kb.Bytes == 6 && Kb.Width >= 12 && Kb.Height >= 5, $"description: offset {Kb.Offset}, {Kb.Bytes} bytes, {Kb.Width}x{Kb.Height} units");
        Check(Throws(() => _ = new InputKeyboard("K", 12, [new KeyboardKey("A", "A", 0, 0, 0), new KeyboardKey("B", "B", 0, 1, 0)])), "description: a bit used twice is refused");
        Check(Throws(() => _ = new InputKeyboard("K", 12, [new KeyboardKey("A", "A", 0, 0, 0), new KeyboardKey("a", "B", 1, 1, 0)])), "description: a name used twice is refused");
        Check(Throws(() => _ = new InputKeyboard("K", InputFrame.MediaOffset - 2, [new KeyboardKey("A", "A", 20, 0, 0)])), "description: keys past the frame are refused");
        var kb = new InputKeyboard("K", 0, [new KeyboardKey("A", "A", 0, 0, 0)]);
        Check(Throws(() => _ = new InputLayout([new InputPort("P", ["X"], 0, 1)], 11, 1, 2, null, kb)), "description: a keyboard over a port is refused");
        Check(Kb.ForHost(HidKeys.Enter).Count == 1 && Kb.ForHost(HidKeys.KeypadEnter)[0].Name == "Return" && Kb.ForHost(HidKeys.F12).Count == 0, "description: default host keys (two for Return)");
        var f = new InputFrame();
        Kb.Set(ref f, Bit("Q"), true); Kb.Set(ref f, Bit("Period"), true);
        Check(Kb.IsDown(f, Bit("Q")) && Kb.AnyDown(f) && Kb.Held(f).Select(k => k.Name).SequenceEqual(["Q", "Period"]) && f[12 + Bit("Q") / 8] != 0,
            "description: key bits in the frame");
        Kb.Clear(ref f);
        Check(!Kb.AnyDown(f) && f.IsEmpty, "description: clear");
    }

    static string PlanOf(char c)
    {
        Span<int> b = stackalloc int[2];
        int n = Kb.Plan(c, b);
        return string.Join("+", b[..n].ToArray().Select(x => Kb.ByBit(x)!.Name));
    }

    static void Planning()
    {
        Check(PlanOf('a') == "A" && PlanOf('A') == "A", "plan: a letter in either case");
        Check(PlanOf('!') == "Shift+D1" && PlanOf('<') == "Shift+Comma" && PlanOf('7') == "D7", "plan: shifted characters hold Shift");
        Check(PlanOf('\n') == "Return" && PlanOf('\r') == "Return" && PlanOf(' ') == "Space" && PlanOf('\t') == "Space", "plan: Return, space, tab as space");
        Check(PlanOf('~').Length == 0 && PlanOf('é').Length == 0, "plan: characters the keyboard cannot type are skipped");
    }

    static List<string> Steps(KeyboardTyper t, int frames)
    {
        var l = new List<string>();
        for (int i = 0; i < frames; i++)
        {
            var f = new InputFrame();
            t.Step(Kb, ref f);
            l.Add(string.Join("+", Kb.Held(f).Select(k => k.Name)));
        }
        return l;
    }

    static void Typer()
    {
        var t = new KeyboardTyper();
        Check(t.Type("a!\r\nb") == 4 && t.Pending == 4, "typer: CR LF is one line");
        var s = Steps(t, 24);
        // hold 2, gap 2; after Return a 10-frame pause
        var want = new List<string> { "A", "A", "", "", "D1+Shift", "D1+Shift", "", "", "Return", "Return" };
        want.AddRange(Enumerable.Repeat("", 10));
        want.AddRange(["B", "B", "", ""]);
        Check(s.SequenceEqual(want), "typer: keys held 2 frames, 2 between, 10 after a line: " + string.Join(",", s));
        Check(!t.Busy, "typer: done");
        t.Type("aaaa");
        Steps(t, 3);
        t.Cancel();
        Check(!t.Busy && Steps(t, 3).All(x => x.Length == 0), "typer: cancel releases at once");
        Check(t.Type(new string('x', KeyboardTyper.MaxQueued + 10)) == KeyboardTyper.MaxQueued, "typer: the queue is bounded");
        t.Cancel();
        t.Type("aa");
        var rep = Steps(t, 8);
        Check(rep[0] == "A" && rep[2].Length == 0 && rep[4] == "A", "typer: a repeated key is released in between");
    }

    static string Fill(KeyboardInput k)
    {
        var f = new InputFrame();
        k.Fill(ref f);
        return string.Join("+", Kb.Held(f).Select(x => x.Name));
    }

    static void HostKeys()
    {
        var k = new KeyboardInput();
        k.Use(Kb, null);
        Check(k.SetHost(HidKeys.Q, true) && Fill(k) == "Q", "host: a PC key presses the key in its place");
        k.SetHost(HidKeys.LeftShift, true);
        Check(Fill(k) == "Q+Shift", "host: two keys at once");
        k.SetHost(HidKeys.Q, false); k.SetHost(HidKeys.LeftShift, false);
        Check(Fill(k).Length == 0 && !k.SetHost(HidKeys.F12, true), "host: release; an unbound key is not used (stays a hotkey)");
        k.SetHost(HidKeys.CapsLock, true); k.SetHost(HidKeys.CapsLock, false);
        bool locked = Fill(k) == "ShiftLock";
        k.SetHost(HidKeys.CapsLock, true); k.SetHost(HidKeys.CapsLock, false);
        Check(locked && Fill(k).Length == 0, "host: a locking key toggles");
        var b = new KeyboardBindings();
        b.Set(Kb.Find("A")!, [HidKeys.F1]);
        k.Use(Kb, b);
        k.SetHost(HidKeys.F1, true); k.SetHost(HidKeys.A, true);
        Check(Fill(k) == "A", "host: changed binding (F1 presses A, the A key nothing)");
        k.ReleaseHost();
        k.Use(Kb, null);
        k.Symbolic = true;
        Check(!k.SetHost(HidKeys.A, true) && !k.SetHost(HidKeys.LeftShift, true) && k.SetHost(HidKeys.Enter, true) && Fill(k) == "Return",
            "host: symbolic mode maps only keys that type no character");
        k.SetHost(HidKeys.Enter, false);
        k.TypeChar('"');
        Check(Fill(k) == "D2+Shift", "host: symbolic mode types the character with the machine's keys");
        k.Typer.Cancel();
        k.Symbolic = false;
        // sticky on-screen modifiers
        k.Touch(Bit("Shift"), true); k.Touch(Bit("Shift"), false);
        Check(Fill(k) == "Shift" && k.TouchDown(Bit("Shift")), "touch: shift latches");
        k.Touch(Bit("B"), true);
        string both = Fill(k);
        k.Touch(Bit("B"), false);
        var after = new List<string>();
        for (int i = 0; i < KeyboardInput.MinTouchFrames; i++) after.Add(Fill(k));
        Check(both == "B+Shift" && after.Take(KeyboardInput.MinTouchFrames - 1).All(f => f == "B+Shift") && after[^1].Length == 0,
            "touch: the next key comes with shift for the key's frames, then both let go (" + string.Join(",", after) + ")");
        k.Touch(Bit("D"), true); k.Touch(Bit("D"), false); // a tap shorter than a frame
        var tap = new List<string>();
        for (int i = 0; i <= KeyboardInput.MinTouchFrames; i++) tap.Add(Fill(k));
        Check(tap.Count(f => f == "D") == KeyboardInput.MinTouchFrames && tap[^1].Length == 0, "touch: a quick tap is down for the minimum frames (" + string.Join(",", tap) + ")");
        k.Touch(Bit("ShiftLock"), true); k.Touch(Bit("C"), true); k.Touch(Bit("C"), false);
        for (int i = 0; i < KeyboardInput.MinTouchFrames; i++) Fill(k);
        Check(Fill(k) == "ShiftLock", "touch: a locking key stays down");
        k.Touch(Bit("ShiftLock"), true);
        Check(Fill(k).Length == 0, "touch: a second touch releases it");
        k.Use(null, null);
        Check(Fill(k).Length == 0 && !k.SetHost(HidKeys.A, true), "host: no keyboard, nothing used");
        Check(KeyboardInput.IsCharacterKey(HidKeys.Slash) && !KeyboardInput.IsCharacterKey(HidKeys.Up) && HidKeys.Parse("Left Shift") == HidKeys.LeftShift
            && HidKeys.Parse("Key 3Ah") == HidKeys.F1 && HidKeys.Name(HidKeys.Keypad5) == "Num 5", "hid: names and character keys");
    }

    static void Bindings()
    {
        var b = new KeyboardBindings();
        Check(b.IsDefault && b.ToString().Length == 0 && b.For(Kb.Find("Return")!).SequenceEqual([HidKeys.Enter, HidKeys.KeypadEnter]), "bindings: defaults");
        b.Set(Kb.Find("Return")!, [HidKeys.F5]);
        b.Set(Kb.Find("Space")!, []);
        b.Set(Kb.Find("Q")!, [HidKeys.Q]); // its default: no change stored
        string text = b.ToString();
        var p = KeyboardBindings.Parse(text);
        Check(text == "Return=3E;Space=" && p.For(Kb.Find("Return")!).SequenceEqual([HidKeys.F5]) && p.For(Kb.Find("Space")!).Length == 0
            && p.For(Kb.Find("Q")!).SequenceEqual([HidKeys.Q]), "bindings: text form round trip (" + text + ")");
        var r = p.Resolve(Kb);
        Check(r[HidKeys.F5]![0] == Bit("Return") && r[HidKeys.Space] == null && r[HidKeys.Enter] == null, "bindings: resolved per host key");
        var junk = KeyboardBindings.Parse("=;Return=zz,3E;;Nope=04;" + new string('A', 100) + "=05");
        Check(junk.For(Kb.Find("Return")!).SequenceEqual([HidKeys.F5]), "bindings: junk in the settings is skipped");
    }

    static void FrameTail()
    {
        var f = new InputFrame();
        f[0] = 0x81; f[11] = 0x10; f[InputFrame.Size - 1] = 0x5A; Kb.Set(ref f, Bit("Z"), true);
        var p = PortInput.FromFrame(f);
        Check(p.ToFrame() == f && !p.TailEmpty && p.Pad1 == 0x81, "tail: PortInput carries the frame's 52 extra bytes");
        var q = p; q.Tail[InputFrame.TailBytes - 1] = 0;
        Check(q != p, "tail: part of equality");
        var raw = new byte[PortInput.Size];
        p.WriteTo(raw);
        Check(raw.Length == 12 && PortInput.ReadFrom(raw).TailEmpty, "tail: the NES's 12-byte serialisation is unchanged");
        Check(InputFrame.ReadFrom(raw).TailEmpty && InputFrame.Size == 64 && InputFrame.PadBytes == 12, "tail: a 12-byte frame reads with an empty tail");
    }

    static InputFrame KeyScript(int k)
    {
        var f = TestCore.Frame((uint)(k * 37 % 1024), 0);
        if (k % 7 < 3) Kb.Set(ref f, (k / 7) % 43, true);
        if (k % 11 == 0) Kb.Set(ref f, Bit("Shift"), true);
        return f;
    }

    static void Movies()
    {
        var core = new TestCore();
        var ses = new MovieSession();
        ses.StartRecording(core, true);
        var hashes = new List<uint>();
        for (int k = 0; k < 300; k++) { core.ApplyInput(ses.Process(KeyScript(k))); core.RunFrame(); ses.AfterFrame(core); hashes.Add(core.StateHash()); }
        ses.Stop(core);
        var bytes = ses.Movie!.ToBytes();
        var m = Movie.FromBytes(bytes);
        bool same = m.Frames.Count == 300;
        for (int k = 0; k < 300 && same; k++) same = m.Frames[k].ToFrame() == KeyScript(k);
        Check(same, "movie: keys survive save and load (tail block)");
        var play = new TestCore();
        var ps = new MovieSession();
        ps.StartPlayback(play, m);
        bool replay = true;
        for (int k = 0; k < 300 && replay; k++) { play.ApplyInput(ps.Process(default(InputFrame))); play.RunFrame(); ps.AfterFrame(play); replay = play.StateHash() == hashes[k]; }
        Check(replay, "movie: playback with keys is exact");
        // a console movie without keys has no tail block: the same file as before keyboards
        var nm = new Movie { RomCrc = 1 };
        for (int k = 0; k < 50; k++) nm.Frames.Add(new PortInput { Pad1 = (byte)k });
        var nb = nm.ToBytes();
        Check(BitConverter.ToUInt16(nb, 4) == 1, "movie: a NES movie without keys stays a version 1 file");
        // a damaged tail block is refused
        var bad = (byte[])bytes.Clone();
        int at = IndexOf(bad, "tail"u8.ToArray());
        if (at > 0) bad[at + 4 + 4 + 1] ^= 0xFF; // the raw size
        Check(at > 0 && Refused(() => Movie.FromBytes(bad)), "movie: a bad tail block is refused");
    }

    static int IndexOf(byte[] a, byte[] pat)
    {
        for (int i = 0; i + pat.Length <= a.Length; i++) if (a.AsSpan(i, pat.Length).SequenceEqual(pat)) return i;
        return -1;
    }

    static bool Refused(Action a)
    {
        try { a(); return false; }
        catch (InvalidDataException) { return true; }
    }

    static void Netplay()
    {
        var layout = new TestCore().Input;
        var p1 = TestCore.Frame(1, 0); Kb.Set(ref p1, Bit("A"), true);
        var p2 = TestCore.Frame(2, 0); Kb.Set(ref p2, Bit("B"), true);
        var c2 = layout.ForPlayer(1, p2);
        Check(Kb.IsDown(c2, Bit("B")), "netplay: a joiner's contribution carries its keys");
        var m = layout.Merge([p1, c2]);
        Check(Kb.IsDown(m, Bit("A")) && Kb.IsDown(m, Bit("B")) && layout.GetButtons(m, 1) == 2, "netplay: every player's keys are combined");
        Check(NetplaySession.ProtocolVersion >= 21, "netplay: protocol 21 or later (32-byte frames)");
    }

    static void Determinism()
    {
        var a = new TestCore(); var b = new TestCore(); var c = new TestCore();
        for (int k = 0; k < 400; k++)
        {
            a.ApplyInput(KeyScript(k)); a.RunFrame();
            b.ApplyInput(KeyScript(k)); b.RunFrame();
            var f = KeyScript(k); if (k is >= 200 and < 208) Kb.Set(ref f, Bit("Z"), !Kb.IsDown(f, Bit("Z")));
            c.ApplyInput(f); c.RunFrame();
        }
        Check(a.StateHash() == b.StateHash() && a.StateHash() != c.StateHash(), "determinism: keys reach the state (one key held a few frames changes it)");
        var snap = new MemoryStream();
        a.SaveStateRaw(snap);
        var raw = snap.ToArray();
        for (int k = 400; k < 460; k++) { a.ApplyInput(KeyScript(k)); a.RunFrame(); }
        uint h = a.StateHash();
        a.LoadStateRaw(raw);
        for (int k = 400; k < 460; k++) { a.ApplyInput(KeyScript(k)); a.RunFrame(); }
        Check(a.StateHash() == h, "determinism: state round trip with keys");
    }

    static void Display()
    {
        var core = new TestCore();
        var layout = core.Input;
        var o = InputDisplayOptions.Default with { Mode = InputDisplayMode.Text };
        var f = TestCore.Frame(0, 0);
        var st = new InputDisplayState(f, 3, 0);
        var boxes = InputDisplay.Arrange(layout, core.System, st, o, 0, 0, 256, 240, out _);
        Check(boxes.All(x => x.Port != InputDisplay.KeyboardPort), "display: the keyboard is hidden while no key is held");
        Kb.Set(ref f, Bit("Shift"), true); Kb.Set(ref f, Bit("A"), true);
        st = new InputDisplayState(f, 3, 0);
        boxes = InputDisplay.Arrange(layout, core.System, st, o, 0, 0, 256, 240, out _);
        Check(boxes.Any(x => x.Port == InputDisplay.KeyboardPort) && KeyboardDrawer.Text(Kb, f) == "Keyboard A SHIFT", "display: held keys shown (" + KeyboardDrawer.Text(Kb, f) + ")");
        var frame = InputDisplay.Build(layout, core.System, st, o with { Mode = InputDisplayMode.Diagram }, 0, 0, 256, 240);
        var buf = new uint[256 * 240];
        OverlayRenderer.Render(frame, new OverlayView(256, 240, 0, 0, 256, 240, 0, 0, 256, 240), buf);
        int lit = buf.Count(c => (c & 0xFFFFFF) == (NesCore.Branding.Theme.Cyan & 0xFFFFFF));
        Check(lit > 10, $"display: held keys lit in the diagram ({lit} pixels)");
    }

    sealed class Env : LuaEnvironment
    {
        public IConsoleCore? C;
        public override IConsoleCore? Core => C;
    }

    static void Lua()
    {
        var core = new TestCore();
        var env = new Env { C = core };
        var lua = new LuaHost(new Nes(), env);
        var output = new List<string>();
        lua.ConsoleLine += output.Add;
        lua.Start(@"
            local kb = input.layout().keyboard
            assert(kb and kb.name == 'Keyboard' and #kb.keys == 43, 'layout')
            assert(kb.keys[37].name == 'Space' and kb.keys[37].w == 6 and kb.keys[39].role == 'shift' and kb.keys[40].locking, 'keys')
            input.presskey('Q', 2)
            assert(input.type('hi!') == 3, 'type')
            local ok = pcall(input.presskey, 'NoSuchKey')
            assert(not ok, 'unknown key')
            print('kb-ok')
            while true do emu.frameadvance() end", "kb");
        var seen = new List<string>();
        for (int i = 0; i < 16; i++)
        {
            var inp = lua.BeforeFrame(default);
            var f = inp.ToFrame();
            seen.Add(string.Join("+", Kb.Held(f).Select(k => k.Name)));
            core.ApplyInput(f); core.RunFrame();
            lua.AfterFrame();
        }
        Check(output.Contains("kb-ok") && lua.LastError == null, "lua: input.layout().keyboard, errors " + (lua.LastError ?? ""));
        Check(seen[0] == "H+Q" && seen[1] == "H+Q" && seen[2].Length == 0 && seen[4] == "I" && seen[8] == "D1+Shift" && seen[12].Length == 0,
            "lua: presskey holds 2 frames, type types: " + string.Join(",", seen));
        lua.Stop();
    }
}
