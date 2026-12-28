using System.Buffers.Binary;
using System.Text;

namespace NesCore.Inspect.Source;

/// <summary>
/// A minimal ELF reader (the System V ABI's "Object Files" chapter): the header, the section headers with their names, and the
/// symbol table, for 32- and 64-bit files of either byte order. Enough to find a program's functions and its DWARF sections
/// (<see cref="DwarfLineReader"/>); it does not load or relocate anything. Every offset and size is checked against the file:
/// a damaged file throws <see cref="InvalidDataException"/>.
/// </summary>
public sealed class ElfImage
{
    /// <summary>One section header.</summary>
    public sealed record Section(string Name, uint Type, ulong Flags, ulong Address, ulong Offset, ulong Size, uint Link, ulong EntrySize);

    /// <summary>One symbol table entry (<see cref="Type"/>: 1 object, 2 function; <see cref="SectionIndex"/> 0 when undefined).</summary>
    public sealed record Symbol(string Name, ulong Value, ulong Size, byte Type, byte Bind, ushort SectionIndex);

    readonly byte[] _data;

    /// <summary>64-bit file (ELFCLASS64).</summary>
    public bool Is64 { get; }
    /// <summary>Big-endian file (ELFDATA2MSB: the 68000's).</summary>
    public bool BigEndian { get; }
    /// <summary>e_machine: 40 ARM, 4 68000, 6502 for llvm-mos's MOS, 220 Z80.</summary>
    public ushort Machine { get; }
    /// <summary>The entry point.</summary>
    public ulong Entry { get; }
    public IReadOnlyList<Section> Sections { get; }
    public IReadOnlyList<Symbol> Symbols { get; }

    /// <summary>e_machine values this reader names.</summary>
    public const ushort MachineM68k = 4, MachineArm = 40, MachineZ80 = 220, MachineMos = 6502;

    /// <summary>The ELF file signature, for telling an ELF file from a text symbol file.</summary>
    public static bool IsElf(ReadOnlySpan<byte> data) => data.Length >= 4 && data[0] == 0x7F && data[1] == (byte)'E' && data[2] == (byte)'L' && data[3] == (byte)'F';

    public ElfImage(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        if (!IsElf(data) || data.Length < 52) throw new InvalidDataException("Not an ELF file");
        Is64 = data[4] switch { 1 => false, 2 => true, _ => throw new InvalidDataException("ELF class is neither 32 nor 64 bit") };
        BigEndian = data[5] switch { 1 => false, 2 => true, _ => throw new InvalidDataException("ELF byte order is unknown") };
        if (Is64 && data.Length < 64) throw new InvalidDataException("ELF header is cut short");
        Machine = U16(18);
        Entry = Is64 ? U64(24) : U32(24);
        ulong shoff = Is64 ? U64(40) : U32(32);
        int shentsize = U16(Is64 ? 58 : 46);
        int shnum = U16(Is64 ? 60 : 48);
        int shstrndx = U16(Is64 ? 62 : 50);
        var sections = new List<Section>();
        if (shoff != 0 && shnum > 0)
        {
            if (shentsize < (Is64 ? 64 : 40)) throw new InvalidDataException("ELF section header size is too small");
            Check(shoff, (ulong)shnum * (ulong)shentsize);
            var raw = new List<(uint Name, Section S)>();
            for (int i = 0; i < shnum; i++)
            {
                int at = (int)(shoff + (ulong)(i * shentsize));
                uint name = U32(at);
                uint type = U32(at + 4);
                Section s = Is64
                    ? new Section("", type, U64(at + 8), U64(at + 16), U64(at + 24), U64(at + 32), U32(at + 40), U64(at + 56))
                    : new Section("", type, U32(at + 8), U32(at + 12), U32(at + 16), U32(at + 20), U32(at + 24), U32(at + 36));
                raw.Add((name, s));
            }
            Section? strtab = shstrndx < raw.Count ? raw[shstrndx].S : null;
            foreach (var (name, s) in raw) sections.Add(s with { Name = strtab != null ? CString(strtab, name) : "" });
        }
        Sections = sections;
        Symbols = ReadSymbols();
    }

    /// <summary>The bytes of the named section (empty when it is missing or has no bytes in the file, as .bss).</summary>
    public ReadOnlySpan<byte> SectionData(string name)
    {
        foreach (var s in Sections)
            if (s.Name == name) return Data(s);
        return [];
    }

    ReadOnlySpan<byte> Data(Section s)
    {
        if (s.Type == 8) return []; // SHT_NOBITS
        Check(s.Offset, s.Size);
        return _data.AsSpan((int)s.Offset, (int)s.Size);
    }

    List<Symbol> ReadSymbols()
    {
        var list = new List<Symbol>();
        foreach (var tab in Sections)
        {
            if (tab.Type != 2) continue; // SHT_SYMTAB
            if (tab.Link >= Sections.Count) throw new InvalidDataException("ELF symbol table names a missing string table");
            var strings = Sections[(int)tab.Link];
            int entry = Is64 ? 24 : 16;
            var data = Data(tab);
            for (int at = 0; at + entry <= data.Length; at += entry)
            {
                int o = (int)tab.Offset + at;
                uint name = U32(o);
                ulong value, size; byte info; ushort shndx;
                if (Is64) { info = _data[o + 4]; shndx = U16(o + 6); value = U64(o + 8); size = U64(o + 16); }
                else { value = U32(o + 4); size = U32(o + 8); info = _data[o + 12]; shndx = U16(o + 14); }
                string n = CString(strings, name);
                if (n.Length == 0) continue;
                list.Add(new Symbol(n, value, size, (byte)(info & 15), (byte)(info >> 4), shndx));
            }
        }
        return list;
    }

    /// <summary>A NUL-terminated string at <paramref name="offset"/> of a string section (empty when out of range).</summary>
    public string CString(Section strings, ulong offset)
    {
        ArgumentNullException.ThrowIfNull(strings);
        if (offset >= strings.Size) return "";
        var d = Data(strings);
        return CString(d, (int)offset);
    }

    /// <summary>A NUL-terminated UTF-8 string at <paramref name="offset"/> of <paramref name="d"/> (empty when out of range).</summary>
    public static string CString(ReadOnlySpan<byte> d, int offset)
    {
        if ((uint)offset >= (uint)d.Length) return "";
        int end = d[offset..].IndexOf((byte)0);
        if (end < 0) end = d.Length - offset;
        return Encoding.UTF8.GetString(d.Slice(offset, end));
    }

    void Check(ulong offset, ulong size)
    {
        if (offset > (ulong)_data.Length || size > (ulong)_data.Length - offset)
            throw new InvalidDataException("ELF section lies outside the file");
    }

    ushort U16(int at) { Bounds(at, 2); return BigEndian ? BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(at)) : BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(at)); }
    uint U32(int at) { Bounds(at, 4); return BigEndian ? BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(at)) : BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(at)); }
    ulong U64(int at) { Bounds(at, 8); return BigEndian ? BinaryPrimitives.ReadUInt64BigEndian(_data.AsSpan(at)) : BinaryPrimitives.ReadUInt64LittleEndian(_data.AsSpan(at)); }

    void Bounds(int at, int n)
    {
        if (at < 0 || at > _data.Length - n) throw new InvalidDataException("ELF file is cut short");
    }

    /// <summary>Reads <paramref name="data"/> into <paramref name="map"/>: the function and object symbols, and the DWARF line table
    /// when the file has one. Thumb function addresses lose their low bit.</summary>
    public static void Read(byte[] data, SourceMap map, string? baseDir = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        var elf = new ElfImage(data);
        foreach (var s in elf.Symbols)
        {
            if (s.SectionIndex == 0 || s.Type is not (1 or 2 or 0) || s.Bind > 2) continue; // defined objects, functions and labels
            if (s.Name.StartsWith('$')) continue; // ARM mapping symbols ($a, $t, $d)
            ulong v = s.Value;
            if (s.Type == 2 && elf.Machine == MachineArm) v &= ~1UL;
            map.AddSymbol(s.Name, (long)v, (long)s.Size, -1, s.Type switch { 2 => SourceSymbolKind.Function, 1 => SourceSymbolKind.Data, _ => SourceSymbolKind.Label });
        }
        var line = elf.SectionData(".debug_line");
        if (line.Length > 0)
            DwarfLineReader.Read(line, elf.SectionData(".debug_line_str"), elf.SectionData(".debug_str"), elf.BigEndian, map, baseDir);
    }
}
