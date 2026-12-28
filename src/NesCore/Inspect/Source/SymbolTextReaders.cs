using System.Globalization;

namespace NesCore.Inspect.Source;

/// <summary>How a symbol file's "bank:address" pairs map to the processor's address and the ROM offset (<see cref="SourceMap"/>).</summary>
public enum SymbolSystem
{
    /// <summary>A flat address space: the bank is ignored, or joined as the address's high bits when the address is 16-bit.</summary>
    Generic,
    /// <summary>NES: ld65's ROM offsets; a bank:address pair has no fixed bank size, so only the address is kept.</summary>
    Nes,
    /// <summary>Game Boy: 16 KiB ROM banks at 4000-7FFF (bank 0 at 0000-3FFF), as RGBDS, WLA-DX and GBDK write them.</summary>
    GameBoy,
    /// <summary>Super NES: the bank is the 65816's bank (address = bank &lt;&lt; 16 | address).</summary>
    Snes,
    /// <summary>Master System, Game Gear, SG-1000: 16 KiB ROM banks seen through the Sega mapper's slots (below C000).</summary>
    MasterSystem,
}

/// <summary>
/// The text symbol files of the assemblers and compilers people use for these consoles. Each reader is tolerant: a line it does
/// not understand is skipped, never an error. The formats are taken from the tools' manuals; the ones not yet checked against real
/// output are marked so in the documentation (docs/site/tools/ide-debugging.md).
/// </summary>
public static class SymbolTextReaders
{
    /// <summary>
    /// "bank:address name" files: RGBDS's .sym, WLA-DX's .sym ([labels], [definitions], [source files] and
    /// [addr-to-line mapping] sections), asar's WLA-style and no$ symbol files; plain "address name", "$address name" and
    /// "name = $address" lines too (bass's and others' simple lists). All numbers hex.
    /// </summary>
    public static void ReadSym(string text, SourceMap map, SymbolSystem system, string? baseDir = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(map);
        string section = "labels";
        var files = new Dictionary<long, string>();
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            int semi = line.IndexOf(';', StringComparison.Ordinal);
            if (semi >= 0) line = line[..semi].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith('['))
            {
                section = line.Trim('[', ']').Trim().ToLowerInvariant();
                continue;
            }
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            switch (section)
            {
                case "labels":
                case "symbols":
                    Label(parts, map, system);
                    break;
                case "definitions":
                    if (parts.Length >= 2 && Hex(parts[0], out long value)) map.AddSymbol(parts[1], value, 0, -1, SourceSymbolKind.Constant);
                    break;
                case "source files":
                case "source files v2":
                    // "id checksum path" (or "id path"): the path is the last field, and may hold spaces
                    if (parts.Length >= 2 && Hex(parts[0], out long id))
                    {
                        int skip = parts.Length >= 3 ? 2 : 1;
                        string path = string.Join(' ', parts.Skip(skip));
                        files[id] = Resolve(path, baseDir);
                    }
                    break;
                case "addr-to-line mapping":
                case "addr-to-line mapping v2":
                    // "bank:address file:line" (hex)
                    if (parts.Length >= 2 && BankAddress(parts[0], system, out long address, out long rom)
                        && parts[1].Split(':') is [var f, var l] && Hex(f, out long fileId) && Hex(l, out long lineNo)
                        && files.TryGetValue(fileId, out var name))
                        map.AddLine(name, (int)Math.Clamp(lineNo, 0, int.MaxValue), address, 0, rom);
                    break;
                default: break; // [breakpoints], [rom checksum], [information] and the like
            }
        }
    }

    static void Label(string[] parts, SourceMap map, SymbolSystem system)
    {
        if (parts.Length >= 3 && parts[1] == "=" && Hex(parts[2], out long eq)) { map.AddSymbol(parts[0], eq); return; }
        if (parts.Length < 2) return;
        string name = parts[1];
        if (parts[0].Contains(':', StringComparison.Ordinal))
        {
            if (BankAddress(parts[0], system, out long address, out long rom)) map.AddSymbol(name, address, 0, rom);
            return;
        }
        if (!Hex(parts[0], out long a)) return;
        // no$sns / asar "bbaaaa name" and plain "aaaa name"
        map.AddSymbol(name, a, 0, system == SymbolSystem.GameBoy && a < 0x8000 ? GbRom(0, a) : -1);
    }

    /// <summary>"bank:address" to the processor's address and the ROM offset (-1 when not banked ROM or not known).</summary>
    static bool BankAddress(string text, SymbolSystem system, out long address, out long rom)
    {
        address = rom = -1;
        var p = text.Split(':');
        if (p.Length != 2 || !Hex(p[0], out long bank) || !Hex(p[1], out long a)) return false;
        switch (system)
        {
            case SymbolSystem.GameBoy:
                address = a;
                rom = a < 0x8000 ? GbRom(bank, a) : -1;
                break;
            case SymbolSystem.MasterSystem:
                address = a;
                rom = a < 0xC000 ? bank * 0x4000 + (a & 0x3FFF) : -1;
                break;
            case SymbolSystem.Snes:
                address = a > 0xFFFF ? a : bank << 16 | a;
                break;
            case SymbolSystem.Nes:
                address = a;
                break;
            default:
                address = a > 0xFFFF || bank == 0 ? a : bank << 16 | a;
                break;
        }
        return true;
    }

    /// <summary>The Game Boy ROM offset of a bank and address (bank 0 at 0000-3FFF, bank n at 4000-7FFF).</summary>
    static long GbRom(long bank, long a) => a < 0x4000 ? a : bank * 0x4000 + (a - 0x4000);

    /// <summary>
    /// RGBDS's .map file: "ROM0 bank #0:" / "ROMX bank #n:" headers, then "$xxxx = name" symbol lines under each section.
    /// </summary>
    public static void ReadRgbdsMap(string text, SourceMap map)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(map);
        long bank = -1;
        bool rom = false;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if ((line.StartsWith("ROM0", StringComparison.Ordinal) || line.StartsWith("ROMX", StringComparison.Ordinal)
                 || line.StartsWith("WRAM", StringComparison.Ordinal) || line.StartsWith("HRAM", StringComparison.Ordinal)
                 || line.StartsWith("SRAM", StringComparison.Ordinal) || line.StartsWith("VRAM", StringComparison.Ordinal)
                 || line.StartsWith("OAM", StringComparison.Ordinal)) && line.EndsWith(':'))
            {
                rom = line.StartsWith("ROM", StringComparison.Ordinal);
                int hash = line.IndexOf('#', StringComparison.Ordinal);
                bank = hash >= 0 && long.TryParse(line[(hash + 1)..^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long b) ? b : 0;
                continue;
            }
            int eq = line.IndexOf(" = ", StringComparison.Ordinal);
            if (!line.StartsWith('$') || eq < 0) continue;
            if (!Hex(line[..eq], out long a)) continue;
            string name = line[(eq + 3)..].Trim();
            if (name.Length == 0) continue;
            map.AddSymbol(name, a, 0, rom && a < 0x8000 ? GbRom(Math.Max(0, bank), a) : -1);
        }
    }

    /// <summary>SDCC's .noi (and GBDK's): "DEF name 0xaddress"; an address above FFFF carries the bank in its high bits.</summary>
    public static void ReadNoi(string text, SourceMap map, SymbolSystem system)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(map);
        foreach (var raw in text.Split('\n'))
        {
            var p = raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 3 || p[0] != "DEF" || !Hex(p[2], out long v)) continue;
            Banked(v, system, out long address, out long rom);
            map.AddSymbol(p[1], address, 0, rom, p[1].StartsWith("l_", StringComparison.Ordinal) || p[1].StartsWith("s_", StringComparison.Ordinal) ? SourceSymbolKind.Constant : SourceSymbolKind.Label);
        }
    }

    /// <summary>
    /// SDCC's .cdb debug file: the linker records "L:G$name$level$block:ADDR" (a global's address), "L:F$file$name$...:ADDR" (a
    /// file-static one) and "L:C$file$line$level$block:ADDR" (a C source line), and "L:A$file$line:ADDR" (an assembler line).
    /// Function records ("F:...") mark names as functions.
    /// </summary>
    public static void ReadCdb(string text, SourceMap map, SymbolSystem system, string? baseDir = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(map);
        var functions = new HashSet<string>(StringComparer.Ordinal);
        var lines = text.Split('\n');
        foreach (var raw in lines)
        {
            string l = raw.Trim();
            if (!l.StartsWith("F:", StringComparison.Ordinal)) continue;
            var f = l[2..].Split('$');
            if (f.Length >= 2) functions.Add(f[0] is "G" ? f[1] : f.Length >= 3 ? f[2] : f[1]);
        }
        foreach (var raw in lines)
        {
            string l = raw.Trim();
            if (!l.StartsWith("L:", StringComparison.Ordinal)) continue;
            int colon = l.LastIndexOf(':');
            if (colon <= 2 || !Hex(l[(colon + 1)..], out long v)) continue;
            var f = l[2..colon].Split('$');
            if (f.Length < 2) continue;
            Banked(v, system, out long address, out long rom);
            switch (f[0])
            {
                case "G":
                    map.AddSymbol(f[1], address, 0, rom, functions.Contains(f[1]) ? SourceSymbolKind.Function : SourceSymbolKind.Data);
                    break;
                case "F" when f.Length >= 3:
                    map.AddSymbol(f[2], address, 0, rom, functions.Contains(f[2]) ? SourceSymbolKind.Function : SourceSymbolKind.Data);
                    break;
                case "C" or "A" when f.Length >= 3 && int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int line):
                    map.AddLine(Resolve(f[1], baseDir), line, address, 0, rom);
                    break;
                default: break; // XG / XF (function ends) and the rest
            }
        }
    }

    static void Banked(long v, SymbolSystem system, out long address, out long rom)
    {
        address = v;
        rom = -1;
        if (system is SymbolSystem.GameBoy or SymbolSystem.MasterSystem && v > 0xFFFF)
        {
            long bank = v >> 16;
            address = v & 0xFFFF;
            rom = system == SymbolSystem.GameBoy ? GbRom(bank, address) : bank * 0x4000 + (address & 0x3FFF);
        }
        else if (system == SymbolSystem.GameBoy && v < 0x4000) rom = v;
    }

    static string Resolve(string name, string? baseDir)
    {
        if (name.Length == 0 || baseDir == null || Path.IsPathRooted(name)) return name;
        try
        {
            string full = Path.GetFullPath(Path.Combine(baseDir, name));
            return File.Exists(full) ? full : name;
        }
        catch (ArgumentException) { return name; } // not a path this system can have: keep it as written
    }

    /// <summary>A hex number with or without "$" or "0x".</summary>
    static bool Hex(string s, out long v)
    {
        s = s.Trim();
        if (s.StartsWith('$')) s = s[1..];
        else if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return long.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) && v >= 0;
    }
}
