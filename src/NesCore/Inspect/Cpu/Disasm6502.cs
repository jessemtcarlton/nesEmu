using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The 6502 family: the NMOS 6502 of the NES, the Atari 2600 (6507), 7800, 8-bit computers and the C64 (6510), with the unofficial
/// opcodes as nestest names them (the NES <see cref="Disassembler"/>); the CMOS 65C02 from WDC's W65C02S data sheet (the Lynx's
/// 65SC02 is a subset: it has no RMB, SMB, BBR or BBS); and the HuC6280 of the PC Engine, which adds block transfers, the
/// memory mapping instructions, ST0-2, TST, BSR and the speed switches (from Hudson's HuC6280 manual as summarised on the
/// public PC Engine developer pages). No mode bits.
/// </summary>
public sealed class Disasm6502 : IDisassembler
{
    public enum Variant { Nmos, Cmos, HuC6280 }

    public static readonly Disasm6502 Nmos = new(Variant.Nmos);
    public static readonly Disasm6502 Cmos = new(Variant.Cmos);
    public static readonly Disasm6502 HuC6280 = new(Variant.HuC6280);

    readonly Variant _variant;
    readonly string[] _names = new string[256];
    readonly char[] _modes = new char[256];

    Disasm6502(Variant v)
    {
        _variant = v;
        if (v == Variant.Nmos) return;
        // the official NMOS set, the rest NOPs, then the CMOS additions
        Span<byte> one = stackalloc byte[3];
        for (int op = 0; op < 256; op++)
        {
            one[0] = (byte)op;
            var b = one.ToArray();
            string text = Disassembler.Disassemble(a => a < b.Length ? b[a] : (byte)0, 0, out int len);
            string name = text.Split(' ')[0];
            _names[op] = name.StartsWith('*') ? "NOP" : name;
            _modes[op] = name.StartsWith('*') ? (op & 0x0F) switch { 0x02 => 'm', 0x03 or 0x0B => 'i', 0x04 => 'z', 0x0C => 'a', _ => len == 1 ? 'i' : len == 2 ? 'z' : 'a' } : NmosMode(op);
        }
        void Set(int op, string n, char m) { _names[op] = n; _modes[op] = m; }
        Set(0x04, "TSB", 'z'); Set(0x0C, "TSB", 'a'); Set(0x14, "TRB", 'z'); Set(0x1C, "TRB", 'a');
        string[] zpi = ["ORA", "AND", "EOR", "ADC", "STA", "LDA", "CMP", "SBC"];
        for (int i = 0; i < 8; i++) Set(0x12 + i * 0x20, zpi[i], 'n');
        Set(0x1A, "INC", 'A'); Set(0x3A, "DEC", 'A');
        Set(0x34, "BIT", 's'); Set(0x3C, "BIT", 'b'); Set(0x89, "BIT", 'm');
        Set(0x5A, "PHY", 'i'); Set(0x7A, "PLY", 'i'); Set(0xDA, "PHX", 'i'); Set(0xFA, "PLX", 'i');
        Set(0x64, "STZ", 'z'); Set(0x74, "STZ", 's'); Set(0x9C, "STZ", 'a'); Set(0x9E, "STZ", 'b');
        Set(0x7C, "JMP", 'J'); Set(0x80, "BRA", 'r');
        for (int i = 0; i < 8; i++)
        {
            Set(0x07 + i * 0x10, "RMB" + i, 'z'); Set(0x87 + i * 0x10, "SMB" + i, 'z');
            Set(0x0F + i * 0x10, "BBR" + i, 'B'); Set(0x8F + i * 0x10, "BBS" + i, 'B');
        }
        Set(0x44, "NOP", 'z'); Set(0x54, "NOP", 'z'); Set(0xD4, "NOP", 'z'); Set(0xF4, "NOP", 'z'); Set(0x5C, "NOP", 'a'); Set(0xDC, "NOP", 'a'); Set(0xFC, "NOP", 'a');
        if (v == Variant.Cmos) { Set(0xCB, "WAI", 'i'); Set(0xDB, "STP", 'i'); return; }
        Set(0xCB, "NOP", 'i'); Set(0xDB, "NOP", 'i');
        Set(0x02, "SXY", 'i'); Set(0x22, "SAX", 'i'); Set(0x42, "SAY", 'i'); Set(0x62, "CLA", 'i'); Set(0x82, "CLX", 'i'); Set(0xC2, "CLY", 'i');
        Set(0x03, "ST0", 'm'); Set(0x13, "ST1", 'm'); Set(0x23, "ST2", 'm'); Set(0x43, "TMA", 'm'); Set(0x53, "TAM", 'm');
        Set(0x44, "BSR", 'r'); Set(0x54, "CSL", 'i'); Set(0xD4, "CSH", 'i'); Set(0xF4, "SET", 'i');
        Set(0x73, "TII", 'k'); Set(0xC3, "TDD", 'k'); Set(0xD3, "TIN", 'k'); Set(0xE3, "TIA", 'k'); Set(0xF3, "TAI", 'k');
        Set(0x83, "TST", 'T'); Set(0xA3, "TST", 'U'); Set(0x93, "TST", 'V'); Set(0xB3, "TST", 'W');
    }

    static char NmosMode(int op)
    {
        var b = new byte[] { (byte)op, 0x12, 0x34 };
        string t = Disassembler.Disassemble(a => a < 3 ? b[a] : (byte)0, 0, out int len);
        string operand = t.Contains(' ') ? t[(t.IndexOf(' ') + 1)..] : "";
        if (len == 1) return operand == "A" ? 'A' : 'i';
        if (operand.StartsWith('#')) return 'm';
        if ((op & 0x1F) == 0x10) return 'r';
        return operand switch
        {
            "($12,X)" => 'f', "($12),Y" => 'g', "$12,X" => 's', "$12,Y" => 't', "$12" => 'z',
            "($3412)" => 'j', "$3412,X" => 'b', "$3412,Y" => 'd', _ => 'a',
        };
    }

    public string Name => _variant switch { Variant.Nmos => "6502", Variant.Cmos => "65C02", _ => "HuC6280" };
    public int MaxLength => _variant == Variant.HuC6280 ? 7 : 3;

    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        _ = mode;
        byte op = code[0];
        string text;
        int len;
        char m;
        string name;
        if (_variant == Variant.Nmos)
        {
            var b = code[..Math.Min(3, code.Length)].ToArray();
            ushort at = (ushort)pc;
            text = Disassembler.Disassemble(a => (ushort)(a - at) < b.Length ? b[(ushort)(a - at)] : (byte)0, at, out len);
            name = text.Split(' ')[0].TrimStart('*');
            m = (op & 0x1F) == 0x10 ? 'r' : op == 0x6C ? 'j' : 'a';
        }
        else
        {
            name = _names[op];
            m = _modes[op];
            (text, len) = Format(code, pc, name, m, _variant == Variant.HuC6280);
        }
        var flow = DisasmFlow.None;
        long target = -1;
        int w = (code.Length > 2 ? code[2] : 0) << 8 | (code.Length > 1 ? code[1] : 0);
        switch (name)
        {
            case "JSR": flow = DisasmFlow.Call; target = w; break;
            case "BSR": flow = DisasmFlow.Call; target = (pc + 2 + (sbyte)w) & 0xFFFF; break;
            case "BRK": flow = DisasmFlow.Call; break;
            case "RTS" or "RTI": flow = DisasmFlow.Return; break;
            case "JMP": flow = DisasmFlow.Jump; target = m == 'a' ? w : -1; break;
            case "BRA": flow = DisasmFlow.Jump; target = (pc + 2 + (sbyte)w) & 0xFFFF; break;
            default:
                if (m == 'r') { flow = DisasmFlow.Jump | DisasmFlow.Conditional; target = (pc + 2 + (sbyte)w) & 0xFFFF; }
                else if (m == 'B') { flow = DisasmFlow.Jump | DisasmFlow.Conditional; target = (pc + 3 + (sbyte)(code.Length > 2 ? code[2] : 0)) & 0xFFFF; }
                break;
        }
        return new DisasmLine(len, text, flow, target);
    }

    // huc: the HuC6280's zero page is logical $2000-$20FF, so a zero-page operand is printed as the address it reaches ($2034,
    // as the HuC6280 assembler writes it); $0034 there would be the VDC's I/O page
    static (string, int) Format(ReadOnlySpan<byte> bytes, long pc, string name, char m, bool huc)
    {
        byte[] code = bytes.ToArray();
        var c = CultureInfo.InvariantCulture;
        int B(int i) => i < code.Length ? code[i] : 0;
        string Z(int i) => huc ? string.Create(c, $"${0x2000 + B(i):X4}") : string.Create(c, $"${B(i):X2}");
        int w = B(1) | B(2) << 8;
        return m switch
        {
            'i' => (name, 1),
            'A' => (name + " A", 1),
            'm' => (string.Create(c, $"{name} #${B(1):X2}"), 2),
            'z' => ($"{name} {Z(1)}", 2),
            's' => ($"{name} {Z(1)},X", 2),
            't' => ($"{name} {Z(1)},Y", 2),
            'f' => ($"{name} ({Z(1)},X)", 2),
            'g' => ($"{name} ({Z(1)}),Y", 2),
            'n' => ($"{name} ({Z(1)})", 2),
            'r' => (string.Create(c, $"{name} ${(pc + 2 + (sbyte)B(1)) & 0xFFFF:X4}"), 2),
            'B' => (string.Create(c, $"{name} {Z(1)},${(pc + 3 + (sbyte)B(2)) & 0xFFFF:X4}"), 3),
            'j' => (string.Create(c, $"{name} (${w:X4})"), 3),
            'J' => (string.Create(c, $"{name} (${w:X4},X)"), 3),
            'b' => (string.Create(c, $"{name} ${w:X4},X"), 3),
            'd' => (string.Create(c, $"{name} ${w:X4},Y"), 3),
            'T' => (string.Create(c, $"{name} #${B(1):X2},{Z(2)}"), 3),
            'U' => (string.Create(c, $"{name} #${B(1):X2},{Z(2)},X"), 3),
            'V' => (string.Create(c, $"{name} #${B(1):X2},${B(2) | B(3) << 8:X4}"), 4),
            'W' => (string.Create(c, $"{name} #${B(1):X2},${B(2) | B(3) << 8:X4},X"), 4),
            'k' => (string.Create(c, $"{name} ${w:X4},${B(3) | B(4) << 8:X4},${B(5) | B(6) << 8:X4}"), 7),
            _ => (string.Create(c, $"{name} ${w:X4}"), 3),
        };
    }
}
