using MdCore;
using MusicCore.Studio;
using NesAndroid.Studio;
using NesCore;
using NesCore.ChipStudio;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;
using NesCore.Inspect.Strict;
using NesCore.Systems;

/// <summary>
/// androidtoolstest: the shared logic under the Android app's debugging and music tools, headless. The processor debugger's view
/// (NesCore.Inspect.Cpu.CpuDebugView: hex and ranges typed, registers, the disassembly with labels and breakpoint marks, toggling,
/// breakpoints from text, the backward start) on the Mega Drive program of cpudebugtest; the session's sharing
/// (CpuDebugOwner: refusals, users, the last one closing, hardcore closing it); strict mode and the profiler's state machine
/// (StrictTools: refusal, a monitor made on the next frame, the profiler's report by symbol, stop, another game, off giving the
/// debugger back); the chip studio's edits (MusicCore.Studio.StudioEdit); and the phone pattern editor's cursor and pad
/// (src/NesAndroid/Studio/StudioCursor.cs, compiled in).
/// </summary>
static class AndroidToolsTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) _fail++;
    }

    public static int Run(string[] args)
    {
        _ = args;
        _fail = 0;
        View();
        Owner();
        Strict();
        Studio();
        Cursor();
        Console.WriteLine(_fail == 0 ? "androidtoolstest: all passed" : $"androidtoolstest: {_fail} check(s) FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static Md LoadMd(out Asm68k asm)
    {
        var (rom, a) = CpuDebugTest.Program();
        asm = a;
        var md = new Md();
        md.Load(rom, "androidtools.bin");
        return md;
    }

    // ---------------------------------------------------------------- CpuDebugView

    static void View()
    {
        Check(CpuDebugView.TryHex("$1F", out long a) && a == 0x1F && CpuDebugView.TryHex("0x2a", out a) && a == 0x2A && CpuDebugView.TryHex(" ff0010 ", out a) && a == 0xFF0010,
            "view: hex is read with $, 0x or nothing before it");
        Check(!CpuDebugView.TryHex("", out _) && !CpuDebugView.TryHex("12G", out _) && !CpuDebugView.TryHex("-5", out _) && !CpuDebugView.TryHex(null, out _),
            "view: empty, non-hex and negative text is refused");
        Check(CpuDebugView.TryParseRange("FF0011-FF0010", out long s, out long e) && s == 0xFF0010 && e == 0xFF0011
              && CpuDebugView.TryParseRange("8000", out s, out e) && s == 0x8000 && e == 0x8000 && !CpuDebugView.TryParseRange("10-zz", out _, out _),
            "view: a range is ordered first-last, one address is a range of one, a bad end refuses it");

        var md = LoadMd(out var asm);
        var session = new CpuDebugSession(md, null);
        var hook = session.Hooks[0];
        var cpu = hook.Cpu;
        string regs = CpuDebugView.Registers(cpu, 4);
        var lines = regs.Split('\n');
        Check(regs.Contains("D0", StringComparison.Ordinal) && regs.Contains("cycles ", StringComparison.Ordinal) && lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 8,
            $"view: the registers four to a line, then the cycle count ({lines[0]})");
        long pc = cpu.Pc;
        Check(pc == asm.AddressOf("entry"), $"view: the program starts at its entry (PC ${pc:X})");
        var symbols = new SourceMap();
        symbols.AddSymbol("sub", asm.AddressOf("sub"), 0, -1, SourceSymbolKind.Function);
        CpuDebugView.ToggleExec(hook, asm.AddressOf("after1"));
        var rows = CpuDebugView.Disassembly(hook, pc, 40, symbols);
        Check(rows.Count == 40 && rows[0].Address == pc && rows[0].IsPc && rows.Count(r => r.IsPc) == 1, $"view: the disassembly starts at the PC ${pc:X} and marks it once");
        Check(rows.Any(r => r.Address == asm.AddressOf("after1") && r.Breakpoint) && rows.Count(r => r.Breakpoint) == 1, "view: the execute breakpoint marks its line only");
        Check(rows.Any(r => r.Address == asm.AddressOf("sub") && r.Label == "sub") && rows.Count(r => r.Label.Length > 0) == 1, "view: the symbol names its line only");
        bool contiguous = true;
        for (int i = 1; i < rows.Count; i++) contiguous &= rows[i].Address == rows[i - 1].Address + rows[i - 1].Length;
        Check(contiguous, "view: each line follows the one before by its length");
        Check(rows.FirstOrDefault(r => r.Breakpoint) is { Instruction: not null } marked && CpuDebugView.RowText(cpu, marked).StartsWith("● ", StringComparison.Ordinal)
              && CpuDebugView.RowText(cpu, rows[0]).StartsWith("  ▶ ", StringComparison.Ordinal), "view: the desktop's line marks the breakpoint and the PC");
        Check(!CpuDebugView.ToggleExec(hook, asm.AddressOf("after1")) && hook.Breakpoints.Count == 0, "view: toggling again removes the breakpoint");
        Check(CpuDebugView.AddTyped(hook, CpuBreakKind.Write, "zz", null)?.Contains("not hex", StringComparison.Ordinal) == true && hook.Breakpoints.Count == 0,
            "view: a breakpoint with a bad address is refused with the reason");
        Check(CpuDebugView.AddTyped(hook, CpuBreakKind.Write, "FF0010-FF0011", "D0 ==") is { } bad && bad.StartsWith("Condition:", StringComparison.Ordinal) && hook.Breakpoints.Count == 0,
            "view: a breakpoint with a bad condition is refused with the reason");
        Check(CpuDebugView.AddTyped(hook, CpuBreakKind.Write, "FF0011-FF0010", "D0 == 0") == null && hook.Breakpoints.Count == 1
              && hook.Breakpoints[0] is { Kind: CpuBreakKind.Write, Start: 0xFF0010, End: 0xFF0011, Condition: "D0 == 0" },
            "view: a typed write breakpoint keeps its range and condition");
        Check(CpuDebugView.StartBefore(cpu, asm.AddressOf("after2"), 1) == asm.AddressOf("after1")
              && CpuDebugView.StartBefore(cpu, asm.AddressOf("after2"), 2) == asm.AddressOf("entry") + 2,
            "view: starting a few instructions before an address lines up with the instructions (after a 2-byte MOVEQ)");
        Check(CpuDebugView.Status(session) == "Running", "view: a session that is not stopped says Running");
        session.Release();
    }

    // ---------------------------------------------------------------- CpuDebugOwner

    static void Owner()
    {
        var gate = new object();
        var owner = new CpuDebugOwner(gate);
        var md = LoadMd(out _);
        Check(owner.Open(md, CpuDebugOwner.Refusal(hardcore: true, netplay: false), out string? why) == null && why!.Contains("hardcore", StringComparison.Ordinal),
            "owner: hardcore mode refuses the debugger");
        Check(owner.Open(md, CpuDebugOwner.Refusal(hardcore: false, netplay: true), out why) == null && why!.Contains("netplay", StringComparison.Ordinal),
            "owner: netplay refuses the debugger");
        var empty = new Md();
        Check(owner.Open(empty, null, out why) == null && why == "No game is running", "owner: no game, no session");
        var nes = new Nes();
        var prg = new byte[16 + 0x4000 + 0x2000];
        "NES\x1A"u8.CopyTo(prg);
        prg[4] = 1; prg[5] = 1;
        prg[16 + 0x3FFC] = 0x00; prg[16 + 0x3FFD] = 0xC0;
        nes.LoadCartridge(Cartridge.Load(nes, prg, "nop.nes"));
        Check(owner.Open(nes, null, out why) == null && why!.Contains("no processor debugger", StringComparison.Ordinal),
            "owner: a core without the processor debugger (the NES has its own) is refused");
        int opened = 0;
        var a = owner.Open(md, null, out why, () => opened++);
        var b = owner.Open(md, null, out _, () => opened++);
        Check(a != null && ReferenceEquals(a, b) && owner.Users == 2 && opened == 1 && md.Cpu.Debug != null, "owner: the second user shares the first's session (opened once)");
        owner.Close(a!);
        Check(owner.Session != null && md.Cpu.Debug != null, "owner: closing one of two users keeps the session");
        owner.Close(a!);
        Check(owner.Session == null && a!.Released && md.Cpu.Debug == null, "owner: the last user closing ends the session and takes the hooks away");
        var c = owner.Open(md, null, out _);
        lock (gate) owner.Enforce(hardcore: false, netplay: false);
        Check(owner.Session != null, "owner: a frame with nothing refused leaves the session");
        lock (gate) owner.Enforce(hardcore: true, netplay: false);
        Check(owner.Session == null && c!.Released, "owner: hardcore mode starting closes the session");
        owner.Close(c!); // a stale session given back is ignored
        Check(owner.Session == null && owner.Users == 0, "owner: giving back a session that already ended changes nothing");
    }

    // ---------------------------------------------------------------- StrictTools

    static void Strict()
    {
        var gate = new object();
        var owner = new CpuDebugOwner(gate);
        IConsoleCore core = LoadMd(out var asm);
        string? refusal = null;
        long game = 1;
        var symbols = new SourceMap();
        symbols.AddSymbol("loop", asm.AddressOf("loop"), 0, -1, SourceSymbolKind.Function);
        symbols.AddSymbol("sub", asm.AddressOf("sub"), 0, -1, SourceSymbolKind.Function);
        var tools = new StrictTools(new StrictToolsHost
        {
            Lock = gate,
            Refusal = () => refusal,
            Acquire = (out string? why) =>
            {
                var s = owner.Open(core, refusal, out why);
                return s == null ? null : new CpuSessionTarget(s, core, () => owner.Close(s));
            },
            GameKey = () => game,
            Core = () => core,
            Symbols = () => symbols,
        });
        void Frames(int n) { for (int i = 0; i < n; i++) lock (gate) { core.RunFrame(); tools.Frame(); } }

        refusal = "Debugging is off in netplay";
        Check(!tools.SetStrict(true, out string? error) && error == refusal && !tools.On && tools.Warnings == null, "strict: refused in netplay, with the reason");
        Check(tools.Command("start") == refusal && !tools.Profiling, "strict: the profiler is refused in netplay too");
        refusal = null;
        Check(tools.SetStrict(true, out _) && tools.On && tools.Warnings != null && !tools.Watching, "strict: on, the monitor waits for the next frame");
        Frames(1);
        Check(tools.Watching && owner.Session != null && owner.Session.Observer != null, "strict: the next frame opens the debugger and watches");
        Check(tools.Command("start").StartsWith("Profiler started", StringComparison.Ordinal) && tools.Profiling && owner.Users == 1, "strict: the profiler shares strict mode's debugger");
        Frames(3);
        var rep = tools.Report(0);
        Check(rep.Count > 0 && rep[0].Name == "loop" && Math.Abs(rep.Sum(r => r.Percent) - 100) < 0.01 && rep.All(r => r.Cycles > 0),
            $"strict: the profiler's table names the functions from the symbols, the busiest first, shares adding to 100% ({string.Join(", ", rep.Take(3).Select(r => $"{r.Name} {r.Percent:0.0}%"))})");
        Check(tools.CpuNames.Count == 2 && tools.CpuNames[0] == "Main 68000", "strict: the processors' names for the table's picker");
        tools.Command("stop");
        Check(!tools.Profiling && tools.Profiler != null && tools.Report(0).Count == rep.Count && owner.Session != null, "strict: stopping keeps the counts; strict mode keeps the debugger");
        game = 2;
        var before = owner.Session;
        Frames(1);
        Check(owner.Session != null && !ReferenceEquals(owner.Session, before) && before!.Released, "strict: another game gets a new debug target");
        Check(tools.SetStrict(false, out _) && !tools.On && tools.Warnings == null && owner.Session == null, "strict: off gives the debugger back (nothing else holds it)");
        Check(tools.SetStrict(true, out _), "strict: on again");
        Frames(1);
        refusal = "Debugging is off in RetroAchievements hardcore mode";
        Frames(1);
        Check(tools.Watching, "strict: a refused frame changes nothing by itself (the host turns the tools off)");
        tools.StopAll();
        Check(!tools.On && !tools.Watching && owner.Session == null, "strict: stopping everything gives the debugger back");
    }

    // ---------------------------------------------------------------- StudioEdit

    static void Studio()
    {
        var song = Song.New(ChipKind.Apu2A03);
        int p0 = song.Order[0];
        int sel = StudioEdit.Order(song, OrderEdit.New, 0);
        Check(sel == 1 && song.Order.Count == 2 && song.Order[1] == song.Patterns.Count - 1 && song.Patterns.Count == 2, "studio: New adds an empty pattern at the end");
        song.Patterns[p0][0, 0] = new Cell(StudioEdit.Note(4, 0), 0);
        sel = StudioEdit.Order(song, OrderEdit.Copy, 0);
        Check(sel == 1 && song.Order.Count == 3 && song.Order[1] != p0 && song.Patterns[song.Order[1]][0, 0].Note == StudioEdit.Note(4, 0), "studio: Copy inserts a copy of the selected pattern after it");
        sel = StudioEdit.Order(song, OrderEdit.Repeat, 0);
        Check(sel == 1 && song.Order[1] == p0 && song.Order.Count == 4, "studio: Repeat inserts the same pattern after it");
        var order = song.Order.ToArray();
        sel = StudioEdit.Order(song, OrderEdit.Down, 1);
        Check(sel == 2 && song.Order[2] == order[1] && song.Order[1] == order[2], "studio: Down swaps the entry with the next");
        sel = StudioEdit.Order(song, OrderEdit.Up, 2);
        Check(sel == 1 && song.Order.SequenceEqual(order), "studio: Up swaps it back");
        Check(StudioEdit.Order(song, OrderEdit.Up, 0) == 0 && song.Order.SequenceEqual(order), "studio: Up on the first entry stays");
        StudioEdit.Order(song, OrderEdit.LoopHere, 3);
        Check(song.LoopOrder == 3 && StudioEdit.OrderText(song, 3).StartsWith("03 ↻", StringComparison.Ordinal), "studio: Loop here marks the entry");
        sel = StudioEdit.Order(song, OrderEdit.Remove, 3);
        Check(sel == 2 && song.Order.Count == 3 && song.LoopOrder == 2, "studio: Remove takes the entry out and keeps the loop inside the order");
        StudioEdit.Order(song, OrderEdit.NextPattern, 0);
        Check(song.Order[0] == Math.Min(song.Patterns.Count - 1, p0 + 1), "studio: +1 plays the next pattern");
        StudioEdit.Order(song, OrderEdit.PreviousPattern, 0);
        StudioEdit.Order(song, OrderEdit.PreviousPattern, 0);
        Check(song.Order[0] == 0, "studio: -1 stops at the first pattern");
        var one = Song.New(ChipKind.GbApu);
        StudioEdit.Order(one, OrderEdit.Remove, 0);
        Check(one.Order.Count == 1, "studio: the last entry is not removed");

        Check(StudioEdit.Note(0, 0) == 1 && StudioEdit.Note(4, 9) == 58 && StudioEdit.Note(7, 11) == 96 && StudioEdit.Note(7, 12) == 0 && StudioEdit.Note(-1, 0) == 0,
            "studio: notes C-0 1, A-4 58, B-7 96, past either end none");
        var c = new Cell(10, 3, 5, 'A', 0x12);
        Check(StudioEdit.Clear(c, 0) == Cell.Empty && StudioEdit.Clear(c, 1).Instrument == -1 && StudioEdit.Clear(c, 2).Volume == -1
              && StudioEdit.Clear(c, 3) is { Effect: '\0', Param: 0, Note: 10 }, "studio: delete empties the column (the note column: the cell)");
        var d = StudioEdit.Digit(StudioEdit.Digit(Cell.Empty, 1, 1, 64), 1, 2, 64);
        Check(d.Instrument == 0x12 && StudioEdit.Digit(d, 1, 0xF, 4).Instrument == 3, "studio: instrument digits shift in, kept below the instrument count");
        Check(StudioEdit.Digit(c, 4, 0xF, 64).Param == 0x2F && StudioEdit.Digit(c, 2, 9, 64).Volume == 9 && StudioEdit.Digit(c, 3, 0xB, 64).Effect == 'B'
              && StudioEdit.Digit(c, 2, 16, 64) == c, "studio: volume, effect and parameter digits; a digit past F changes nothing");
        Check(StudioEdit.Numbers("15, 12;9 x 99 -3", 0, 15, 4).SequenceEqual([15, 12, 9, 15]), "studio: typed numbers are clamped, words left out, the count kept");
        Check(StudioEdit.SafeName("My: song?/1", "song") == "My song1" && StudioEdit.SafeName("  ", "song") == "song", "studio: a file name without the characters files cannot hold");
        var full = Song.New(ChipKind.Apu2A03);
        int added = 0;
        while (StudioEdit.AddChip(full, ChipKind.Sn76489, 0, out _)) added++;
        Check(full.Chips.Count == Song.MaxChips && added == Song.MaxChips - 1 && full.Instruments.Count(i => i.Kind == ChipKind.Sn76489) == 1
              && !StudioEdit.AddChip(full, ChipKind.GbApu, 0, out string? err) && err!.Contains("8 chips", StringComparison.Ordinal),
            "studio: chips are added to eight, the first of a kind with an instrument; the ninth is refused with the reason");
        int last = full.TrackCount - 1;
        int inst = StudioEdit.AddInstrument(full, last);
        Check(inst == full.Instruments.Count - 1 && full.Instruments[inst].Kind == ChipKind.Sn76489, "studio: a new instrument is for the chip of the cursor's track");
        Check(StudioEdit.Offered.Length == 16 && StudioEdit.Offered[0] == (ChipKind.Apu2A03, 0) && StudioEdit.HasWave(ChipKind.GbApu) && !StudioEdit.HasWave(ChipKind.Ym2612),
            "studio: the chips offered, and which instruments have a wave");
    }

    // ---------------------------------------------------------------- StudioCursor (Android)

    static void Cursor()
    {
        var song = Song.New(ChipKind.Apu2A03);
        StudioEdit.AddChip(song, ChipKind.Sn76489, 0, out _);
        var cur = new StudioCursor(song) { Octave = 4, Step = 2, Instrument = 0 };
        Check(cur.CanEdit && cur.Rows == song.Patterns[0].Rows, "cursor: a new song is editable");
        Check(cur.NoteKey(9) && song.Patterns[0][0, 0] is { Note: 58, Instrument: 0 } && cur.Row == 2, "cursor: a note key writes A-4 with the instrument and moves on by the step");
        Check(cur.NoteKey(12) && song.Patterns[0][0, 2].Note == 61 && !cur.NoteKey(24 + 12 * 4), "cursor: the upper row of keys is the next octave; past B-7 is refused");
        cur.Place(cur.Rows - 1, 0, 0);
        cur.OffKey();
        Check(song.Patterns[0][0, cur.Rows - 1].Note == Cell.Off && cur.Row == 1, "cursor: note off, and the step wraps round the pattern");
        cur.Place(0, 0, 1);
        Check(cur.HexKey(1) && cur.HexKey(5) && song.Patterns[0][0, 0].Instrument == song.Instruments.Count - 1 && cur.Row == 0,
            "cursor: instrument digits stay on the row and are kept below the instrument count");
        cur.Place(0, 0, 2);
        Check(cur.HexKey(7) && song.Patterns[0][0, 0].Volume == 7 && cur.Row == 2, "cursor: a volume digit moves on by the step");
        Check(!new StudioCursor(song).HexKey(3), "cursor: a hex key does nothing in the note column");
        cur.Place(0, 0, 0);
        cur.DeleteKey();
        Check(song.Patterns[0][0, 0] == Cell.Empty, "cursor: delete in the note column empties the cell");
        cur.Place(0, 0, StudioEdit.Columns - 1);
        cur.MoveColumns(1);
        Check(cur.Track == 1 && cur.Column == 0, "cursor: right from the last column goes to the next track's note");
        cur.MoveColumns(-100);
        Check(cur.Track == 0 && cur.Column == 0, "cursor: left stops at the first column");
        cur.Place(0, song.TrackCount - 1, 0);
        int first = cur.FitTracks(2);
        Check(first == song.TrackCount - 2 && cur.FitTracks(100) == 0, "cursor: the tracks on the screen follow the cursor, none past the end");
        cur.Place(0, 0, 0);
        Check(cur.FitTracks(2) == 0, "cursor: back to the first track shows it");
        cur.Song = Song.New(ChipKind.GbApu);
        Check(cur.Row == 0 && cur.Track == 0 && cur.Pattern == 0 && cur.FirstTrack == 0, "cursor: another song starts at its top");
    }
}
