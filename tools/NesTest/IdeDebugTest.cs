using NesCore;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;
using NesEmu.DebugServer;
using NesCore.Inspect.Strict;

/// <summary>
/// idedebugtest: debugging from an IDE, headless. The Debug Adapter Protocol server driven over a socket on an NES program with a
/// hand-made ld65 debug file (tools/NesTest/fixtures/ide): initialize, attach, a breakpoint by source line, the stack, registers,
/// stepping by line and instruction, a data breakpoint, readMemory and writeMemory, evaluate and disassemble. The GDB remote
/// serial protocol server on a Mega Drive program (checksums and acknowledgements, qSupported, the target description, g/G/p/P,
/// m/M/X, Z0/z0, c, s, the interrupt byte, monitor commands). The symbol readers (ld65, RGBDS/WLA-DX/asar .sym, RGBDS .map, SDCC
/// .noi and .cdb), the ELF and DWARF line-table reader on two ELF files this test builds itself (committed under fixtures/ide:
/// "idedebugtest --write-fixtures" writes them again), strict-hardware mode on crafted NES and Mega Drive programs, and the
/// cycle profiler's counts against the 6502's documented instruction times.
/// </summary>
static partial class IdeDebugTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) _fail++;
    }

    static string Fixture(string name) => Path.Combine("tools", "NesTest", "fixtures", "ide", name);

    public static int Run(string[] args)
    {
        _fail = 0;
        if (args.Length > 1 && args[1] == "--write-fixtures")
        {
            File.WriteAllBytes(Fixture("arm-dwarf4.elf"), ArmElf());
            File.WriteAllBytes(Fixture("m68k-dwarf5.elf"), M68kElf());
            Console.WriteLine("idedebugtest: wrote " + Fixture("arm-dwarf4.elf") + " and " + Fixture("m68k-dwarf5.elf"));
            return 0;
        }
        string tmp = Path.Combine(Path.GetTempPath(), "beamracer-idedebugtest-" + Environment.ProcessId);
        Directory.CreateDirectory(tmp);
        try
        {
            Ld65();
            TextSymbols(tmp);
            Elf(); // IdeDebugTest.Elf.cs
            Dap(tmp); // IdeDebugTest.Dap.cs
            Gdb(); // IdeDebugTest.Gdb.cs
            Strict(); // IdeDebugTest.Strict.cs
            Profiler();
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        Console.WriteLine(_fail == 0 ? "idedebugtest: all passed" : $"idedebugtest: {_fail} check(s) FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- the NES program

    /// <summary>An iNES file (NROM, 16 KiB PRG, 8 KiB CHR) of the fixture <paramref name="source"/>, and its labels.</summary>
    internal static (byte[] Ines, IReadOnlyDictionary<string, int> Labels) NesProgram(string source)
    {
        var asm = new Asm6502();
        var prg = asm.Assemble(Fixture(source), 0xC000, 0x4000);
        var ines = new byte[16 + 0x4000 + 0x2000];
        "NES\x1A"u8.CopyTo(ines);
        ines[4] = 1; // 16 KiB PRG
        ines[5] = 1; // 8 KiB CHR
        prg.CopyTo(ines, 16);
        return (ines, asm.Symbols);
    }

    /// <summary>An NES running on a thread of its own, as the app's emulation thread does: a frame at a time under the lock, idle
    /// while its debugger holds it stopped.</summary>
    internal sealed class NesRig : IDisposable
    {
        public readonly Nes Nes = new();
        public readonly object Lock = new();
        public readonly Debugger Debugger;
        readonly Thread _thread;
        volatile bool _stop;

        public NesRig(byte[] ines)
        {
            Nes.LoadCartridge(Cartridge.Load(Nes, ines, "ide.nes"));
            Debugger = new Debugger(Nes);
            Nes.AttachDebugger(Debugger);
            _thread = new Thread(() =>
            {
                while (!_stop)
                {
                    bool broken;
                    lock (Lock)
                    {
                        if (!Debugger.Broken) Nes.RunFrame();
                        broken = Debugger.Broken;
                    }
                    Thread.Sleep(broken ? 2 : 0);
                }
            }) { IsBackground = true, Name = "idedebugtest NES" };
            _thread.Start();
        }

        /// <summary>A target as the app gives the servers (the release detaches nothing: the rig keeps its debugger).</summary>
        public NesTarget Target() => new(Nes, Debugger, Lock, () => { });

        public bool Alive => _thread.IsAlive;

        public void Dispose()
        {
            _stop = true;
            lock (Lock) if (Debugger.Broken) Debugger.Continue();
            _thread.Join(10000);
        }
    }

    /// <summary>The app as the servers see it, for a console the test runs.</summary>
    internal sealed class TestHost(Func<DebugTarget?> acquire, string? romPath) : IDebugHost
    {
        public string? RefusalText;
        public int Acquired;
        public DebugTarget? Acquire(out string? refusal)
        {
            refusal = RefusalText;
            if (refusal != null) return null;
            Acquired++;
            return acquire();
        }
        public string? RomPath => romPath;
        public long GameKey => 1;
        public bool LoadGame(string path, out string? error) { error = "the test loads nothing"; return false; }
        public string? Refusal => RefusalText;
        public StrictLog? StrictLog => null;
        public bool SetStrict(bool on, out string? error) { error = "not in this test"; return false; }
        public string Profile(string command) => "not in this test";
    }

    // ---------------------------------------------------------------- symbol files

    static void Ld65()
    {
        var (_, labels) = NesProgram("ide.s");
        var map = new SourceMap();
        string dir = Path.GetFullPath(Fixture(""));
        Ld65DbgReader.Read(File.ReadAllText(Fixture("ide.dbg")), map, 16, dir);
        Check(map.Resolve("bump") == labels["bump"] && map.Resolve("main") == labels["main"] && map.Resolve("reset") == labels["reset"],
            $"ld65 .dbg: the hand-made debug file's labels match the assembled program (bump ${map.Resolve("bump") ?? -1:X})");
        var at = map.EntryAt(0xC014);
        Check(at is { } e && e.Location.Line == 13 && e.Address == 0xC013 && e.RomOffset == 0x13 && Path.GetFileName(e.Location.File) == "ide.s",
            $"ld65 .dbg: the second byte of inc $10 is line 13, ROM offset $13 (got {at})");
        Check(Path.IsPathRooted(map.LineAt(0xC000)?.File ?? ""), "ld65 .dbg: a source file beside the debug file gets its full path");
        var rows = map.AddressesFor(Path.Combine(dir, "ide.s"), 13, out int line);
        Check(rows.Count == 1 && rows[0].Address == 0xC013 && line == 13, "ld65 .dbg: line 13 is at $C013");
        rows = map.AddressesFor("IDE.S", 3, out line);
        Check(rows.Count == 1 && rows[0].Address == 0xC000 && line == 4, $"ld65 .dbg: a line with no code moves to the next one with code (3 -> {line}), by file name alone");
        Check(map.FunctionAt(0xC017)?.Name == "bump", "ld65 .dbg: $C017 (rts) is in bump");
        // the same address in another bank is another line
        var banked = new SourceMap();
        Ld65DbgReader.Read("""
            file	id=0,name="b.s"
            seg	id=0,name="BANK0",start=0x8000,size=0x4000,type=ro,ooffs=16
            seg	id=1,name="BANK1",start=0x8000,size=0x4000,type=ro,ooffs=16400
            span	id=0,seg=0,start=0,size=3
            span	id=1,seg=1,start=0,size=3
            line	id=0,file=0,line=10,span=0
            line	id=1,file=0,line=20,span=1
            """, banked);
        Check(banked.LineAt(0x8000, 0)?.Line == 10 && banked.LineAt(0x8000, 0x4000)?.Line == 20,
            "ld65 .dbg: $8000 in bank 0 and in bank 1 are different lines (by ROM offset)");
    }

    static void TextSymbols(string tmp)
    {
        var map = new SourceMap();
        SymbolTextReaders.ReadSym("""
            ; RGBDS
            00:0150 Start
            01:4000 BankedThing
            00:C000 wVar
            """, map, SymbolSystem.GameBoy);
        var banked = map.FindSymbol("BankedThing");
        Check(map.Resolve("Start") == 0x150 && banked is { Address: 0x4000, RomOffset: 0x4000 } && map.FindSymbol("wVar")?.RomOffset == -1,
            $"RGBDS .sym: bank:address labels, ROM bank 1 at offset $4000, WRAM with none (got {banked})");
        map = new SourceMap();
        SymbolTextReaders.ReadSym("""
            [labels]
            00:8000 reset
            02:8010 far_sub
            [source files]
            0000 1234abcd main.asm
            [addr-to-line mapping]
            00:8000 0000:00000005
            """, map, SymbolSystem.Snes);
        Check(map.Resolve("far_sub") == 0x028010 && map.LineAt(0x8000)?.Line == 5,
            $"WLA-DX .sym (v2): labels with banks, and its address-to-line section (got far_sub {map.Resolve("far_sub") ?? -1:X}, line {map.LineAt(0x8000)?.Line})");
        map = new SourceMap();
        SymbolTextReaders.ReadRgbdsMap("""
            ROM0 bank #0:
              SECTION: $0150-$01FF ($00b0 bytes) ["Main"]
                       $0150 = Init
                       $0160 = Loop
            ROMX bank #2:
              SECTION: $4000-$40FF ($0100 bytes) ["Data"]
                       $4000 = Table
            """, map);
        Check(map.Resolve("Loop") == 0x160 && map.FindSymbol("Table") is { Address: 0x4000, RomOffset: 0x8000 },
            $"RGBDS .map: labels under their banks (Table at ROM offset {map.FindSymbol("Table")?.RomOffset ?? -1:X})");
        map = new SourceMap();
        SymbolTextReaders.ReadNoi("DEF _main 0x200\nDEF _counter 0xC000\nDEF _far 0x24010\nLOAD x.ihx\n", map, SymbolSystem.GameBoy);
        Check(map.Resolve("_main") == 0x200 && map.Resolve("_counter") == 0xC000 && map.FindSymbol("_far") is { Address: 0x4010, RomOffset: 0x8010 },
            "SDCC .noi: DEF lines, a bank in the high bits");
        map = new SourceMap();
        SymbolTextReaders.ReadCdb("F:G$main$0_0$0({2}DF,SV:S),C,0,0,0,0,0\nL:G$main$0_0$0:200\nL:C$main.c$12$1_0$4:204\n", map, SymbolSystem.Generic);
        Check(map.FindSymbol("main") is { Address: 0x200, Kind: SourceSymbolKind.Function } && map.LineAt(0x204) is { Line: 12 } l && l.File == "main.c",
            "SDCC .cdb: a function's label and a C line record");
        // damaged files are warnings, never exceptions
        map = new SourceMap();
        string bad = Path.Combine(tmp, "bad.elf");
        File.WriteAllBytes(bad, [0x7F, 0x45, 0x4C, 0x46, 1, 1, 1, 0]); // an ELF header cut short
        string odd = Path.Combine(tmp, "odd.dbg");
        File.WriteAllText(odd, "line\tid=0,file=9,line=-4,span=77\nseg\tid=x\nspan\tid=1,seg=5\n");
        bool threw = false;
        try
        {
            SourceMapLoader.Load(map, bad, SymbolSystem.Generic);
            SourceMapLoader.Load(map, odd, SymbolSystem.Nes);
        }
        catch (InvalidDataException) { threw = true; }
        Check(!threw && map.Warnings.Count == 1 && map.LineCount == 0, $"a damaged symbol file is a warning, not an exception; nonsense records are skipped ({map.Warnings.Count} warning(s))");
    }

    // ---------------------------------------------------------------- the profiler

    static void Profiler()
    {
        var (ines, labels) = NesProgram("ide.s");
        using var rig = new NesRig(ines);
        var t = rig.Target();
        var profiler = new CycleProfiler(1, null);
        lock (rig.Lock) t.Observer = profiler;
        Thread.Sleep(300);
        lock (rig.Lock) t.Observer = null;
        long bump = profiler.CyclesIn(0, labels["bump"], labels["nmi"] - 1);
        long main = profiler.CyclesIn(0, labels["main"], labels["bump"] - 1);
        var map = new SourceMap();
        Ld65DbgReader.Read(File.ReadAllText(Fixture("ide.dbg")), map);
        var report = profiler.Report(0, map);
        var b = report.Find(r => r.Name == "bump");
        long calls = b.Instructions / 3; // inc, inc, rts: the calls counted by instructions, not by clocks
        // bump: inc zp (5) + inc zp (5) + rts (6) = 16; main: jsr (6) + lda zp (3) + sta abs (4) + jmp abs (3) = 16 (the 6502's
        // documented times; no interrupts, no DMA in this program)
        Check(calls > 1000 && Math.Abs(bump - calls * 16) <= 16 && Math.Abs(main - calls * 16) <= 32,
            $"profiler: bump takes 16 clocks a call and the main loop 16 ({calls} calls, bump {bump}, main {main})");
        Check(b.Cycles == bump && report.Count >= 2 && Math.Abs(b.Percent - 50) < 2,
            $"profiler: the report groups the clocks by function from the symbols (bump {b.Cycles}, {b.Percent:F1}%)");
    }
}
