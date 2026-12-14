using System.Text;

namespace NesCore;

/// <summary>6502 disassembler (nestest-style: unofficial opcodes are prefixed with '*').</summary>
public static class Disassembler
{
    static readonly string[] Names = (
        "BRK ORA *KIL *SLO *NOP ORA ASL *SLO PHP ORA ASL *ANC *NOP ORA ASL *SLO " +
        "BPL ORA *KIL *SLO *NOP ORA ASL *SLO CLC ORA *NOP *SLO *NOP ORA ASL *SLO " +
        "JSR AND *KIL *RLA BIT AND ROL *RLA PLP AND ROL *ANC BIT AND ROL *RLA " +
        "BMI AND *KIL *RLA *NOP AND ROL *RLA SEC AND *NOP *RLA *NOP AND ROL *RLA " +
        "RTI EOR *KIL *SRE *NOP EOR LSR *SRE PHA EOR LSR *ALR JMP EOR LSR *SRE " +
        "BVC EOR *KIL *SRE *NOP EOR LSR *SRE CLI EOR *NOP *SRE *NOP EOR LSR *SRE " +
        "RTS ADC *KIL *RRA *NOP ADC ROR *RRA PLA ADC ROR *ARR JMP ADC ROR *RRA " +
        "BVS ADC *KIL *RRA *NOP ADC ROR *RRA SEI ADC *NOP *RRA *NOP ADC ROR *RRA " +
        "*NOP STA *NOP *SAX STY STA STX *SAX DEY *NOP TXA *XAA STY STA STX *SAX " +
        "BCC STA *KIL *SHA STY STA STX *SAX TYA STA TXS *TAS *SHY STA *SHX *SHA " +
        "LDY LDA LDX *LAX LDY LDA LDX *LAX TAY LDA TAX *LXA LDY LDA LDX *LAX " +
        "BCS LDA *KIL *LAX LDY LDA LDX *LAX CLV LDA TSX *LAS LDY LDA LDX *LAX " +
        "CPY CMP *NOP *DCP CPY CMP DEC *DCP INY CMP DEX *AXS CPY CMP DEC *DCP " +
        "BNE CMP *KIL *DCP *NOP CMP DEC *DCP CLD CMP *NOP *DCP *NOP CMP DEC *DCP " +
        "CPX SBC *NOP *ISC CPX SBC INC *ISC INX SBC NOP *SBC CPX SBC INC *ISC " +
        "BEQ SBC *KIL *ISC *NOP SBC INC *ISC SED SBC *NOP *ISC *NOP SBC INC *ISC").Split(' ');

    // i=implied A=accumulator m=imm z=zp s=zp,X t=zp,Y a=abs j=(abs) b=abs,X d=abs,Y f=(zp,X) g=(zp),Y r=rel
    static readonly string Modes =
        "ififzzzzimAmaaaa" +
        "rgigssssididbbbb" +
        "afifzzzzimAmaaaa" +
        "rgigssssididbbbb" +
        "ififzzzzimAmaaaa" +
        "rgigssssididbbbb" +
        "ififzzzzimAmjaaa" +
        "rgigssssididbbbb" +
        "mfmfzzzzimimaaaa" +
        "rgigssttididbbdd" +
        "mfmfzzzzimimaaaa" +
        "rgigssttididbbdd" +
        "mfmfzzzzimimaaaa" +
        "rgigssssididbbbb" +
        "mfmfzzzzimimaaaa" +
        "rgigssssididbbbb";

    /// <summary>Instruction length in bytes for an opcode.</summary>
    public static int Length(byte op) => Modes[op] switch { 'i' or 'A' => 1, 'm' or 'z' or 's' or 't' or 'f' or 'g' or 'r' => 2, _ => 3 };

    /// <summary>True for (zp,X) / (zp),Y instructions (their data access is an indirect read/write).</summary>
    public static bool IsIndirectData(byte op) => Modes[op] is 'f' or 'g';

    /// <summary>True if the opcode is an unofficial one (nestest '*' prefix).</summary>
    public static bool IsUnofficial(byte op) => Names[op][0] == '*';

    public static string Disassemble(Func<ushort, byte> peek, ushort addr, out int length)
        => Disassemble(peek, addr, out length, null);

    /// <summary>
    /// Disassembles one instruction. When <paramref name="sym"/> is given it is asked for a label for every address
    /// operand (zero page, absolute, indexed, indirect and branch targets); null = print $hex.
    /// </summary>
    public static string Disassemble(Func<ushort, byte> peek, ushort addr, out int length, Func<ushort, string?>? sym)
    {
        byte op = peek(addr);
        char mode = Modes[op];
        string name = Names[op];
        string Z(int v) => sym?.Invoke((ushort)v) ?? $"${v:X2}";
        string A(int v) => sym?.Invoke((ushort)v) ?? $"${v:X4}";
        switch (mode)
        {
            case 'i': length = 1; return name;
            case 'A': length = 1; return name + " A";
            case 'm': length = 2; return $"{name} #${peek((ushort)(addr + 1)):X2}";
            case 'z': length = 2; return $"{name} {Z(peek((ushort)(addr + 1)))}";
            case 's': length = 2; return $"{name} {Z(peek((ushort)(addr + 1)))},X";
            case 't': length = 2; return $"{name} {Z(peek((ushort)(addr + 1)))},Y";
            case 'f': length = 2; return $"{name} ({Z(peek((ushort)(addr + 1)))},X)";
            case 'g': length = 2; return $"{name} ({Z(peek((ushort)(addr + 1)))}),Y";
            case 'r':
            {
                length = 2;
                ushort target = (ushort)(addr + 2 + (sbyte)peek((ushort)(addr + 1)));
                return $"{name} {A(target)}";
            }
            default:
            {
                length = 3;
                int v = peek((ushort)(addr + 1)) | peek((ushort)(addr + 2)) << 8;
                return mode switch
                {
                    'j' => $"{name} ({A(v)})",
                    'b' => $"{name} {A(v)},X",
                    'd' => $"{name} {A(v)},Y",
                    _ => $"{name} {A(v)}",
                };
            }
        }
    }
}
