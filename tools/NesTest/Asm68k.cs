// A small 68000 code emitter for test programs (segacdtest's discs): the instruction forms those programs use, labels with
// 16-bit branch displacements patched at Build. Operands are values of Ea; sizes are 'b', 'w' or 'l'.
sealed class Asm68k
{
    readonly List<ushort> _w = [];
    readonly Dictionary<string, int> _labels = [];
    readonly List<(int At, string Label, int Base)> _fix = [];
    readonly List<(int At, string Label)> _absFix = [];

    /// <summary>The address the code is loaded at (absolute label references).</summary>
    public uint Origin { get; }

    public Asm68k(uint origin) { Origin = origin; }

    /// <summary>The current address.</summary>
    public uint Pc => Origin + (uint)_w.Count * 2;

    public readonly record struct Ea(int Mode, int Reg, uint[] Ext, string? Label = null)
    {
        public static Ea D(int n) => new(0, n, []);
        public static Ea A(int n) => new(1, n, []);
        public static Ea Ind(int n) => new(2, n, []);
        public static Ea PostInc(int n) => new(3, n, []);
        public static Ea PreDec(int n) => new(4, n, []);
        public static Ea Disp(int d, int n) => new(5, n, [(uint)(ushort)d]);
        public static Ea AbsW(uint a) => new(7, 0, [a & 0xFFFF]);
        public static Ea AbsL(uint a) => new(7, 1, [a >> 16, a & 0xFFFF]);
        /// <summary>The address of a label (absolute long).</summary>
        public static Ea At(string label) => new(7, 1, [0, 0], label);
        public static Ea Imm(uint v) => new(7, 4, [v]);
        /// <summary>The address of a label as an immediate long.</summary>
        public static Ea ImmAt(string label) => new(7, 4, [0], label);
    }

    static int SizeBits(char s) => s switch { 'b' => 0, 'w' => 1, _ => 2 };

    void Word(int v) => _w.Add((ushort)v);

    void Ext(Ea e, char size)
    {
        if (e.Mode == 7 && e.Reg == 4)
        {
            if (e.Label != null) { _absFix.Add((_w.Count, e.Label)); Word(0); Word(0); return; }
            if (size == 'l') { Word((int)(e.Ext[0] >> 16)); Word((int)e.Ext[0]); }
            else Word((int)(e.Ext[0] & (size == 'b' ? 0xFFu : 0xFFFFu)));
            return;
        }
        if (e.Label != null) _absFix.Add((_w.Count, e.Label));
        foreach (uint x in e.Ext) Word((int)x);
    }

    static int Field(Ea e) => e.Mode << 3 | e.Reg;

    public Asm68k Label(string name) { _labels[name] = _w.Count; return this; }

    public Asm68k Move(char size, Ea src, Ea dst)
    {
        int s = size switch { 'b' => 1, 'w' => 3, _ => 2 };
        Word(s << 12 | dst.Reg << 9 | dst.Mode << 6 | Field(src));
        Ext(src, size); Ext(dst, size);
        return this;
    }

    public Asm68k Lea(Ea src, int an) { Word(0x41C0 | an << 9 | Field(src)); Ext(src, 'l'); return this; }
    public Asm68k Jsr(Ea target) { Word(0x4E80 | Field(target)); Ext(target, 'l'); return this; }
    public Asm68k Jmp(Ea target) { Word(0x4EC0 | Field(target)); Ext(target, 'l'); return this; }
    public Asm68k Rts() { Word(0x4E75); return this; }
    public Asm68k Rte() { Word(0x4E73); return this; }
    public Asm68k Nop() { Word(0x4E71); return this; }
    public Asm68k MoveToSr(int v) { Word(0x46FC); Word(v); return this; }
    public Asm68k Moveq(int v, int dn) { Word(0x7000 | dn << 9 | (v & 0xFF)); return this; }
    public Asm68k Cmp(char size, Ea src, int dn) { Word(0xB000 | dn << 9 | SizeBits(size) << 6 | Field(src)); Ext(src, size); return this; }
    public Asm68k Cmpi(char size, uint imm, Ea dst) { Word(0x0C00 | SizeBits(size) << 6 | Field(dst)); Ext(Ea.Imm(imm), size); Ext(dst, size); return this; }
    public Asm68k Tst(char size, Ea e) { Word(0x4A00 | SizeBits(size) << 6 | Field(e)); Ext(e, size); return this; }
    public Asm68k Clr(char size, Ea e) { Word(0x4200 | SizeBits(size) << 6 | Field(e)); Ext(e, size); return this; }
    public Asm68k Btst(int bit, Ea e) { Word(0x0800 | Field(e)); Word(bit); Ext(e, 'b'); return this; }
    public Asm68k Bset(int bit, Ea e) { Word(0x08C0 | Field(e)); Word(bit); Ext(e, 'b'); return this; }
    public Asm68k Bclr(int bit, Ea e) { Word(0x0880 | Field(e)); Word(bit); Ext(e, 'b'); return this; }
    public Asm68k Addq(char size, int q, Ea e) { Word(0x5000 | (q & 7) << 9 | SizeBits(size) << 6 | Field(e)); Ext(e, size); return this; }
    public Asm68k Subq(char size, int q, Ea e) { Word(0x5100 | (q & 7) << 9 | SizeBits(size) << 6 | Field(e)); Ext(e, size); return this; }
    public Asm68k Add(char size, Ea src, int dn) { Word(0xD000 | dn << 9 | SizeBits(size) << 6 | Field(src)); Ext(src, size); return this; }
    public Asm68k Movea(Ea src, int an) { Word(0x2040 | an << 9 | Field(src)); Ext(src, 'l'); return this; }

    /// <summary>Bcc with a 16-bit displacement: cc = "ra", "eq", "ne", "cs", "cc", "pl", "mi".</summary>
    public Asm68k B(string cc, string label)
    {
        int c = cc switch { "ra" => 0, "sr" => 1, "hi" => 2, "ls" => 3, "cc" => 4, "cs" => 5, "ne" => 6, "eq" => 7, "pl" => 10, "mi" => 11, "ge" => 12, "lt" => 13, "gt" => 14, _ => 15 };
        Word(0x6000 | c << 8);
        _fix.Add((_w.Count, label, _w.Count));
        Word(0);
        return this;
    }

    public Asm68k Dbra(int dn, string label)
    {
        Word(0x51C8 | dn);
        _fix.Add((_w.Count, label, _w.Count));
        Word(0);
        return this;
    }

    /// <summary>Raw words.</summary>
    public Asm68k Dc(params int[] words) { foreach (int x in words) Word(x); return this; }
    public Asm68k DcL(uint v) { Word((int)(v >> 16)); Word((int)v); return this; }
    /// <summary>Text, padded with a zero byte to a word.</summary>
    public Asm68k Ascii(string s, int pad = 0)
    {
        var b = System.Text.Encoding.ASCII.GetBytes(s.PadRight(pad));
        for (int i = 0; i < b.Length; i += 2) Word(b[i] << 8 | (i + 1 < b.Length ? b[i + 1] : 0));
        return this;
    }
    public Asm68k Space(int bytes) { for (int i = 0; i < (bytes + 1) / 2; i++) Word(0); return this; }

    /// <summary>The address of a label (after it is defined).</summary>
    public uint AddressOf(string label) => Origin + (uint)_labels[label] * 2;

    public byte[] Build()
    {
        foreach (var (at, label, basePos) in _fix)
        {
            int disp = (_labels[label] - basePos) * 2;
            if (disp is < -32768 or > 32767) throw new InvalidOperationException("branch out of range: " + label);
            _w[at] = (ushort)disp;
        }
        foreach (var (at, label) in _absFix)
        {
            uint a = AddressOf(label);
            _w[at] = (ushort)(a >> 16); _w[at + 1] = (ushort)a;
        }
        var bytes = new byte[_w.Count * 2];
        for (int i = 0; i < _w.Count; i++) { bytes[i * 2] = (byte)(_w[i] >> 8); bytes[i * 2 + 1] = (byte)_w[i]; }
        return bytes;
    }
}
