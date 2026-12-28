using System.Buffers.Binary;

namespace NesCore.Inspect.Source;

/// <summary>
/// The DWARF line number program (<c>.debug_line</c>), versions 2 to 5, as section 6.2 of the DWARF 4 and DWARF 5 standards gives
/// it: the unit header (with its directory and file tables, in the version 5 entry-format form too), then the state machine run
/// over the standard, extended and special opcodes. Each row that starts a statement becomes a <see cref="SourceMap"/> line, sized up
/// to the next row of its sequence. Our own reader: no DWARF library. Damaged data throws <see cref="InvalidDataException"/>.
/// </summary>
public static class DwarfLineReader
{
    /// <summary>One row of the line table, as the state machine emits it.</summary>
    public readonly record struct Row(ulong Address, string File, int Line, int Column, bool IsStmt, bool EndSequence);

    /// <summary>Reads every unit of <paramref name="section"/> into <paramref name="map"/>. <paramref name="lineStr"/> and
    /// <paramref name="str"/> are .debug_line_str and .debug_str (for version 5's string forms; may be empty).</summary>
    public static void Read(ReadOnlySpan<byte> section, ReadOnlySpan<byte> lineStr, ReadOnlySpan<byte> str, bool bigEndian, SourceMap map, string? baseDir = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        var rows = new List<Row>();
        Rows(section, lineStr, str, bigEndian, rows);
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.EndSequence || !r.IsStmt || r.Line <= 0) continue;
            // the row's bytes run up to the next row with a higher address in the same sequence
            long size = 0;
            for (int j = i + 1; j < rows.Count; j++)
            {
                if (rows[j].Address > r.Address) { size = (long)(rows[j].Address - r.Address); break; }
                if (rows[j].EndSequence) break;
            }
            map.AddLine(Resolve(r.File, baseDir), r.Line, (long)r.Address, size);
        }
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

    /// <summary>Runs every unit's line program and adds its rows to <paramref name="rows"/>.</summary>
    public static void Rows(ReadOnlySpan<byte> section, ReadOnlySpan<byte> lineStr, ReadOnlySpan<byte> str, bool bigEndian, List<Row> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        int pos = 0;
        int units = 0;
        while (pos < section.Length)
        {
            if (++units > 100_000) throw new InvalidDataException("DWARF line table has too many units");
            var r = new Reader(section, pos, bigEndian);
            ulong unitLength = r.U32();
            bool dwarf64 = false;
            if (unitLength == 0xFFFFFFFF) { unitLength = r.U64(); dwarf64 = true; }
            else if (unitLength >= 0xFFFFFFF0) throw new InvalidDataException("DWARF line unit has a reserved length");
            if (unitLength > (ulong)(section.Length - r.Pos)) throw new InvalidDataException("DWARF line unit runs past the section");
            int end = r.Pos + (int)unitLength;
            Unit(section[..end], r, dwarf64, lineStr, str, bigEndian, rows);
            pos = end;
        }
    }

    static void Unit(ReadOnlySpan<byte> unit, Reader r, bool dwarf64, ReadOnlySpan<byte> lineStr, ReadOnlySpan<byte> str, bool bigEndian, List<Row> rows)
    {
        var u = new Reader(unit, r.Pos, bigEndian);
        int version = u.U16();
        if (version is < 2 or > 5) throw new InvalidDataException($"DWARF line table version {version} is not 2 to 5");
        int addressSize = 0;
        if (version >= 5)
        {
            addressSize = u.U8();
            u.U8(); // segment selector size
        }
        ulong headerLength = dwarf64 ? u.U64() : u.U32();
        if (headerLength > (ulong)(unit.Length - u.Pos)) throw new InvalidDataException("DWARF line header runs past its unit");
        int program = u.Pos + (int)headerLength;
        int minInst = u.U8();
        if (version >= 4) u.U8(); // maximum operations per instruction (VLIW only: 1 on every processor here)
        bool defaultStmt = u.U8() != 0;
        int lineBase = (sbyte)u.U8();
        int lineRange = u.U8();
        int opcodeBase = u.U8();
        if (lineRange == 0) throw new InvalidDataException("DWARF line range is 0");
        if (opcodeBase == 0) throw new InvalidDataException("DWARF opcode base is 0");
        var stdLengths = new int[opcodeBase];
        for (int i = 1; i < opcodeBase; i++) stdLengths[i] = u.U8();

        var dirs = new List<string>();
        var files = new List<string>();
        if (version >= 5)
        {
            foreach (var e in Entries(ref u, dwarf64, lineStr, str)) dirs.Add(e.Path);
            foreach (var e in Entries(ref u, dwarf64, lineStr, str)) files.Add(Join(dirs, e.Dir, e.Path));
        }
        else
        {
            dirs.Add(""); // directory 0: the compilation directory, which the line table does not give
            while (true)
            {
                string d = u.CStr();
                if (d.Length == 0) break;
                dirs.Add(d);
            }
            files.Add(""); // file numbers start at 1 before version 5
            while (true)
            {
                string f = u.CStr();
                if (f.Length == 0) break;
                int dir = (int)Math.Min(u.Uleb(), int.MaxValue);
                u.Uleb(); u.Uleb(); // modification time, length
                files.Add(Join(dirs, dir, f));
            }
        }
        u.Pos = program;

        // the state machine (DWARF 5, 6.2.2)
        ulong address = 0;
        int file = 1, line = 1, column = 0;
        bool isStmt = defaultStmt;
        string FileName(int n) => n >= 0 && n < files.Count ? files[n] : "";
        void Emit(bool endSeq) => rows.Add(new Row(address, FileName(file), line, column, isStmt, endSeq));
        void Reset() { address = 0; file = 1; line = 1; column = 0; isStmt = defaultStmt; }
        int ops = 0;
        while (u.Pos < unit.Length)
        {
            if (++ops > 50_000_000) throw new InvalidDataException("DWARF line program is too long");
            int op = u.U8();
            if (op >= opcodeBase)
            {
                int adjusted = op - opcodeBase;
                address += (ulong)(adjusted / lineRange * minInst);
                line += lineBase + adjusted % lineRange;
                Emit(false);
                continue;
            }
            switch (op)
            {
                case 0: // extended
                {
                    ulong len = u.Uleb();
                    if (len == 0 || len > (ulong)(unit.Length - u.Pos)) throw new InvalidDataException("DWARF extended opcode runs past its unit");
                    int next = u.Pos + (int)len;
                    int sub = u.U8();
                    switch (sub)
                    {
                        case 1: Emit(true); Reset(); break; // DW_LNE_end_sequence
                        case 2: address = u.Address((int)len - 1); break; // DW_LNE_set_address
                        case 3: // DW_LNE_define_file (before version 5)
                        {
                            string f = u.CStr();
                            int dir = (int)Math.Min(u.Uleb(), int.MaxValue);
                            files.Add(Join(dirs, dir, f));
                            break;
                        }
                        default: break; // DW_LNE_set_discriminator and vendor opcodes: skipped by their length
                    }
                    u.Pos = next;
                    break;
                }
                case 1: Emit(false); break; // DW_LNS_copy
                case 2: address += u.Uleb() * (ulong)minInst; break; // DW_LNS_advance_pc
                case 3: line += (int)u.Sleb(); break; // DW_LNS_advance_line
                case 4: file = (int)Math.Min(u.Uleb(), int.MaxValue); break; // DW_LNS_set_file
                case 5: column = (int)Math.Min(u.Uleb(), int.MaxValue); break; // DW_LNS_set_column
                case 6: isStmt = !isStmt; break; // DW_LNS_negate_stmt
                case 7: break; // DW_LNS_set_basic_block
                case 8: address += (ulong)((255 - opcodeBase) / lineRange * minInst); break; // DW_LNS_const_add_pc
                case 9: address += (ulong)u.U16(); break; // DW_LNS_fixed_advance_pc
                case 10: case 11: break; // DW_LNS_set_prologue_end, DW_LNS_set_epilogue_begin
                case 12: u.Uleb(); break; // DW_LNS_set_isa
                default:
                    for (int i = 0; i < stdLengths[op]; i++) u.Uleb(); // an opcode this reader does not know: skip its operands
                    break;
            }
        }
        _ = addressSize;
    }

    static string Join(List<string> dirs, int dir, string file)
    {
        if (file.Length == 0 || Path.IsPathRooted(file) || file.StartsWith('/')) return file;
        string d = dir >= 0 && dir < dirs.Count ? dirs[dir] : "";
        return d.Length == 0 ? file : d.TrimEnd('/', '\\') + "/" + file;
    }

    readonly record struct Entry(string Path, int Dir);

    /// <summary>A version 5 directory or file table: the entry formats, then the entries.</summary>
    static List<Entry> Entries(ref Reader u, bool dwarf64, ReadOnlySpan<byte> lineStr, ReadOnlySpan<byte> str)
    {
        int formatCount = u.U8();
        var formats = new (ulong Type, ulong Form)[formatCount];
        for (int i = 0; i < formatCount; i++) formats[i] = (u.Uleb(), u.Uleb());
        ulong count = u.Uleb();
        if (count > 1_000_000) throw new InvalidDataException("DWARF file table is too long");
        var list = new List<Entry>();
        for (ulong n = 0; n < count; n++)
        {
            string path = "";
            int dir = 0;
            foreach (var (type, form) in formats)
            {
                ulong value = 0;
                string? text = null;
                switch (form)
                {
                    case 0x08: text = u.CStr(); break; // DW_FORM_string
                    case 0x1f: text = ElfImage.CString(lineStr, (int)Math.Min(dwarf64 ? u.U64() : u.U32(), int.MaxValue)); break; // DW_FORM_line_strp
                    case 0x0e: text = ElfImage.CString(str, (int)Math.Min(dwarf64 ? u.U64() : u.U32(), int.MaxValue)); break; // DW_FORM_strp
                    case 0x0b: value = (ulong)u.U8(); break; // DW_FORM_data1
                    case 0x05: value = (ulong)u.U16(); break; // DW_FORM_data2
                    case 0x06: value = u.U32(); break; // DW_FORM_data4
                    case 0x07: value = u.U64(); break; // DW_FORM_data8
                    case 0x1e: u.Skip(16); break; // DW_FORM_data16 (the MD5)
                    case 0x0f: value = u.Uleb(); break; // DW_FORM_udata
                    case 0x09: u.Skip((int)Math.Min(u.Uleb(), int.MaxValue)); break; // DW_FORM_block
                    default: throw new InvalidDataException($"DWARF file table form 0x{form:X} is not one this reader knows");
                }
                if (type == 1 && text != null) path = text; // DW_LNCT_path
                else if (type == 2) dir = (int)Math.Min(value, int.MaxValue); // DW_LNCT_directory_index
            }
            list.Add(new Entry(path, dir));
        }
        return list;
    }

    /// <summary>A bounds-checked cursor over the section.</summary>
    ref struct Reader(ReadOnlySpan<byte> data, int pos, bool bigEndian)
    {
        readonly ReadOnlySpan<byte> _d = data;
        public int Pos = pos;

        void Need(int n) { if (Pos < 0 || n < 0 || Pos > _d.Length - n) throw new InvalidDataException("DWARF line table is cut short"); }
        public int U8() { Need(1); return _d[Pos++]; }
        public int U16() { Need(2); int v = bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(_d[Pos..]) : BinaryPrimitives.ReadUInt16LittleEndian(_d[Pos..]); Pos += 2; return v; }
        public ulong U32() { Need(4); ulong v = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(_d[Pos..]) : BinaryPrimitives.ReadUInt32LittleEndian(_d[Pos..]); Pos += 4; return v; }
        public ulong U64() { Need(8); ulong v = bigEndian ? BinaryPrimitives.ReadUInt64BigEndian(_d[Pos..]) : BinaryPrimitives.ReadUInt64LittleEndian(_d[Pos..]); Pos += 8; return v; }
        public void Skip(int n) { Need(n); Pos += n; }

        public ulong Address(int size) => size switch
        {
            1 => (ulong)U8(),
            2 => (ulong)U16(),
            4 => U32(),
            8 => U64(),
            _ => throw new InvalidDataException($"DWARF address size {size} is not 1, 2, 4 or 8"),
        };

        public ulong Uleb()
        {
            ulong v = 0;
            for (int shift = 0; ; shift += 7)
            {
                int b = U8();
                if (shift < 64) v |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return v;
                if (shift > 70) throw new InvalidDataException("DWARF number is too long");
            }
        }

        public long Sleb()
        {
            long v = 0;
            int shift = 0, b;
            do
            {
                b = U8();
                if (shift < 64) v |= (long)(b & 0x7F) << shift;
                shift += 7;
                if (shift > 70) throw new InvalidDataException("DWARF number is too long");
            }
            while ((b & 0x80) != 0);
            if (shift < 64 && (b & 0x40) != 0) v |= -1L << shift;
            return v;
        }

        public string CStr()
        {
            Need(1);
            int end = _d[Pos..].IndexOf((byte)0);
            if (end < 0) throw new InvalidDataException("DWARF string is not terminated");
            string s = System.Text.Encoding.UTF8.GetString(_d.Slice(Pos, end));
            Pos += end + 1;
            return s;
        }
    }
}
