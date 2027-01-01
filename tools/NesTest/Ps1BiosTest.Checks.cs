using System.Text;
using NesCore.Media;
using Ps1Core;

/// <summary>
/// ps1bios: the checks of BeamRacer's built-in PlayStation BIOS. The BIOS boots with the drive empty to its shell (80030000h,
/// the kernel set up); then each function is called as a program calls it (t1 the number, a jump to A0h / B0h / C0h, the
/// return address a stop point) and its result and the memory it changed are compared with results worked out by hand from
/// psx-spx. With <c>--bios file</c> the same calls are also made on that BIOS, run as a black box, and any difference is listed
/// (for information: only the built-in BIOS's results count).
/// </summary>
static partial class Ps1BiosTest
{
    static int _fail;
    static readonly List<string> Diffs = [];

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) _fail++;
    }

    const uint Stop = 0x801F0000, Stack = 0x801FE000, Buf = 0x80100000, Buf2 = 0x80110000, Code = 0x80120000;

    /// <summary>A machine at the BIOS's shell, the drive empty or with <paramref name="disc"/> (which is then not booted:
    /// the shell's start is the stop point).</summary>
    static Psx AtShell(Ps1Bios bios, CdImage? disc = null)
    {
        var m = new Psx();
        m.SetBios(bios.Image);
        m.HleEnabled = bios.IsBuiltIn;
        m.Cd.Insert(disc);
        m.PowerOn();
        m.Cpu.BeforeInstruction = pc => pc != 0x80030000;
        for (int f = 0; f < 3000 && m.Cpu.Pc != 0x80030000; f++) m.RunFrame();
        m.Cpu.BeforeInstruction = null;
        if (m.Cpu.Pc != 0x80030000) throw new InvalidOperationException($"{bios.Model} did not reach its shell");
        Poke32(m, Stop, 0x1000FFFF); // the stop point loops, so frames run between calls stay there
        Poke32(m, Stop + 4, 0);
        return m;
    }

    /// <summary>Calls function <paramref name="fn"/> of table <paramref name="vector"/> (A0h, B0h, C0h) with up to four
    /// arguments (a fifth on the stack); returns v0 (DEADDEAD when it did not return).</summary>
    static uint Call(Psx m, uint vector, int fn, uint a0 = 0, uint a1 = 0, uint a2 = 0, uint a3 = 0, uint a4 = 0, int frames = 600)
    {
        var c = m.Cpu;
        c.R[4] = a0; c.R[5] = a1; c.R[6] = a2; c.R[7] = a3;
        c.R[9] = (uint)fn;
        c.R[29] = Stack;
        Poke32(m, Stack + 16, a4);
        c.R[31] = Stop;
        c.Jump(vector);
        c.BeforeInstruction = pc => pc != Stop;
        for (int f = 0; f < frames && c.Pc != Stop; f++) m.RunFrame();
        c.BeforeInstruction = null;
        if (c.Pc != Stop) return 0xDEADDEAD;
        return c.R[2];
    }

    /// <summary>Runs the code at <paramref name="pc"/> until it returns to the stop point.</summary>
    static uint Run(Psx m, uint pc, int frames = 600)
    {
        var c = m.Cpu;
        c.R[29] = Stack;
        c.R[31] = Stop;
        c.Jump(pc);
        c.BeforeInstruction = p => p != Stop;
        for (int f = 0; f < frames && c.Pc != Stop; f++) m.RunFrame();
        c.BeforeInstruction = null;
        return c.Pc != Stop ? 0xDEADDEAD : c.R[2];
    }

    static uint A(Psx m, int fn, uint a0 = 0, uint a1 = 0, uint a2 = 0, uint a3 = 0, uint a4 = 0) => Call(m, 0xA0, fn, a0, a1, a2, a3, a4);
    static uint B(Psx m, int fn, uint a0 = 0, uint a1 = 0, uint a2 = 0, uint a3 = 0) => Call(m, 0xB0, fn, a0, a1, a2, a3);
    static uint C(Psx m, int fn, uint a0 = 0, uint a1 = 0, uint a2 = 0, uint a3 = 0) => Call(m, 0xC0, fn, a0, a1, a2, a3);

    static uint Peek32(Psx m, uint a) => (uint)(m.Peek8(a) | m.Peek8(a + 1) << 8 | m.Peek8(a + 2) << 16 | m.Peek8(a + 3) << 24);
    static void Poke32(Psx m, uint a, uint v) { for (int i = 0; i < 4; i++) m.Poke8(a + (uint)i, (byte)(v >> (i * 8))); }
    static void PokeBytes(Psx m, uint a, ReadOnlySpan<byte> b) { for (int i = 0; i < b.Length; i++) m.Poke8(a + (uint)i, b[i]); }
    static void PokeStr(Psx m, uint a, string s) { PokeBytes(m, a, Encoding.ASCII.GetBytes(s)); m.Poke8(a + (uint)s.Length, 0); }
    static string PeekStr(Psx m, uint a, int max = 256)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < max; i++) { byte b = m.Peek8(a + (uint)i); if (b == 0) break; sb.Append((char)b); }
        return sb.ToString();
    }
    static byte[] PeekBytes(Psx m, uint a, int n) { var b = new byte[n]; for (int i = 0; i < n; i++) b[i] = m.Peek8(a + (uint)i); return b; }

    /// <summary>Assembles a test routine at <paramref name="at"/> (defs.s's names available) and puts it in RAM.</summary>
    static void Code_(Psx m, uint at, string source)
    {
        var asm = new AsmMips();
        var bytes = asm.AssembleText($"        .include \"defs.s\"\n        .org 0x{at:X8}\n{source}\n", BootDir, "test.s", at, 0x1000);
        PokeBytes(m, at, bytes.AsSpan(0, (int)(asm.HighWater - at)));
        m.Cpu.InvalidateDecode();
    }

    static Ps1Bios? UserBios(string[] a)
    {
        for (int i = 1; i < a.Length - 1; i++) if (a[i] == "--bios") return Ps1Bios.FromFile(a[i + 1]);
        return null;
    }

    static int Checks(string[] a)
    {
        _fail = 0;
        Diffs.Clear();
        Check(ImageMatches(), "the committed image is what the sources assemble to");
        var builtIn = Ps1BuiltInBios.For('U');
        var user = UserBios(a);
        Check(builtIn.Image.Length == Ps1Bios.Size && builtIn.IsBuiltIn && builtIn.Crc == 0, "the built-in BIOS is a 512 KB ROM with id 0");
        // each part on its own: one that throws is a failure, and the others still run
        foreach (var (name, part) in new (string, Action)[]
        {
            ("layout", () => Layout(builtIn)), ("functions", () => Functions(builtIn, user)), ("events", () => Events(builtIn, user)),
            ("threads", () => Threads(builtIn)), ("interrupts", () => Interrupts(builtIn, user)), ("disc boot", () => DiscBoot(builtIn, user)),
            ("files", () => Files(builtIn, user)), ("cards", () => Cards(builtIn, user)),
            ("card events", () => CardEvents(builtIn, user)), ("fonts", () => Fonts(builtIn)), ("states", () => States(builtIn)),
        })
        {
            try { part(); }
            catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IndexOutOfRangeException or ArgumentException or KeyNotFoundException)
            {
                Check(false, $"{name}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            }
        }
        foreach (var d in Diffs) Console.WriteLine("differs from the user's BIOS: " + d);
        Console.WriteLine(_fail == 0 ? "ps1bios: all checks passed" : $"ps1bios: {_fail} check(s) FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ the kernel's layout

    static void Layout(Ps1Bios bios)
    {
        var m = AtShell(bios);
        Check(Peek32(m, 0x80000060) == 2 && Peek32(m, 0x80000068) == 0xFF, "RAM size 2 MB at 60h, FFh at 68h");
        Check(Peek32(m, 0x80000080) == 0x3C1A0000 && Peek32(m, 0x80000084) == 0x275A0C80 && Peek32(m, 0x80000088) == 0x03400008,
            "the exception vector at 80h: lui k0,0 / addiu k0,k0,0C80h / jr k0");
        Check(m.Peek8(0) == 3 && Peek32(m, 4) == 0x275A0C80, "the garbage area at 0: 3, then the vector's second word");
        Check(Peek32(m, 0x80000100) >= 0xA000E000 && Peek32(m, 0x80000104) == 0x20, "the table of tables: four ExCB chains in kernel memory");
        Check(Peek32(m, 0x80000110) != 0 && Peek32(m, 0x80000114) == 4 * 0xC0, "four TCBs (SYSTEM.CNF's default)");
        Check(Peek32(m, 0x80000120) != 0 && Peek32(m, 0x80000124) == 16 * 0x1C, "sixteen EvCBs");
        Check(Peek32(m, 0x80000140) == Ps1BuiltInBiosDataView.FcbTable && Peek32(m, 0x80000144) == 16 * 0x2C, "the FCBs (16 of 2Ch)");
        Check(Peek32(m, 0x80000150) == Ps1BuiltInBiosDataView.DcbTable && Peek32(m, 0x80000154) == 10 * 0x50, "the DCBs (10 of 50h)");
        uint h = Ps1BuiltInBiosDataView.ExcHandler;
        uint[] rr = [0, 0, 0x241A0100, 0x8F5A0008, 0, 0x8F5A0000, 0, 0x235A0008, 0xAF410004, 0xAF420008, 0xAF43000C, 0xAF5F007C, 0x40026800, 0];
        bool same = true;
        for (int i = 0; i < rr.Length; i++) same &= Peek32(m, h + (uint)i * 4) == rr[i];
        Check(same, "the exception handler starts with the words patch_missing_cop0r13 writes (psx-spx)");
        uint b0 = B(m, 0x57), c0 = B(m, 0x56);
        Check(b0 == Ps1BuiltInBiosDataView.BTable && c0 == Ps1BuiltInBiosDataView.CTable && Peek32(m, c0 + 6 * 4) == h, "GetB0Table, GetC0Table; C(06h) is the handler");
        Check(Peek32(m, b0 + 0x5B * 4) == Ps1BuiltInBiosDataView.ChangeClearPad, "B(5Bh) is ChangeClearPAD, the base of the pad patches");
        // set_conf_without_realloc: the address of the boot values from A(9Dh)'s first two instructions
        uint gc = Peek32(m, 0x80000200 + 0x9D * 4);
        uint conf = (uint)((Peek32(m, gc) & 0xFFFF) << 16) - 8 + (uint)(short)(Peek32(m, gc + 4) & 0xFFFF);
        Check(conf == Ps1BuiltInBiosDataView.ConfValues && Peek32(m, conf) == 4 && Peek32(m, conf + 4) == 16 && Peek32(m, conf + 8) == 0x801FFF00,
            "GetConf's first two instructions give the boot values (TCB, EvCB, stack)");
    }

    // ------------------------------------------------------------------ the C library and the other simple functions

    /// <summary>A function call, its expected result, and how to check memory after it.</summary>
    record Case(string Name, Func<Psx, uint> Do, uint Want, Func<Psx, bool>? After = null, Func<Psx, string>? Show = null);

    static void Functions(Ps1Bios bios, Ps1Bios? user)
    {
        uint S1 = Buf, S2 = Buf + 0x100, D = Buf2;
        var cases = new List<Case>
        {
            new("strlen(\"hello\")", m => { PokeStr(m, S1, "hello"); return A(m, 0x1B, S1); }, 5),
            new("strlen(0)", m => A(m, 0x1B, 0), 0),
            new("strcpy", m => { PokeStr(m, S1, "abc"); return A(m, 0x19, D, S1); }, D, m => PeekStr(m, D) == "abc"),
            new("strcpy(0, src) refused", m => A(m, 0x19, 0, S1), 0),
            new("strcat", m => { PokeStr(m, D, "ab"); PokeStr(m, S1, "cd"); return A(m, 0x15, D, S1); }, D, m => PeekStr(m, D) == "abcd"),
            new("strncat 1", m => { PokeStr(m, D, "ab"); PokeStr(m, S1, "cdef"); return A(m, 0x16, D, S1, 1); }, D, m => PeekStr(m, D) == "abc"),
            new("strcmp equal", m => { PokeStr(m, S1, "abc"); PokeStr(m, S2, "abc"); return A(m, 0x17, S1, S2); }, 0),
            new("strcmp less", m => { PokeStr(m, S1, "abc"); PokeStr(m, S2, "abd"); return A(m, 0x17, S1, S2); }, unchecked((uint)-1)),
            new("strcmp(0, s)", m => A(m, 0x17, 0, S2), unchecked((uint)-1)),
            new("strcmp(s, 0)", m => A(m, 0x17, S1, 0), 1),
            new("strncmp 2", m => { PokeStr(m, S1, "abX"); PokeStr(m, S2, "abY"); return A(m, 0x18, S1, S2, 2); }, 0),
            new("strncpy pads", m => { PokeBytes(m, D, [9, 9, 9, 9, 9]); PokeStr(m, S1, "ab"); return A(m, 0x1A, D, S1, 5); }, D,
                m => PeekBytes(m, D, 5).SequenceEqual(new byte[] { (byte)'a', (byte)'b', 0, 0, 0 })),
            new("strncpy clips without a 0", m => { PokeBytes(m, D, [9, 9, 9, 9]); PokeStr(m, S1, "abcdef"); return A(m, 0x1A, D, S1, 3); }, D,
                m => PeekBytes(m, D, 4).SequenceEqual(new byte[] { (byte)'a', (byte)'b', (byte)'c', 9 })),
            new("index", m => { PokeStr(m, S1, "hello"); return A(m, 0x1C, S1, 'l'); }, S1 + 2),
            new("rindex", m => { PokeStr(m, S1, "hello"); return A(m, 0x1D, S1, 'l'); }, S1 + 3),
            new("strchr of 0 finds the end", m => { PokeStr(m, S1, "hello"); return A(m, 0x1E, S1, 0); }, S1 + 5),
            new("strpbrk", m => { PokeStr(m, S1, "hello"); PokeStr(m, S2, "ol"); return A(m, 0x20, S1, S2); }, S1 + 2),
            new("strpbrk with no match gives src (psx-spx BUG)", m => { PokeStr(m, S1, "hello"); PokeStr(m, S2, "xyz"); return A(m, 0x20, S1, S2); }, S1),
            new("strspn", m => { PokeStr(m, S1, "aabxa"); PokeStr(m, S2, "ab"); return A(m, 0x21, S1, S2); }, 3),
            new("strcspn", m => { PokeStr(m, S1, "xyzab"); PokeStr(m, S2, "ab"); return A(m, 0x22, S1, S2); }, 3),
            new("strstr", m => { PokeStr(m, S1, "hello world"); PokeStr(m, S2, "wor"); return A(m, 0x24, S1, S2); }, S1 + 6),
            new("strstr misses aab in aaab (psx-spx BUG)", m => { PokeStr(m, S1, "aaab"); PokeStr(m, S2, "aab"); return A(m, 0x24, S1, S2); }, 0),
            new("toupper", m => A(m, 0x25, 'q'), 'Q'),
            new("tolower", m => A(m, 0x26, 'Q'), 'q'),
            new("todigit 'z'", m => A(m, 0x0A, 'z'), 35),
            new("todigit '!'", m => A(m, 0x0A, '!'), 9999999),
            new("abs(-5)", m => A(m, 0x0E, unchecked((uint)-5)), 5),
            new("atoi(\" -123\")", m => { PokeStr(m, S1, " -123"); return A(m, 0x10, S1); }, unchecked((uint)-123)),
            new("atoi(\"0x1F\")", m => { PokeStr(m, S1, "0x1F"); return A(m, 0x10, S1); }, 31),
            new("atoi(\"017\") is octal (psx-spx)", m => { PokeStr(m, S1, "017"); return A(m, 0x10, S1); }, 15),
            new("strtol(\"0b101\", end, 10)", m => { PokeStr(m, S1, "0b101"); return A(m, 0x0D, S1, D, 10); }, 5, m => Peek32(m, D) == S1 + 5),
            new("strtol(\"o17\") octal prefix", m => { PokeStr(m, S1, "o17"); return A(m, 0x0D, S1, 0, 10); }, 15),
            new("strtoul(\"-5\") has no sign", m => { PokeStr(m, S1, "-5"); return A(m, 0x0C, S1, D, 10); }, 0, m => Peek32(m, D) == S1),
            new("atob", m => { PokeStr(m, S1, "42x"); return A(m, 0x12, S1, D); }, S1 + 2, m => Peek32(m, D) == 42),
            new("memcpy", m => { PokeStr(m, S1, "12345"); return A(m, 0x2A, D, S1, 5); }, D, m => PeekStr(m, D, 5) == "12345"),
            new("memcpy to 0 refused", m => A(m, 0x2A, 0, S1, 5), 0),
            new("bcopy", m => { PokeStr(m, S1, "xyz"); return A(m, 0x27, S1, D, 3); }, S1, m => PeekStr(m, D, 3) == "xyz"),
            new("memset", m => A(m, 0x2B, D, 0x41, 4), D, m => PeekStr(m, D, 4) == "AAAA"),
            new("memset len 0 gives 0", m => A(m, 0x2B, D, 0x41, 0), 0),
            new("bzero", m => { PokeStr(m, D, "abc"); return A(m, 0x28, D, 3); }, D, m => PeekBytes(m, D, 3).All(b => b == 0)),
            new("memcmp returns the bytes after the mismatch (psx-spx BUG)", m => { PokeStr(m, S1, "abXd"); PokeStr(m, S2, "abYc"); return A(m, 0x2D, S1, S2, 4); }, 1),
            new("memcmp equal", m => { PokeStr(m, S1, "abcd"); PokeStr(m, S2, "abcd"); return A(m, 0x2D, S1, S2, 4); }, 0),
            new("memchr", m => { PokeStr(m, S1, "abcdef"); return A(m, 0x2E, S1, 'd', 6); }, S1 + 3),
            new("memmove onto an overlap above copies len+1 bytes backward (psx-spx BUG)", m => { PokeStr(m, S1, "abcdef"); return A(m, 0x2C, S1 + 1, S1, 3); }, S1 + 1, m => PeekStr(m, S1, 6) == "aabcdf", m => PeekStr(m, S1, 6)),
            new("memmove without an overlap copies len bytes", m => { PokeStr(m, S1, "abcdef"); PokeStr(m, D, "------"); return A(m, 0x2C, D, S1, 3); }, D, m => PeekStr(m, D, 6) == "abc---", m => PeekStr(m, D, 6)),
            new("rand after srand(1)", m => { A(m, 0x30, 1); return A(m, 0x2F); }, ((1u * 0x41C64E6D + 0x3039) >> 16) & 0x7FFF),
            new("setjmp returns 0", m => A(m, 0x13, D), 0, m => Peek32(m, D) == Stop && Peek32(m, D + 4) == Stack),
            new("GetSystemInfo(5): RAM in KB", m => A(m, 0xB4, 5), 2048),
            new("SetMem(8), then the size at 60h", m => { A(m, 0x9F, 8); return Peek32(m, 0x80000060); }, 8),
            new("init_timer(1, 100, 1000h)", m => B(m, 0x02, 1, 100, 0x1000), 1, m => (m.Read32(0x1F801114) & 0x3FF) == 0x158 && (m.Read32(0x1F801118) & 0xFFFF) == 100),
            new("init_timer(3) refused", m => B(m, 0x02, 3, 100, 0), 0),
            new("enable_timer_irq(2) sets I_MASK bit 6", m => { m.IMask = 0; return B(m, 0x04, 2); }, 1, m => m.IMask == 0x40),
            new("enable_timer_irq(3) (vblank) gives 0", m => { m.IMask = 0; return B(m, 0x04, 3); }, 0, m => m.IMask == 1),
            new("ChangeClearRCnt's defaults for timers 0, 1, 2 and the vblank (bits 0..3)", m =>
            {
                uint bits = 0;
                for (uint t = 0; t < 4; t++) { uint old = C(m, 0x0A, t, 1); C(m, 0x0A, t, old); bits |= (old & 1) << (int)t; }
                return bits;
            }, 0xF),
            new("after InitPAD2 and StartPAD2: ChangeClearRCnt's vblank flag, I_MASK bit 0 (bits 0, 1)", m =>
            {
                m.IMask = 0;
                B(m, 0x12, Buf, 0x22, Buf + 0x40, 0x22);
                B(m, 0x13);
                uint old = C(m, 0x0A, 3, 1);
                C(m, 0x0A, 3, old);
                uint bits = (old & 1) | (m.IMask & 1) << 1;
                B(m, 0x14);
                C(m, 0x0A, 3, 1);
                return bits;
            }, 0x2),
            new("ChangeClearRCnt(0, 0) gives the old flag", m => { C(m, 0x0A, 0, 1); return C(m, 0x0A, 0, 0); }, 1),
            new("Krom2RawAdd(8140h): set 2's first glyph", m => B(m, 0x51, 0x8140), 0xBFC66000),
            new("Krom2RawAdd(889Fh): set 3's first glyph", m => B(m, 0x51, 0x889F), 0xBFC69D68),
        };
        // malloc and the heap
        cases.Add(new("malloc without InitHeap fails... after InitHeap gives the start + 4", m => { A(m, 0x39, Buf, 0x1000); return A(m, 0x33, 10); }, Buf + 4,
            m => Peek32(m, Buf) == 12));
        cases.Add(new("malloc twice, free, malloc reuses", m =>
        {
            A(m, 0x39, Buf, 0x1000);
            uint p1 = A(m, 0x33, 16), p2 = A(m, 0x33, 16);
            A(m, 0x34, p1);
            uint p3 = A(m, 0x33, 8);
            return p2 == Buf + 24 && p3 == p1 ? 1u : 0u;
        }, 1));
        cases.Add(new("calloc zeroes", m => { A(m, 0x39, Buf, 0x1000); PokeBytes(m, Buf + 4, [1, 2, 3, 4, 5, 6, 7, 8]); return A(m, 0x37, 2, 4); }, Buf + 4,
            m => PeekBytes(m, Buf + 4, 8).All(b => b == 0)));
        cases.Add(new("qsort and bsearch", m =>
        {
            A(m, 0x39, Buf, 0x1000);
            Code_(m, Code, "cmp:\n lw t0, 0(a0)\n lw t1, 0(a1)\n nop\n jr ra\n subu v0, t0, t1");
            uint arr = Buf2;
            uint[] v = [5, 3, 9, 1, 7];
            for (int i = 0; i < v.Length; i++) Poke32(m, arr + (uint)i * 4, v[i]);
            A(m, 0x31, arr, 5, 4, Code);
            Poke32(m, Buf2 + 0x100, 7);
            return A(m, 0x36, Buf2 + 0x100, arr, 5, 4, Code);
        }, Buf2 + 12, m => Enumerable.Range(0, 5).Select(i => Peek32(m, Buf2 + (uint)i * 4)).SequenceEqual(new uint[] { 1, 3, 5, 7, 9 })));
        foreach (var (text, list, want) in new[] { (",,TEXT,,,END", ",", "|EXT|ND"), ("A,BC,D", ",", "A|C"), (",,TEXT,,,END", ",.", "||TEXT|||END") })
        {
            var (t, l, w) = (text, list, want);
            cases.Add(new($"strtok(\"{t}\", \"{l}\")", m =>
            {
                PokeStr(m, S1, t);
                PokeStr(m, S2, l);
                var got = new List<string>();
                uint r = A(m, 0x23, S1, S2);
                for (int i = 0; i < 8 && r != 0; i++) { got.Add(PeekStr(m, r)); r = A(m, 0x23, 0, S2); }
                PokeStr(m, Buf2 + 0x200, string.Join("|", got));
                return string.Join("|", got) == w ? 1u : 0u;
            }, 1, Show: m => PeekStr(m, Buf2 + 0x200)));
        }
        RunCases("function", cases, bios, user);
    }

    static void RunCases(string kind, List<Case> cases, Ps1Bios bios, Ps1Bios? user)
    {
        var m = AtShell(bios);
        var u = user != null ? AtShell(user) : null;
        foreach (var c in cases)
        {
            uint got = c.Do(m);
            bool after = c.After?.Invoke(m) ?? true;
            Check(got == c.Want && after, $"{kind}: {c.Name} = {got:X8}" + (got == c.Want ? "" : $" (want {c.Want:X8})") + (after ? "" : ", memory wrong"));
            if (u != null)
            {
                uint ug = c.Do(u);
                bool ua = c.After?.Invoke(u) ?? true;
                if (ug != got || ua != after)
                    Diffs.Add($"{kind} {c.Name}: user BIOS {ug:X8}{(ua ? "" : " (memory differs)")}, built-in {got:X8}" + (c.Show != null ? $"; memory: user \"{c.Show(u)}\", built-in \"{c.Show(m)}\"" : ""));
            }
        }
    }
}

/// <summary>The kernel labels the generated data exports (Ps1BuiltInBios.Data.cs is internal to Ps1Core).</summary>
static class Ps1BuiltInBiosDataView
{
    static readonly IReadOnlyDictionary<string, long> Sym = Ps1BiosTest.Assemble(false).Symbols;
    public static uint FcbTable => (uint)Sym["fcb_table"];
    public static uint DcbTable => (uint)Sym["dcb_table"];
    public static uint ExcHandler => (uint)Sym["exc_handler"];
    public static uint BTable => (uint)Sym["b_table"];
    public static uint CTable => (uint)Sym["c_table"];
    public static uint ChangeClearPad => (uint)Sym["change_clear_pad"];
    public static uint ConfValues => (uint)Sym["conf_values"];
    public static uint BootName => (uint)Sym["boot_name"];
}
