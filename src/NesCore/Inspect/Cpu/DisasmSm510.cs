using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The Sharp SM510 and SM-5A, the Game &amp; Watch microcontrollers, from Sharp's data books (the SM510 instruction table; the
/// SM500 table with the SM-5A sheet's changes, docs/cleanroom/GWCORE.md). The program counter's step within a 64-byte page is a
/// polynomial counter, so the ROM's bytes do not run in address order: the debugger's addresses are in execution order instead,
/// page x 64 + the step's place in the counter's sequence (<see cref="IndexOf"/>; the sequence 0, 20h, 30h, 38h, ... is the
/// core's, GwCpu.NextStep), and the bytes given to <see cref="Decode"/> are in that order, so a two-byte instruction's second
/// byte follows its first. Targets are given in the same addresses. Mode bit 0: the SM-5A (clear: the SM510); bit 1: the SM-5A is
/// in a subroutine now (its TR stays in the page and its TRS jumps within the subroutine pages; outside one, TR goes to the page
/// SSR or the last call left, not known here, and TRS calls field 1, page 0: after an SSR it calls the page SSR gave instead).
/// The SM510's TM calls through the index table at page 0, so its target is not given. The skip instructions (TC, TAM, ...)
/// are shown as plain instructions: they skip the next one.
/// </summary>
public sealed class DisasmSm510 : IDisassembler
{
    /// <summary>The disassembler (it keeps no state).</summary>
    public static readonly DisasmSm510 Instance = new();

    /// <inheritdoc/>
    public string Name => "SM510 / SM-5A";

    /// <inheritdoc/>
    public int MaxLength => 2;

    /// <summary>Mode bit 0: the SM-5A's table.</summary>
    public const int ModeSm5a = 1;

    /// <summary>Mode bit 1: the SM-5A is in a subroutine.</summary>
    public const int ModeInSubroutine = 2;

    static readonly int[] Steps = MakeSteps(), Index = MakeIndex();

    static int[] MakeSteps()
    {
        var s = new int[64];
        int pl = 0;
        for (int i = 0; i < 63; i++)
        {
            s[i] = pl;
            pl = (pl >> 1) | ((~(pl ^ (pl >> 1)) & 1) << 5);
        }
        s[63] = 63; // the counter's unused state
        return s;
    }

    static int[] MakeIndex()
    {
        var x = new int[64];
        for (int i = 0; i < 64; i++) x[Steps[i]] = i;
        return x;
    }

    /// <summary>The place of step <paramref name="pl"/> (0-63) in the counter's sequence.</summary>
    public static int IndexOf(int pl) => Index[pl & 63];

    /// <summary>The step at place <paramref name="index"/> (0-63) of the counter's sequence.</summary>
    public static int StepAt(int index) => Steps[index & 63];

    /// <summary>The debugger's address of page <paramref name="page"/>, step <paramref name="pl"/>.</summary>
    public static long Address(int page, int pl) => (long)page * 64 + Index[pl & 63];

    /// <summary>The ROM image's offset (page x 64 + step) of debugger address <paramref name="address"/>.</summary>
    public static long RomOffset(long address) => (address & ~63L) + Steps[(int)(address & 63)];

    static readonly string?[] Sm510 = MakeSm510(), Sm5a = MakeSm5a();

    static string?[] Common()
    {
        var n = new string?[256];
        n[0x00] = "SKIP"; n[0x02] = "SBM"; n[0x08] = "ADD"; n[0x0A] = "COMA"; n[0x0B] = "EXBLA";
        for (int b = 0; b < 4; b++) { n[0x04 + b] = "RM " + b; n[0x0C + b] = "SM " + b; n[0x54 + b] = "TMI " + b; }
        for (int x = 0; x < 4; x++) { n[0x10 + x] = "EXC " + x; n[0x14 + x] = "EXCI " + x; n[0x18 + x] = "LDA " + x; n[0x1C + x] = "EXCD " + x; }
        for (int i = 0; i < 16; i++)
        {
            n[0x20 + i] = string.Create(CultureInfo.InvariantCulture, $"LAX {i}");
            n[0x30 + i] = string.Create(CultureInfo.InvariantCulture, $"ADX {i}");
            n[0x40 + i] = string.Create(CultureInfo.InvariantCulture, $"LB {i}");
        }
        n[0x51] = "TB"; n[0x52] = "TC"; n[0x53] = "TAM"; n[0x5A] = "TA0"; n[0x5B] = "TABL";
        n[0x62] = "WR"; n[0x63] = "WS"; n[0x64] = "INCB"; n[0x65] = "IDIV"; n[0x66] = "RC"; n[0x67] = "SC"; n[0x6A] = "KTA";
        n[0x6B] = "ROT"; n[0x6C] = "DECB";
        return n;
    }

    static string?[] MakeSm510()
    {
        var n = Common();
        n[0x01] = "ATBP"; n[0x03] = "ATPL"; n[0x09] = "ADD11"; n[0x3A] = "DC"; n[0x58] = "TIS"; n[0x59] = "ATL"; n[0x5D] = "CEND";
        n[0x5E] = "TAL"; n[0x60] = "ATFC"; n[0x61] = "ATR"; n[0x68] = "TF1"; n[0x69] = "TF4"; n[0x6D] = "BDC";
        n[0x6E] = "RTN0"; n[0x6F] = "RTN1";
        return n;
    }

    static string?[] MakeSm5a()
    {
        var n = Common();
        n[0x01] = "ATR"; n[0x03] = "ATBP"; n[0x09] = "ADDC"; n[0x30] = "ATS"; n[0x50] = "TA"; n[0x58] = "TG"; n[0x59] = "PTW";
        n[0x5C] = "TW"; n[0x5D] = "DTW"; n[0x60] = "COMCN"; n[0x61] = "PDTW"; n[0x68] = "RMF"; n[0x69] = "SMF"; n[0x6D] = "COMCB";
        n[0x6E] = "RTN"; n[0x6F] = "RTNS";
        for (int i = 0; i < 4; i++) n[0x54 + i] = "TM " + i;
        for (int i = 0; i < 16; i++) n[0x70 + i] = string.Create(CultureInfo.InvariantCulture, $"SSR {i}");
        return n;
    }

    static string Hex(long a) => "$" + a.ToString("X3", CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        int op = code.Length > 0 ? code[0] : 0, b = code.Length > 1 ? code[1] : 0;
        int page = (int)(pc >> 6);
        if ((mode & ModeSm5a) != 0) return DecodeSm5a(op, b, page, (mode & ModeInSubroutine) != 0);
        switch (op)
        {
            case 0x5F: return Plain(2, string.Create(CultureInfo.InvariantCulture, $"LBL ${b:X2}"));
            case >= 0x70 and <= 0x7A:
            {
                long t = Address((b >> 6) << 4 | (op & 15), b & 63);
                return new DisasmLine(2, "TL " + Hex(t), DisasmFlow.Jump, t);
            }
            case >= 0x7C and <= 0x7F:
            {
                long t = Address((b >> 6) << 4 | (op & 3), b & 63);
                return new DisasmLine(2, "TML " + Hex(t), DisasmFlow.Call, t);
            }
            case 0x03: return new DisasmLine(1, "ATPL", DisasmFlow.Jump, -1);
            case 0x6E or 0x6F: return new DisasmLine(1, Sm510[op]!, DisasmFlow.Return, -1);
            case >= 0x80 and <= 0xBF:
            {
                long t = Address(page, op & 63);
                return new DisasmLine(1, "T " + Hex(t), DisasmFlow.Jump, t);
            }
            case >= 0xC0: return new DisasmLine(1, string.Create(CultureInfo.InvariantCulture, $"TM ${op & 63:X2}"), DisasmFlow.Call, -1);
            default: return Plain(1, Sm510[op] ?? string.Create(CultureInfo.InvariantCulture, $"db ${op:X2}"));
        }
    }

    static DisasmLine DecodeSm5a(int op, int b, int page, bool inSubroutine)
    {
        switch (op)
        {
            case 0x5E:
                return Plain(2, b switch { 0x00 => "GEND", 0x04 => "DTA", _ => string.Create(CultureInfo.InvariantCulture, $"db $5E,${b:X2}") });
            case 0x5F: return Plain(2, string.Create(CultureInfo.InvariantCulture, $"LBL ${b:X2}"));
            case 0x6E or 0x6F: return new DisasmLine(1, Sm5a[op]!, DisasmFlow.Return, -1);
            case >= 0x80 and <= 0xBF:
            {
                long t = inSubroutine ? Address(page, op & 63) : -1;
                return new DisasmLine(1, string.Create(CultureInfo.InvariantCulture, $"TR ${op & 63:X2}"), DisasmFlow.Jump, t);
            }
            case >= 0xC0:
                if (inSubroutine)
                {
                    long t = Address((page & ~3) | ((op >> 4) & 3), op & 15);
                    return new DisasmLine(1, "TRS " + Hex(t), DisasmFlow.Jump, t);
                }
                else
                {
                    long t = Address(16, op & 63);
                    return new DisasmLine(1, "TRS " + Hex(t), DisasmFlow.Call, t);
                }
            default: return Plain(1, Sm5a[op] ?? string.Create(CultureInfo.InvariantCulture, $"db ${op:X2}"));
        }
    }

    static DisasmLine Plain(int length, string text) => new(length, text, DisasmFlow.None, -1);
}
