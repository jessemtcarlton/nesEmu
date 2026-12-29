using NesCore.Inspect.Cpu;

static partial class DisasmTest
{
    // ---------------------------------------------------------------- SM510 / SM-5A (Sharp data books; addresses in execution order)

    static DisasmLine G(long pc, int mode, params byte[] b) => DisasmSm510.Instance.Decode(b.Length < 2 ? [.. b, 0] : b, pc, mode);

    static void Sm510()
    {
        // the step counter's sequence: 63 places, each step once, 3Fh last (unused), and the mapping both ways
        var seen = new HashSet<int>();
        bool order = DisasmSm510.StepAt(0) == 0 && DisasmSm510.StepAt(1) == 0x20 && DisasmSm510.StepAt(2) == 0x30 && DisasmSm510.StepAt(63) == 63;
        for (int i = 0; i < 64; i++) { seen.Add(DisasmSm510.StepAt(i)); order &= DisasmSm510.IndexOf(DisasmSm510.StepAt(i)) == i; }
        Check(order && seen.Count == 64 && DisasmSm510.RomOffset(0x37 * 64 + 1) == 0x37 * 64 + 0x20,
            "SM510: the debugger's addresses follow the step counter (0, 20h, 30h, ...), each step once, and map back to ROM offsets");
        bool lengths = true;
        for (int op = 0; op < 256; op++)
        {
            bool two510 = op is 0x5F or (>= 0x70 and <= 0x7A) or (>= 0x7C and <= 0x7F), two5a = op is 0x5E or 0x5F;
            lengths &= G(0, 0, (byte)op).Length == (two510 ? 2 : 1) && G(0, DisasmSm510.ModeSm5a, (byte)op).Length == (two5a ? 2 : 1);
        }
        Check(lengths, "SM510 / SM-5A: the two-byte instructions are LBL, TL, TML (SM510) and LBL, GEND / DTA (SM-5A)");
        long main = 0x37 * 64;
        Text("SM510 LAX", G(main, 0, 0x25), "LAX 5");
        Text("SM510 ADX", G(main, 0, 0x31), "ADX 1");
        Text("SM510 DC", G(main, 0, 0x3A), "DC");
        Text("SM510 EXCI", G(main, 0, 0x16), "EXCI 2");
        Text("SM510 TMI", G(main, 0, 0x55), "TMI 1");
        Text("SM510 LBL", G(main, 0, 0x5F, 0x6A), "LBL $6A", length: 2);
        Text("SM510 T (in the page, execution order)", G(main + 5, 0, 0xA0), "T $DC1", DisasmFlow.Jump, main + 1);
        Text("SM510 TL", G(main, 0, 0x72, 0xC0), "TL $C80", DisasmFlow.Jump, 0x32 * 64, 2);
        Text("SM510 TML", G(main + 3, 0, 0x7C, 0xC0), "TML $C00", DisasmFlow.Call, 0x30 * 64, 2);
        Text("SM510 TM", G(main, 0, 0xC5), "TM $05", DisasmFlow.Call);
        Text("SM510 RTN0", G(main, 0, 0x6E), "RTN0", DisasmFlow.Return);
        Text("SM510 RTN1", G(main, 0, 0x6F), "RTN1", DisasmFlow.Return);
        Text("SM510 ATPL", G(main, 0, 0x03), "ATPL", DisasmFlow.Jump);
        Text("SM510 CEND", G(main, 0, 0x5D), "CEND");
        Text("SM510 undefined", G(main, 0, 0x7B), "db $7B");
        int m5 = DisasmSm510.ModeSm5a;
        long p15 = 15 * 64;
        Text("SM-5A ATR", G(p15, m5, 0x01), "ATR");
        Text("SM-5A TA", G(p15, m5, 0x50), "TA");
        Text("SM-5A GEND", G(p15, m5, 0x5E, 0x00), "GEND", length: 2);
        Text("SM-5A DTA", G(p15, m5, 0x5E, 0x04), "DTA", length: 2);
        Text("SM-5A SSR", G(p15, m5, 0x73), "SSR 3");
        Text("SM-5A TR outside a subroutine (page not known)", G(p15, m5, 0x80), "TR $00", DisasmFlow.Jump, -1);
        Text("SM-5A TR in a subroutine", G(16 * 64 + 4, m5 | DisasmSm510.ModeInSubroutine, 0xA0), "TR $20", DisasmFlow.Jump, 16 * 64 + 1);
        Text("SM-5A TRS calls field 1, page 0", G(p15, m5, 0xE0), "TRS $401", DisasmFlow.Call, 16 * 64 + 1);
        Text("SM-5A TRS in a subroutine", G(17 * 64, m5 | DisasmSm510.ModeInSubroutine, 0xD0), "TRS $440", DisasmFlow.Jump, 17 * 64);
        Text("SM-5A RTNS", G(p15, m5, 0x6F), "RTNS", DisasmFlow.Return);
        Text("SM-5A undefined", G(p15, m5, 0x5E, 0x07), "db $5E,$07", length: 2);
    }
}
