using System.Text;
using NesCore.Inspect.Source;

// The ELF and DWARF line-table reader on two files this test builds itself, byte by byte, from the System V ABI's ELF layout and
// the DWARF 4 and 5 line-program encodings (no compiler or linker involved, so the expected rows are known exactly): a
// little-endian ARM file with a version 4 line program (Thumb code, two units of instruction length) and a big-endian 68000 file
// with a version 5 one (entry formats, .debug_line_str, file 0). Both are committed under fixtures/ide; the test checks the
// builder still makes those bytes, then reads the committed files.
static partial class IdeDebugTest
{
    /// <summary>A small ELF32 writer: named sections, a symbol table, either byte order.</summary>
    sealed class ElfWriter(bool bigEndian, ushort machine)
    {
        readonly List<(string Name, uint Type, uint Flags, uint Addr, byte[] Data, uint Link, uint EntSize)> _sections = [];
        readonly List<(string Name, uint Value, uint Size, byte Info, ushort Shndx)> _symbols = [];

        public int Section(string name, uint type, uint flags, uint addr, byte[] data)
        {
            _sections.Add((name, type, flags, addr, data, 0, 0));
            return _sections.Count; // index after the null section
        }

        public void Symbol(string name, uint value, uint size, byte type, ushort section) => _symbols.Add((name, value, size, (byte)(0x10 | type), section));

        public byte[] Build()
        {
            // the symbol table and its strings
            var strtab = new List<byte> { 0 };
            var symtab = new Bytes(bigEndian);
            symtab.Zero(16);
            foreach (var s in _symbols)
            {
                uint at = (uint)strtab.Count;
                strtab.AddRange(Encoding.ASCII.GetBytes(s.Name)); strtab.Add(0);
                symtab.U32(at); symtab.U32(s.Value); symtab.U32(s.Size); symtab.U8(s.Info); symtab.U8(0); symtab.U16(s.Shndx);
            }
            int symIndex = _sections.Count + 1, strIndex = symIndex + 1;
            var all = new List<(string Name, uint Type, uint Flags, uint Addr, byte[] Data, uint Link, uint EntSize)>(_sections)
            {
                (".symtab", 2, 0, 0, symtab.ToArray(), (uint)strIndex, 16),
                (".strtab", 3, 0, 0, [.. strtab], 0, 0),
            };
            var shstr = new List<byte> { 0 };
            var nameAt = new List<uint>();
            foreach (var s in all) { nameAt.Add((uint)shstr.Count); shstr.AddRange(Encoding.ASCII.GetBytes(s.Name)); shstr.Add(0); }
            nameAt.Add((uint)shstr.Count); shstr.AddRange(".shstrtab\0"u8.ToArray());
            all.Add((".shstrtab", 3, 0, 0, [.. shstr], 0, 0));

            var f = new Bytes(bigEndian);
            f.Raw([0x7F, (byte)'E', (byte)'L', (byte)'F', 1, (byte)(bigEndian ? 2 : 1), 1, 0]);
            f.Zero(8);
            f.U16(2); f.U16(machine); f.U32(1); f.U32(_sections.Count > 0 ? _sections[0].Addr : 0); f.U32(0);
            int shoffAt = f.Count;
            f.U32(0); f.U32(0); f.U16(52); f.U16(0); f.U16(0); f.U16(40); f.U16((ushort)(all.Count + 1)); f.U16((ushort)all.Count);
            var offsets = new List<uint>();
            foreach (var s in all) { while (f.Count % 4 != 0) f.U8(0); offsets.Add((uint)f.Count); f.Raw(s.Data); }
            while (f.Count % 4 != 0) f.U8(0);
            uint shoff = (uint)f.Count;
            f.Zero(40);
            for (int i = 0; i < all.Count; i++)
            {
                var s = all[i];
                f.U32(nameAt[i]); f.U32(s.Type); f.U32(s.Flags); f.U32(s.Addr); f.U32(offsets[i]); f.U32((uint)s.Data.Length);
                f.U32(s.Link); f.U32(s.Type == 2 ? 1u : 0u); f.U32(4); f.U32(s.EntSize);
            }
            var bytes = f.ToArray();
            new Bytes(bigEndian).Put(bytes, shoffAt, shoff);
            return bytes;
        }
    }

    /// <summary>Bytes in a chosen byte order, with ULEB/SLEB128.</summary>
    sealed class Bytes(bool bigEndian)
    {
        readonly List<byte> _b = [];
        public int Count => _b.Count;
        public byte[] ToArray() => [.. _b];
        public Bytes U8(int v) { _b.Add((byte)v); return this; }
        public Bytes Raw(byte[] d) { _b.AddRange(d); return this; }
        public Bytes Zero(int n) { for (int i = 0; i < n; i++) _b.Add(0); return this; }
        public Bytes Str(string s) { _b.AddRange(Encoding.ASCII.GetBytes(s)); _b.Add(0); return this; }
        public Bytes U16(int v) => bigEndian ? U8(v >> 8).U8(v) : U8(v).U8(v >> 8);
        public Bytes U32(uint v) => bigEndian ? U16((int)(v >> 16)).U16((int)(v & 0xFFFF)) : U16((int)(v & 0xFFFF)).U16((int)(v >> 16));
        public Bytes Uleb(ulong v)
        {
            do { byte b = (byte)(v & 0x7F); v >>= 7; if (v != 0) b |= 0x80; _b.Add(b); } while (v != 0);
            return this;
        }
        public Bytes Sleb(long v)
        {
            while (true)
            {
                byte b = (byte)(v & 0x7F);
                v >>= 7;
                bool done = (v == 0 && (b & 0x40) == 0) || (v == -1 && (b & 0x40) != 0);
                _b.Add(done ? b : (byte)(b | 0x80));
                if (done) return this;
            }
        }
        public void Put(byte[] into, int at, uint v)
        {
            for (int i = 0; i < 4; i++) into[at + i] = (byte)(bigEndian ? v >> (24 - 8 * i) : v >> (8 * i));
        }
    }

    /// <summary>A line unit: the header bytes after header_length, then the program.</summary>
    static byte[] LineUnit(bool bigEndian, int version, Bytes header, Bytes program)
    {
        var body = new Bytes(bigEndian);
        body.U16(version);
        if (version >= 5) body.U8(4).U8(0); // address size, segment selector size
        var h = header.ToArray();
        body.U32((uint)h.Length).Raw(h).Raw(program.ToArray());
        var b = body.ToArray();
        return new Bytes(bigEndian).U32((uint)b.Length).Raw(b).ToArray();
    }

    /// <summary>The ARM file: Thumb functions main (08000000) and loop (08000008, symbol value with bit 0 set), a $t mapping symbol,
    /// and a version 4 program: rows 0800000{0,4,8,C} and 08000010 at lines 10, 11, 20, 21, 22 of src/main.c.</summary>
    internal static byte[] ArmElf()
    {
        var hdr = new Bytes(false);
        hdr.U8(2).U8(1).U8(1).U8(unchecked((byte)-5)).U8(14).U8(13); // min_inst 2, max ops 1, default_is_stmt, line_base -5, range 14, opcode_base 13
        hdr.Raw([0, 1, 1, 1, 1, 0, 0, 0, 1, 0, 0, 1]); // standard opcode lengths
        hdr.Str("src").U8(0); // include directories
        hdr.Str("main.c").Uleb(1).Uleb(0).Uleb(0).U8(0); // files
        var p = new Bytes(false);
        p.U8(0).Uleb(5).U8(2).U32(0x08000000); // DW_LNE_set_address
        p.U8(3).Sleb(9); // advance_line: 10
        p.U8(1); // copy: 08000000 line 10
        p.U8((1 + 5) + 14 * 2 + 13); // special: +4 bytes, +1 line: 08000004 line 11
        p.U8(2).Uleb(2); // advance_pc: 2 units, 4 bytes
        p.U8(3).Sleb(9); // advance_line: 20
        p.U8(1); // copy: 08000008 line 20
        p.U8(9).U16(4); // fixed_advance_pc: 4 bytes
        p.U8(3).Sleb(1).U8(1); // 0800000C line 21
        p.U8((1 + 5) + 14 * 2 + 13); // 08000010 line 22
        p.U8(2).Uleb(2); // 08000014
        p.U8(0).Uleb(1).U8(1); // DW_LNE_end_sequence
        var w = new ElfWriter(false, 40);
        int text = w.Section(".text", 1, 6, 0x08000000, new byte[0x14]);
        w.Section(".debug_line", 1, 0, 0, LineUnit(false, 4, hdr, p));
        w.Symbol("main", 0x08000000, 8, 2, (ushort)text);
        w.Symbol("loop", 0x08000009, 8, 2, (ushort)text);
        w.Symbol("$t", 0x08000000, 0, 0, (ushort)text);
        w.Symbol("g_counter", 0x03000000, 4, 1, 0xFFF1);
        return w.Build();
    }

    /// <summary>The 68000 file (big-endian): function start (00000200) and a version 5 program with its directory in
    /// .debug_line_str, file 0 named inline: rows 200, 202 and 22A at lines 5, 6 and 8 of /src/game.s.</summary>
    internal static byte[] M68kElf()
    {
        var hdr = new Bytes(true);
        hdr.U8(2).U8(1).U8(1).U8(unchecked((byte)-3)).U8(12).U8(13);
        hdr.Raw([0, 1, 1, 1, 1, 0, 0, 0, 1, 0, 0, 1]);
        hdr.U8(1).Uleb(1).Uleb(0x1F); // directory entry format: DW_LNCT_path as DW_FORM_line_strp
        hdr.Uleb(1).U32(0); // one directory: .debug_line_str offset 0
        hdr.U8(2).Uleb(1).Uleb(0x08).Uleb(2).Uleb(0x0F); // file entry format: path as string, directory index as udata
        hdr.Uleb(1).Str("game.s").Uleb(0); // one file
        var p = new Bytes(true);
        p.U8(4).Uleb(0); // set_file 0
        p.U8(0).Uleb(5).U8(2).U32(0x200);
        p.U8(3).Sleb(4).U8(1); // 200 line 5
        p.U8((1 + 3) + 12 * 1 + 13); // +2 bytes, +1 line: 202 line 6
        p.U8(8); // const_add_pc: (255-13)/12 = 20 units, 40 bytes
        p.U8((2 + 3) + 0 + 13); // 22A line 8
        p.U8(2).Uleb(1); // 22C
        p.U8(0).Uleb(1).U8(1);
        var w = new ElfWriter(true, 4);
        int text = w.Section(".text", 1, 6, 0x200, new byte[0x2C]);
        w.Section(".debug_line", 1, 0, 0, LineUnit(true, 5, hdr, p));
        w.Section(".debug_line_str", 1, 0x30, 0, "/src\0"u8.ToArray());
        w.Symbol("start", 0x200, 4, 2, (ushort)text);
        return w.Build();
    }

    static void Elf()
    {
        var arm = ArmElf();
        var m68k = M68kElf();
        Check(File.Exists(Fixture("arm-dwarf4.elf")) && File.ReadAllBytes(Fixture("arm-dwarf4.elf")).AsSpan().SequenceEqual(arm)
              && File.Exists(Fixture("m68k-dwarf5.elf")) && File.ReadAllBytes(Fixture("m68k-dwarf5.elf")).AsSpan().SequenceEqual(m68k),
            "ELF fixtures: the committed files are what this test's builder makes");

        var img = new ElfImage(File.ReadAllBytes(Fixture("arm-dwarf4.elf")));
        Check(!img.Is64 && !img.BigEndian && img.Machine == ElfImage.MachineArm && img.Symbols.Count == 4, $"ELF: ARM, 32-bit little-endian, 4 symbols ({img.Symbols.Count})");
        var map = new SourceMap();
        ElfImage.Read(File.ReadAllBytes(Fixture("arm-dwarf4.elf")), map, null);
        Check(map.Resolve("main") == 0x08000000 && map.Resolve("loop") == 0x08000008 && map.FindSymbol("$t") == null && map.Resolve("g_counter") == 0x03000000,
            $"ELF: functions (Thumb bit taken off loop: {map.Resolve("loop") ?? -1:X}), the $t mapping symbol left out, an absolute object kept");
        int[] want = [10, 11, 20, 21, 22];
        bool rows = true;
        for (int i = 0; i < 5; i++)
        {
            var e = map.EntryAt(0x08000000 + i * 4 + 2);
            rows &= e is { } x && x.Location.Line == want[i] && x.Address == 0x08000000 + i * 4 && x.Size == 4 && x.Location.File == "src/main.c";
        }
        Check(rows && map.LineCount == 5, $"DWARF 4: copy, special opcodes, advance_pc, fixed_advance_pc and advance_line give five 4-byte rows of src/main.c ({map.LineCount} rows)");
        Check(map.EntryAt(0x08000014) == null, "DWARF 4: nothing past the end of the sequence");

        var m = new ElfImage(File.ReadAllBytes(Fixture("m68k-dwarf5.elf")));
        Check(m.BigEndian && m.Machine == ElfImage.MachineM68k, "ELF: 68000, big-endian");
        map = new SourceMap();
        ElfImage.Read(File.ReadAllBytes(Fixture("m68k-dwarf5.elf")), map, null);
        var a = map.EntryAt(0x200); var b = map.EntryAt(0x210); var c = map.EntryAt(0x22A);
        Check(a is { Location.Line: 5, Size: 2 } && b is { Location.Line: 6, Address: 0x202, Size: 40 } && c is { Location.Line: 8, Size: 2 }
              && a.Value.Location.File == "/src/game.s" && map.Resolve("start") == 0x200,
            $"DWARF 5: entry formats, .debug_line_str, file 0 and const_add_pc ({a}, {b}, {c})");

        // damaged: every cut of the files is rejected cleanly or read, never anything else
        int bad = 0;
        foreach (var file in new[] { arm, m68k })
            for (int cut = 0; cut < file.Length; cut += 3)
            {
                try { ElfImage.Read(file[..cut], new SourceMap(), null); }
                catch (InvalidDataException) { }
                catch (Exception) { bad++; }
            }
        var flipped = (byte[])arm.Clone();
        int stray = 0;
        var rng = new Random(1);
        for (int i = 0; i < 2000; i++)
        {
            Array.Copy(arm, flipped, arm.Length);
            flipped[rng.Next(flipped.Length)] = (byte)rng.Next(256);
            flipped[rng.Next(flipped.Length)] = (byte)rng.Next(256);
            try { ElfImage.Read(flipped, new SourceMap(), null); }
            catch (InvalidDataException) { }
            catch (Exception) { stray++; }
        }
        Check(bad == 0 && stray == 0, $"ELF/DWARF: cut and damaged files throw only InvalidDataException ({bad} cut, {stray} damaged threw anything else)");
    }
}
