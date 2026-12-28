using System.Globalization;
using System.Text;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The ARM7TDMI (Game Boy Advance; the Nintendo DS's second CPU), from the instruction set encodings of ARM's ARM7TDMI data
/// sheet (ARM DDI 0029): ARM state (32-bit words, little-endian) and Thumb state (16-bit). Mode bit 1 = Thumb. A Thumb BL pair
/// decodes as one 4-byte instruction. The PC reads as the instruction's address + 8 (ARM) or + 4 (Thumb), so branch targets and
/// PC-relative loads print as absolute addresses.
/// </summary>
public sealed class DisasmArm7 : IDisassembler
{
    public static readonly DisasmArm7 Instance = new();

    /// <summary>The mode bit that selects Thumb.</summary>
    public const int Thumb = 1;

    public string Name => "ARM7TDMI";
    public int MaxLength => 4;

    static readonly string[] Cond = ["EQ", "NE", "CS", "CC", "MI", "PL", "VS", "VC", "HI", "LS", "GE", "LT", "GT", "LE", "", "NV"];
    static readonly string[] Dp = ["AND", "EOR", "SUB", "RSB", "ADD", "ADC", "SBC", "RSC", "TST", "TEQ", "CMP", "CMN", "ORR", "MOV", "BIC", "MVN"];
    static readonly string[] Shift = ["LSL", "LSR", "ASR", "ROR"];

    static string R(int r) => r switch { 13 => "SP", 14 => "LR", 15 => "PC", _ => "R" + r };

    static string RegList(int mask)
    {
        var sb = new StringBuilder("{");
        int k = 0;
        while (k < 16)
        {
            if ((mask >> k & 1) == 0) { k++; continue; }
            int s = k;
            while (k + 1 < 16 && (mask >> (k + 1) & 1) != 0) k++;
            if (sb.Length > 1) sb.Append(',');
            sb.Append(R(s));
            if (k > s) sb.Append('-').Append(R(k));
            k++;
        }
        return sb.Append('}').ToString();
    }

    public DisasmLine Decode(ReadOnlySpan<byte> bytes, long pc, int mode)
    {
        byte[] code = bytes.ToArray(); // the local functions below read it
        int B(int i) => i < code.Length ? code[i] : 0;
        var c = CultureInfo.InvariantCulture;
        var flow = DisasmFlow.None;
        long target = -1;
        if ((mode & Thumb) != 0)
        {
            int h = B(0) | B(1) << 8;
            int len = 2;
            string t = ThumbOp(h, B(2) | B(3) << 8, (uint)pc, c, ref len, ref flow, ref target);
            return new DisasmLine(len, t, flow, target);
        }
        uint op = (uint)(B(0) | B(1) << 8 | B(2) << 16 | B(3) << 24);
        string a = ArmOp(op, (uint)pc, c, ref flow, ref target);
        if (op >> 28 != 0xE && flow != DisasmFlow.None) flow |= DisasmFlow.Conditional;
        return new DisasmLine(4, a, flow, target);
    }

    static string Operand2(uint op, CultureInfo c)
    {
        if ((op & 0x02000000) != 0)
        {
            int rot = (int)(op >> 8 & 15) * 2;
            uint v = (op & 0xFF) >> rot | (op & 0xFF) << (32 - rot & 31);
            if (rot == 0) v = op & 0xFF;
            return string.Create(c, $"#${v:X}");
        }
        string rm = R((int)(op & 15));
        int type = (int)(op >> 5 & 3);
        if ((op & 0x10) != 0) return $"{rm},{Shift[type]} {R((int)(op >> 8 & 15))}";
        int amount = (int)(op >> 7 & 31);
        if (amount == 0)
        {
            if (type == 0) return rm;
            if (type == 3) return rm + ",RRX";
            amount = 32;
        }
        return string.Create(c, $"{rm},{Shift[type]} #{amount}");
    }

    static string ArmOp(uint op, uint pc, CultureInfo c, ref DisasmFlow flow, ref long target)
    {
        string cond = Cond[op >> 28];
        int rn = (int)(op >> 16 & 15), rd = (int)(op >> 12 & 15), rm = (int)(op & 15);
        if ((op & 0x0FFFFFF0) == 0x012FFF10)
        {
            flow = rm == 14 ? DisasmFlow.Return : DisasmFlow.Jump;
            return $"BX{cond} {R(rm)}";
        }
        if ((op & 0x0E000000) == 0x0A000000)
        {
            int off = (int)(op << 8) >> 6;
            target = (pc + 8 + off) & 0xFFFFFFFF;
            bool link = (op & 0x01000000) != 0;
            flow = link ? DisasmFlow.Call : DisasmFlow.Jump;
            return string.Create(c, $"{(link ? "BL" : "B")}{cond} ${target:X8}");
        }
        if ((op & 0x0F000000) == 0x0F000000) { flow = DisasmFlow.Call; return string.Create(c, $"SWI{cond} ${op & 0xFFFFFF:X}"); }
        if ((op & 0x0FC000F0) == 0x00000090)
        {
            bool acc = (op & 0x00200000) != 0, s = (op & 0x00100000) != 0;
            // MUL Rd is bits 19-16, Rn (accumulate) bits 15-12
            return acc ? $"MLA{cond}{(s ? "S" : "")} {R(rn)},{R(rm)},{R((int)(op >> 8 & 15))},{R(rd)}"
                       : $"MUL{cond}{(s ? "S" : "")} {R(rn)},{R(rm)},{R((int)(op >> 8 & 15))}";
        }
        if ((op & 0x0F8000F0) == 0x00800090)
        {
            string n = ((op & 0x00400000) != 0 ? "S" : "U") + ((op & 0x00200000) != 0 ? "MLAL" : "MULL");
            return $"{n}{cond}{((op & 0x00100000) != 0 ? "S" : "")} {R(rd)},{R(rn)},{R(rm)},{R((int)(op >> 8 & 15))}";
        }
        if ((op & 0x0FB00FF0) == 0x01000090)
            return $"SWP{cond}{((op & 0x00400000) != 0 ? "B" : "")} {R(rd)},{R(rm)},[{R(rn)}]";
        if ((op & 0x0E000090) == 0x00000090 && (op & 0x60) != 0)
        {
            // halfword and signed transfers
            bool load = (op & 0x00100000) != 0, pre = (op & 0x01000000) != 0, up = (op & 0x00800000) != 0, wb = (op & 0x00200000) != 0;
            string kind = (op >> 5 & 3) switch { 1 => "H", 2 => "SB", _ => "SH" };
            string off = (op & 0x00400000) != 0
                ? string.Create(c, $"#{(up ? "" : "-")}${(op >> 4 & 0xF0) | (op & 15):X}")
                : (up ? "" : "-") + R(rm);
            string addr = pre ? $"[{R(rn)},{off}]{(wb ? "!" : "")}" : $"[{R(rn)}],{off}";
            if (pre && rn == 15 && (op & 0x00400000) != 0)
                addr = string.Create(c, $"[${pc + 8 + (up ? 1 : -1) * ((op >> 4 & 0xF0) | (op & 15)):X8}]");
            if (load && rd == 15) flow = DisasmFlow.Jump;
            return $"{(load ? "LDR" : "STR")}{cond}{kind} {R(rd)},{addr}";
        }
        if ((op & 0x0FBF0FFF) == 0x010F0000) return $"MRS{cond} {R(rd)},{((op & 0x00400000) != 0 ? "SPSR" : "CPSR")}";
        if ((op & 0x0DB0F000) == 0x0120F000)
        {
            string psr = ((op & 0x00400000) != 0 ? "SPSR" : "CPSR") + "_" + ((op & 0x80000) != 0 ? "f" : "") + ((op & 0x40000) != 0 ? "s" : "")
                         + ((op & 0x20000) != 0 ? "x" : "") + ((op & 0x10000) != 0 ? "c" : "");
            return $"MSR{cond} {psr},{Operand2(op, c)}";
        }
        if ((op & 0x0C000000) == 0x00000000)
        {
            int opc = (int)(op >> 21 & 15);
            bool s = (op & 0x00100000) != 0;
            string o2 = Operand2(op, c);
            if (rd == 15 && opc is not (8 or 9 or 10 or 11))
                flow = opc == 13 && (op & 0x02000010) == 0 && rm == 14 ? DisasmFlow.Return : DisasmFlow.Jump;
            if (opc is >= 8 and <= 11) return $"{Dp[opc]}{cond}{(rd == 15 ? "P" : "")} {R(rn)},{o2}";
            if (opc is 13 or 15) return $"{Dp[opc]}{cond}{(s ? "S" : "")} {R(rd)},{o2}";
            return $"{Dp[opc]}{cond}{(s ? "S" : "")} {R(rd)},{R(rn)},{o2}";
        }
        if ((op & 0x0E000010) == 0x06000010) return string.Create(c, $"UND{cond} ${op:X8}");
        if ((op & 0x0C000000) == 0x04000000)
        {
            bool load = (op & 0x00100000) != 0, pre = (op & 0x01000000) != 0, up = (op & 0x00800000) != 0, wb = (op & 0x00200000) != 0;
            string b = (op & 0x00400000) != 0 ? "B" : "";
            string t = !pre && wb ? "T" : "";
            string off;
            if ((op & 0x02000000) == 0) off = string.Create(c, $"#{(up ? "" : "-")}${op & 0xFFF:X}");
            else
            {
                int amount = (int)(op >> 7 & 31), type = (int)(op >> 5 & 3);
                off = (up ? "" : "-") + R(rm) + (amount == 0 && type == 0 ? "" : amount == 0 && type == 3 ? ",RRX" : string.Create(c, $",{Shift[type]} #{(amount == 0 ? 32 : amount)}"));
            }
            string addr = pre ? $"[{R(rn)},{off}]{(wb ? "!" : "")}" : $"[{R(rn)}],{off}";
            if (pre && rn == 15 && (op & 0x02000000) == 0)
                addr = string.Create(c, $"[${pc + 8 + (up ? 1 : -1) * (op & 0xFFF):X8}]");
            if (load && rd == 15) flow = DisasmFlow.Jump;
            return $"{(load ? "LDR" : "STR")}{cond}{b}{t} {R(rd)},{addr}";
        }
        if ((op & 0x0E000000) == 0x08000000)
        {
            bool load = (op & 0x00100000) != 0;
            string am = ((op & 0x00800000) != 0 ? "I" : "D") + ((op & 0x01000000) != 0 ? "B" : "A");
            if (rn == 13) am = load ? am switch { "IA" => "FD", "IB" => "ED", "DA" => "FA", _ => "EA" } : am switch { "DB" => "FD", "DA" => "ED", "IB" => "FA", _ => "EA" };
            int mask = (int)(op & 0xFFFF);
            if (load && (mask & 0x8000) != 0) flow = rn == 13 ? DisasmFlow.Return : DisasmFlow.Jump;
            return $"{(load ? "LDM" : "STM")}{cond}{am} {R(rn)}{((op & 0x00200000) != 0 ? "!" : "")},{RegList(mask)}{((op & 0x00400000) != 0 ? "^" : "")}";
        }
        return string.Create(c, $"CP{cond} ${op:X8}");
    }

    static string ThumbOp(int h, int h2, uint pc, CultureInfo c, ref int len, ref DisasmFlow flow, ref long target)
    {
        int rd = h & 7, rs = h >> 3 & 7, rn = h >> 6 & 7;
        switch (h >> 13)
        {
            case 0:
                if ((h & 0x1800) == 0x1800)
                {
                    bool imm = (h & 0x400) != 0, sub = (h & 0x200) != 0;
                    return $"{(sub ? "SUB" : "ADD")} R{rd},R{rs},{(imm ? "#" + rn : "R" + rn)}";
                }
                {
                    int amount = h >> 6 & 31;
                    int type = h >> 11 & 3;
                    if (type != 0 && amount == 0) amount = 32;
                    return string.Create(c, $"{Shift[type]} R{rd},R{rs},#{amount}");
                }
            case 1:
            {
                string[] n = ["MOV", "CMP", "ADD", "SUB"];
                return string.Create(c, $"{n[h >> 11 & 3]} R{h >> 8 & 7},#${h & 0xFF:X}");
            }
            case 2:
                if ((h & 0xFC00) == 0x4000)
                {
                    string[] n = ["AND", "EOR", "LSL", "LSR", "ASR", "ADC", "SBC", "ROR", "TST", "NEG", "CMP", "CMN", "ORR", "MUL", "BIC", "MVN"];
                    return $"{n[h >> 6 & 15]} R{rd},R{rs}";
                }
                if ((h & 0xFC00) == 0x4400)
                {
                    int o = h >> 8 & 3;
                    int d = rd | (h >> 4 & 8), s = h >> 3 & 15;
                    if (o == 3)
                    {
                        flow = s == 14 ? DisasmFlow.Return : DisasmFlow.Jump;
                        return "BX " + R(s);
                    }
                    if (d == 15 && o != 1) flow = DisasmFlow.Jump;
                    return $"{(o == 0 ? "ADD" : o == 1 ? "CMP" : "MOV")} {R(d)},{R(s)}";
                }
                if ((h & 0xF800) == 0x4800)
                {
                    uint addr = ((pc + 4) & ~3u) + (uint)(h & 0xFF) * 4;
                    return string.Create(c, $"LDR R{h >> 8 & 7},[${addr:X8}]");
                }
                {
                    string[] n = (h & 0x200) == 0 ? ["STR", "STRB", "LDR", "LDRB"] : ["STRH", "LDSB", "LDRH", "LDSH"];
                    return $"{n[h >> 10 & 3]} R{rd},[R{rs},R{rn}]";
                }
            case 3:
            {
                bool b = (h & 0x1000) != 0, load = (h & 0x800) != 0;
                int off = (h >> 6 & 31) * (b ? 1 : 4);
                return string.Create(c, $"{(load ? "LDR" : "STR")}{(b ? "B" : "")} R{rd},[R{rs},#${off:X}]");
            }
            case 4:
                if ((h & 0x1000) == 0)
                    return string.Create(c, $"{((h & 0x800) != 0 ? "LDRH" : "STRH")} R{rd},[R{rs},#${(h >> 6 & 31) * 2:X}]");
                return string.Create(c, $"{((h & 0x800) != 0 ? "LDR" : "STR")} R{h >> 8 & 7},[SP,#${(h & 0xFF) * 4:X}]");
            case 5:
                if ((h & 0x1000) == 0)
                    return string.Create(c, $"ADD R{h >> 8 & 7},{((h & 0x800) != 0 ? "SP" : "PC")},#${(h & 0xFF) * 4:X}");
                if ((h & 0x0F00) == 0x0000)
                    return string.Create(c, $"ADD SP,#{((h & 0x80) != 0 ? "-" : "")}${(h & 0x7F) * 4:X}");
                if ((h & 0x0600) == 0x0400)
                {
                    bool pop = (h & 0x800) != 0;
                    int mask = h & 0xFF;
                    if ((h & 0x100) != 0) mask |= pop ? 0x8000 : 0x4000;
                    if (pop && (h & 0x100) != 0) flow = DisasmFlow.Return;
                    return $"{(pop ? "POP" : "PUSH")} {RegList(mask)}";
                }
                return string.Create(c, $"DCW ${h:X4}");
            case 6:
                if ((h & 0x1000) == 0)
                    return $"{((h & 0x800) != 0 ? "LDMIA" : "STMIA")} R{h >> 8 & 7}!,{RegList(h & 0xFF)}";
                {
                    int cond = h >> 8 & 15;
                    if (cond == 15) { flow = DisasmFlow.Call; return string.Create(c, $"SWI ${h & 0xFF:X2}"); }
                    if (cond == 14) return string.Create(c, $"DCW ${h:X4}");
                    target = (pc + 4 + (uint)((sbyte)(h & 0xFF) * 2)) & 0xFFFFFFFF;
                    flow = DisasmFlow.Jump | DisasmFlow.Conditional;
                    return string.Create(c, $"B{Cond[cond]} ${target:X8}");
                }
            default:
                if ((h & 0x1800) == 0)
                {
                    int off = (h & 0x7FF) << 21 >> 20;
                    target = (pc + 4 + (uint)off) & 0xFFFFFFFF;
                    flow = DisasmFlow.Jump;
                    return string.Create(c, $"B ${target:X8}");
                }
                if ((h & 0x1800) == 0x1000 && (h2 & 0xF800) == 0xF800)
                {
                    len = 4;
                    int hi = (h & 0x7FF) << 21 >> 9;
                    target = (pc + 4 + (uint)hi + (uint)((h2 & 0x7FF) << 1)) & 0xFFFFFFFF;
                    flow = DisasmFlow.Call;
                    return string.Create(c, $"BL ${target:X8}");
                }
                return string.Create(c, $"BL{((h & 0x800) != 0 ? "L" : "H")} ${h & 0x7FF:X}");
        }
    }
}
