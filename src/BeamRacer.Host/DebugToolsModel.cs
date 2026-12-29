using System.Globalization;
using System.Text;
using NesCore;

namespace NesEmu;

/// <summary>
/// What the Debug menu's NES debugger, processor debugger, code/data logger, CPU / PPU status and audio viewer windows say and
/// compute, the same in the Windows app (NesEmu/Viewers) and the cross-platform app (BeamRacer.Avalonia): the menu texts and
/// tips, the status text, the logger's map colours and the audio viewer's mute and solo mask.
/// </summary>
public static class DebugToolsModel
{
    // ---- the Debug menu
    public const string DebuggerTip = "Step through the game's code; breakpoints and watches.";
    public const string CdlTip = "Log which ROM bytes run as code and which are read as data.";
    public const string StatusTip = "CPU registers and PPU state, updated live.";
    public const string AudioTip = "Each sound channel's wave; mute or solo channels.";

    // ---- the NES debugger
    public const string GotoTip = "A label, or a hex address (with or without $). The disassembly shows it.";
    public const string GoTip = "Show the address or label typed beside it in the disassembly (Enter).";
    public const string ToPcTip = "Show the instruction the CPU runs next.";
    public const string TraceTip = "Write every instruction to a log file.";
    public const string WatchReadTip = "A watch added with +Watch stops on reads.";
    public const string WatchWriteTip = "A watch added with +Watch stops on writes.";
    public const string AddAddressTip = "An address or label ($C000), or a range for a watchpoint ($0000-$00FF); then +BP or +Watch.";
    public const string AddBreakTip = "Stop when this address runs.";
    public const string AddWatchTip = "Stop when this address range is read or written (R / W).";
    public const string RemoveTip = "Remove the selected breakpoint or watchpoint (Delete).";
    public const string ClearLogTip = "Empty the log of logpoint messages.";
    public const string NmiTip = "Stop when the NMI (the start of vertical blank) is taken.";
    public const string IrqTip = "Stop when an IRQ is taken.";
    public const string BrkTip = "Stop on a BRK instruction.";
    public const string RegisterTip = "Type a hex value and press Enter to change the register while stopped.";
    public const string DisasmTip = "Click a line to select it; click the margin or press F9 to toggle a breakpoint.";
    public const string StackTip = "The bytes on the stack, from the top ($0100 + SP + 1).";

    /// <summary>The flag boxes' tips, N V - B D I Z C.</summary>
    public static readonly string[] FlagTips =
    [
        "N, negative: bit 7 of the last result. Click to change it while stopped.",
        "V, overflow: the last signed sum went out of range. Click to change it while stopped.",
        "Unused bit 5 of the status register.",
        "B, break: set in the copy pushed by BRK and PHP. Click to change it while stopped.",
        "D, decimal mode: kept, but the NES's CPU has no decimal arithmetic. Click to change it while stopped.",
        "I, interrupt disable: IRQs wait while it is set. Click to change it while stopped.",
        "Z, zero: the last result was zero. Click to change it while stopped.",
        "C, carry: the carry or borrow of the last sum or shift. Click to change it while stopped.",
    ];

    /// <summary>The breakpoint list's columns: header, tip.</summary>
    public static readonly (string Header, string Tip)[] BreakColumns =
    [
        ("Type", "Execute (a breakpoint), Logpoint or Watch. Untick a row to turn it off."),
        ("Address", "The address or range it watches."),
        ("Mode", "x: stops when the address runs. R, W: a watch stops on reads, writes or both."),
        ("Condition / log", "The condition that must hold, or the message a logpoint writes (right-click > Properties)."),
        ("Hits", "How many times it was hit (right-click > Reset hit counts)."),
    ];

    /// <summary>A breakpoint row's cells: type, address with its label, mode, condition and log, hits.</summary>
    public static string[] BreakRow(Debugger dbg, BreakItem item)
    {
        ArgumentNullException.ThrowIfNull(dbg);
        ArgumentNullException.ThrowIfNull(item);
        string Cond() => item.Condition + (item.BreakAfter > 1 ? $" [after {item.BreakAfter}]" : "") + (item.LogMessage.Length > 0 ? $" LOG: {item.LogMessage}" : "");
        string Lbl(ushort a) => dbg.Symbols.Label(a) is { } l ? " " + l : "";
        string hits = item.HitCount.ToString(CultureInfo.InvariantCulture);
        return item switch
        {
            Breakpoint b => [b.LogMessage.Length > 0 ? "Logpoint" : "Execute", "$" + b.Address.ToString("X4", CultureInfo.InvariantCulture) + Lbl(b.Address), "x", Cond(), hits],
            Watchpoint w => ["Watch", w.Start == w.End ? "$" + w.Start.ToString("X4", CultureInfo.InvariantCulture) + Lbl(w.Start) : $"${w.Start:X4}-${w.End:X4}",
                (w.Read ? "R" : "") + (w.Write ? "W" : ""), Cond(), hits],
            _ => ["", "", "", Cond(), hits],
        };
    }

    /// <summary>Every breakpoint, then every watchpoint, as the list shows them.</summary>
    public static List<BreakItem> BreakItems(Debugger dbg)
    {
        ArgumentNullException.ThrowIfNull(dbg);
        var items = new List<BreakItem>();
        items.AddRange(dbg.Breakpoints.ToArray());
        items.AddRange(dbg.Watchpoints.ToArray());
        return items;
    }

    /// <summary>Reads "addr" or "addr-addr" (hex or labels) for the add row; false when either side is not an address.</summary>
    public static bool TryRange(Debugger dbg, string? text, out ushort start, out ushort end)
    {
        ArgumentNullException.ThrowIfNull(dbg);
        start = end = 0;
        var parts = (text ?? "").Split('-');
        if (parts.Length is < 1 or > 2 || !dbg.TryParseAddress(parts[0], out start)) return false;
        end = start;
        return parts.Length == 1 || dbg.TryParseAddress(parts[1], out end);
    }

    /// <summary>The 8-byte rows of the stack from SP + 1 (at most 64 bytes).</summary>
    public static string Stack(Nes nes, string newLine = "\n")
    {
        ArgumentNullException.ThrowIfNull(nes);
        var sb = new StringBuilder();
        int sp = nes.Cpu.SP;
        for (int i = sp + 1; i <= 0xFF && i <= sp + 64; i++)
        {
            if (((i - sp - 1) & 7) == 0) { if (i > sp + 1) sb.Append(newLine); sb.Append(CultureInfo.InvariantCulture, $"{0x100 + i:X4}: "); }
            sb.Append(nes.Peek((ushort)(0x100 + i)).ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
        }
        return sb.ToString();
    }

    /// <summary>The beam's place and the CPU's cycles, two lines.</summary>
    public static string Beam(Nes nes, string newLine = "\n")
    {
        ArgumentNullException.ThrowIfNull(nes);
        var p = nes.Ppu;
        return $"Scanline {p.Scanline,3}  Dot {p.Dot,3}  Frame {p.FrameCount}{newLine}CPU cycles {nes.CycleCount}";
    }

    /// <summary>The status line under the NES debugger.</summary>
    public static string DebuggerStatus(EmulatorHost host, Debugger dbg, int selected)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(dbg);
        var nes = host.Nes;
        var srcLine = selected >= 0 ? dbg.Symbols.SourceLine((ushort)selected) : null;
        string src = srcLine != null ? $"   [{Path.GetFileName(srcLine.Value.File)}:{srcLine.Value.Line}]" : "";
        return !nes.IsLoaded ? "No ROM loaded"
            : dbg.Broken ? $"Stopped: {dbg.ReasonText}   PC=${nes.Cpu.PC:X4}{src}"
            : host.Paused ? "Emulation paused (P) - step commands advance one frame at a time" : "Running";
    }

    /// <summary>The address of the instruction <paramref name="lines"/> lines above <paramref name="addr"/>'s line, for showing it a
    /// few lines below the top of the disassembly; <paramref name="addr"/> itself when nothing lines up.</summary>
    public static ushort StartAbove(Debugger dbg, ushort addr, int lines = 6)
    {
        ArgumentNullException.ThrowIfNull(dbg);
        for (int back = 12; back <= 36; back++)
        {
            ushort s = (ushort)(addr - back);
            var starts = new List<ushort>();
            ushort cur = s;
            for (int guard = 0; guard < 64 && (ushort)(cur - s) < back; guard++) { starts.Add(cur); cur = (ushort)(cur + Length(dbg, cur)); }
            if (cur == addr && starts.Count >= 1) return starts[Math.Max(0, starts.Count - lines)];
        }
        return addr;
    }

    /// <summary>The instruction before <paramref name="addr"/> (the line above when scrolling up).</summary>
    public static ushort Previous(Debugger dbg, ushort addr)
    {
        ArgumentNullException.ThrowIfNull(dbg);
        for (int back = 3; back >= 1; back--)
        {
            ushort s = (ushort)(addr - back);
            if ((ushort)(s + Length(dbg, s)) == addr) return s;
        }
        return (ushort)(addr - 1);
    }

    /// <summary>The instruction's length at <paramref name="addr"/> (at least 1).</summary>
    public static int Length(Debugger dbg, ushort addr)
    {
        ArgumentNullException.ThrowIfNull(dbg);
        try { dbg.Disassemble(addr, out int l); return Math.Max(1, l); }
        catch (IndexOutOfRangeException) { return 1; }
    }

    /// <summary>The instruction's bytes as the disassembly shows them ("A9 10   ").</summary>
    public static string Bytes(Nes nes, ushort addr, int len)
    {
        ArgumentNullException.ThrowIfNull(nes);
        var sb = new StringBuilder();
        for (int i = 0; i < 3; i++) sb.Append(i < len ? nes.Peek((ushort)(addr + i)).ToString("X2", CultureInfo.InvariantCulture) + " " : "   ");
        return sb.ToString();
    }

    // ---- the processor debugger (the systems other than the NES)
    public const string CpuChoiceTip = "The processor to show and step.";
    public const string CpuKindTip = "Exec stops before an instruction at the address; read and write stop after the instruction that reads or writes it.";
    public const string CpuConditionTip = "Registers by name, $hex or decimal numbers, [address] for a byte of memory, and C operators (== != < > && || & | + -).";
    public const string CpuAddressTip = "A hex address, or first-last.";
    public const string CpuGotoTip = "Show the disassembly from this hex address (empty: follow the PC).";
    public const string CpuAddTip = "Add the breakpoint: the kind, the address or range and the condition (empty: always).";
    public const string CpuRemoveTip = "Remove the selected breakpoints.";
    public const string CpuTraceTip = "Log every instruction of every processor to a file.";
    public const string CpuSourceTip = "The source line the processor is on, from the game's symbol file.";
    public const string CpuListTip = "The breakpoint: its kind, its address or range and its condition. Tick it to enable it.";
    public const string CpuHitsTip = "How many times it has stopped the console.";
    public const string StopFirst = "Stop the console first (Break or a breakpoint)";
    public const string CpuAfterTip = "Stop only from this hit on (empty or 0: every time).";
    public const string CpuLogTip = "A logpoint: write this to the log and run on. {A} puts in a value in hex, {A:D} in decimal.";
    public const string CpuFrameTip = "Run to the first instruction of the next frame.";
    public const string CpuScanlineTip = "Run to the next line, or to the line typed beside it.";
    public const string CpuLineTip = "A line number (decimal) for Scanline; empty: the next line.";
    public const string CpuCdlTip = "Log which ROM bytes run as code and which are read as data; save and load .cdl files.";
    public const string CpuSymbolsTip = "Load labels from a symbol file: dbg, elf, sym, map, noi or cdb.";
    public const string CpuLogListTip = "What the logpoints wrote, newest last.";
    public const string CpuTraceCpuTip = "Log only this processor's instructions, or every processor's.";
    public const string CpuTraceRangeTip = "Log only instructions in this hex range (first-last); empty: everywhere.";
    public const string CpuTraceCondTip = "Log only while this condition holds; empty: always.";
    public const string CpuNoRaster = NesCore.Inspect.Cpu.CpuDebugView.NoRaster;
    public const string CpuNoCdl = NesCore.Inspect.Cpu.CpuDebugView.NoCdl;
    public const string CpuCdlFileType = "Code/data log (*.cdl)";
    public const string CpuCdlHelp = NesCore.Inspect.Cpu.CpuDebugView.CdlHelp;

    /// <summary>The processor debugger can log <paramref name="core"/>'s ROM.</summary>
    public static bool CpuCanLog(NesCore.Systems.IConsoleCore? core) =>
        NesCore.Inspect.Cpu.CpuDebugOwner.DebuggerOf(core) is NesCore.Inspect.Cpu.ICodeDataMap { CdlRomLength: > 0 };

    // ---- the code/data logger
    public const string CdlToggleTip = "Mark each byte of the game as code or data as the game runs it or reads it.";
    public const string CdlResetTip = "Forget what was logged so far.";
    public const string CdlSaveTip = "Save the log to a .cdl file.";
    public const string CdlLoadTip = "Load a log saved before (.cdl).";
    public const string CdlMapTip = "The game's program ROM: green is code it ran, blue is data it read, dark is not seen yet.";
    public const string CdlHelp = "Logging runs through the debugger loop (rewind is suspended). The CDL also drives the debugger: known data is shown as .db.";
    public const string CdlIdle = "Not logging. Press Start, play the game, then save the .cdl.";
    public const string CdlFileType = "FCEUX code/data log (*.cdl)";

    /// <summary>The logger's file name for the game.</summary>
    public static string CdlFileName(EmulatorHost host) => (host is { RomName.Length: > 0 } ? host.RomName : "rom") + ".cdl";

    /// <summary>Columns of the logger's map.</summary>
    public const int CdlMapColumns = 128;

    /// <summary>The logger's map: one cell per run of program ROM bytes, 0xAARRGGBB (green: mostly code, blue: mostly data, 0:
    /// nothing seen), <see cref="CdlMapColumns"/> to a row, at most 64 rows.</summary>
    public static uint[] CdlMap(Cdl cdl, out int rows)
    {
        ArgumentNullException.ThrowIfNull(cdl);
        return CdlMap(cdl.Prg, Cdl.Code | Cdl.IndirectCode, Cdl.Data | Cdl.IndirectData | Cdl.Pcm, out rows);
    }

    /// <summary>The processor debugger's logger map (<see cref="NesCore.Inspect.Cpu.CodeDataLog"/>), drawn as the NES's.</summary>
    public static uint[] CdlMap(NesCore.Inspect.Cpu.CodeDataLog cdl, out int rows)
    {
        ArgumentNullException.ThrowIfNull(cdl);
        return CdlMap(cdl.Flags, NesCore.Inspect.Cpu.CodeDataLog.Code, NesCore.Inspect.Cpu.CodeDataLog.Data, out rows);
    }

    static uint[] CdlMap(byte[] flags, int codeMask, int dataMask, out int rows)
    {
        int len = flags.Length;
        rows = 0;
        if (len == 0) return [];
        int bytesPerCell = Math.Max(64, len / (CdlMapColumns * 64));
        int cells = (len + bytesPerCell - 1) / bytesPerCell;
        rows = (cells + CdlMapColumns - 1) / CdlMapColumns;
        var map = new uint[rows * CdlMapColumns];
        for (int c = 0; c < cells; c++)
        {
            int code = 0, data = 0, st = c * bytesPerCell, en = Math.Min(len, st + bytesPerCell);
            for (int i = st; i < en; i++)
            {
                byte b = flags[i];
                if ((b & codeMask) != 0) code++;
                else if ((b & dataMask) != 0) data++;
            }
            if (code + data == 0) continue;
            double cf = code / (double)(en - st), df = data / (double)(en - st);
            map[c] = code >= data
                ? 0xFF000000u | (uint)(40 + (int)(215 * Math.Min(1, cf * 1.5))) << 16 | 200u << 8 | 60u
                : 0xFF000000u | 50u << 16 | 120u << 8 | (uint)(60 + (int)(195 * Math.Min(1, df * 1.5)));
        }
        return map;
    }

    // ---- the audio viewer
    public const string MuteSoloTip = "Mute and Solo change the sound you hear until this window closes.";

    /// <summary>The channels to mute: every channel not soloed when any is, else the muted ones.</summary>
    public static int MuteMask(IReadOnlyList<bool> mute, IReadOnlyList<bool> solo)
    {
        ArgumentNullException.ThrowIfNull(mute);
        ArgumentNullException.ThrowIfNull(solo);
        int s = 0, m = 0, n = Math.Min(mute.Count, solo.Count);
        for (int i = 0; i < n; i++) { if (solo[i]) s |= 1 << i; if (mute[i]) m |= 1 << i; }
        return s != 0 ? ~s & ((1 << n) - 1) : m;
    }

    /// <summary>The scopes' colours, 0xAARRGGBB, by channel.</summary>
    public static readonly uint[] ScopeColours = [0xFFE05050, 0xFFE09040, 0xFF50C060, 0xFFA0A0A0, 0xFFA060E0, 0xFF40B0E0, 0xFFF0F060];

    // ---- CPU / PPU status (the NES)

    /// <summary>The CPU / PPU status window's text: the CPU, the PPU, the cartridge, 16 instructions from the PC and the emulator
    /// (under the emulation lock).</summary>
    public static string NesStatus(EmulatorHost host, string newLine = "\n")
    {
        ArgumentNullException.ThrowIfNull(host);
        var sb = new StringBuilder();
        var nes = host.Nes;
        void L(string s = "") => sb.Append(s).Append(newLine);
        if (!nes.IsLoaded) { L("No ROM loaded."); return sb.ToString(); }
        var c = nes.Cpu; var p = nes.Ppu; var cart = nes.Cart!;
        var inv = CultureInfo.InvariantCulture;
        L("== CPU ==");
        L(string.Create(inv, $"PC ${c.PC:X4}   A ${c.A:X2}   X ${c.X:X2}   Y ${c.Y:X2}"));
        L(string.Create(inv, $"SP ${c.SP:X2}   P ${c.P:X2}  [{Flags(c.P)}]") + (c.Jammed ? "  JAMMED" : ""));
        L(string.Create(inv, $"Cycles {nes.CycleCount}"));
        L($"IRQ line: {(nes.IrqLine ? "on" : "off")}   NMI line: {(nes.NmiLine ? "on" : "off")}");
        L();
        L("== PPU ==");
        L(string.Create(inv, $"Scanline {p.Scanline,3}   Dot {p.Dot,3}   Frame {p.FrameCount}"));
        L(string.Create(inv, $"PPUCTRL   ${p.Ctrl:X2}  NMI={(p.Ctrl >> 7) & 1} sprH={(p.Ctrl >> 5) & 1} bgPT={(p.Ctrl >> 4) & 1} spPT={(p.Ctrl >> 3) & 1} inc={((p.Ctrl & 4) != 0 ? 32 : 1)} nt={p.Ctrl & 3}"));
        L(string.Create(inv, $"PPUMASK   ${p.Mask:X2}  bg={(p.Mask >> 3) & 1} spr={(p.Mask >> 4) & 1} bgL={(p.Mask >> 1) & 1} sprL={(p.Mask >> 2) & 1} gray={p.Mask & 1}"));
        L(string.Create(inv, $"PPUSTATUS ${p.Status:X2}  vblank={(p.Status >> 7) & 1} spr0={(p.Status >> 6) & 1} ovf={(p.Status >> 5) & 1}"));
        L(string.Create(inv, $"V ${p.V:X4}   T ${p.T:X4}   fineX {p.FineX}   W {(p.W ? 1 : 0)}"));
        L();
        L("== Cartridge ==");
        L($"ROM       {host.RomName}");
        L(string.Create(inv, $"Mapper    {cart.MapperNumber} ({nes.Mapper.Name})") + (cart.SubMapper != 0 ? string.Create(inv, $" sub {cart.SubMapper}") : ""));
        L($"Mirroring {nes.Mapper.Mirroring}");
        if (cart.DbMatch is { } db) L($"Game DB   {db}" + (cart.DbApplied ? " (applied)" : cart.IsNes20 ? " (NES 2.0 header kept)" : ""));
        L(string.Create(inv, $"PRG {cart.Prg.Length / 1024} KB   CHR {cart.Chr.Length / 1024} KB{(cart.ChrIsRam ? " (RAM)" : "")}   PRG RAM {cart.Mapper.SaveRam.Length / 1024} KB{(cart.HasBattery ? " (battery)" : "")}"));
        L();
        L("== Disassembly (from PC) ==");
        ushort addr = c.PC;
        for (int i = 0; i < 16; i++)
        {
            string d;
            int len;
            try { d = Disassembler.Disassemble(a => nes.Peek(a), addr, out len); }
            catch (IndexOutOfRangeException) { d = "???"; len = 1; }
            if (len < 1) len = 1;
            L(string.Create(inv, $"{(i == 0 ? ">" : " ")}{addr:X4}  {d}"));
            addr = (ushort)(addr + len);
        }
        L();
        L("== Emulator ==");
        sb.Append(string.Create(inv, $"{host.Fps:0.0} fps   {(host.Paused ? "paused" : "running")}   speed {(host.SpeedPercent == 0 ? "unlimited" : host.SpeedPercent + "%")}{(host.RateText is { Length: > 0 } rt ? "   " + rt : "")}")).Append(newLine);
        return sb.ToString();
    }

    static string Flags(byte p)
    {
        const string names = "NV-BDIZC";
        var sb = new StringBuilder(8);
        for (int i = 0; i < 8; i++) sb.Append((p & (0x80 >> i)) != 0 ? names[i] : '.');
        return sb.ToString();
    }
}
