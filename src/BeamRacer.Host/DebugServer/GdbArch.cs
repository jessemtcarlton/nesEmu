using System.Text;
using NesCore.Inspect.Cpu;

namespace NesEmu.DebugServer;

/// <summary>
/// How a processor's registers go into GDB's 'g' packet and its target description (GDB manual, "Target Descriptions" and the
/// standard features org.gnu.gdb.arm.core, org.gnu.gdb.m68k.core and org.gnu.gdb.i386.core). The ARM7TDMI, the 68000, the Z80, the
/// SH-2 and the 386 have GDB architectures (the Z80's since GDB 11); the 6502 family, the 65816, the SM83, the SPC700 and the other
/// processors do not, so their descriptions name no architecture and are only for tools that read the description themselves.
/// </summary>
public sealed class GdbArch
{
    /// <summary>One register: its GDB name, its width in bits, and how to read and write it from the processor's registers.</summary>
    public sealed record Reg(string Name, int Bits, Func<DebugCpu, long> Get, Func<DebugCpu, long, bool> Set, string Type = "int");

    public GdbArch(string? architecture, string feature, bool bigEndian, int pcIndex, Reg[] regs)
    {
        Architecture = architecture;
        Feature = feature;
        BigEndian = bigEndian;
        PcIndex = pcIndex;
        Registers = regs;
    }

    /// <summary>GDB's architecture name ("arm", "m68k", "z80"), or null when GDB has none.</summary>
    public string? Architecture { get; }
    public string Feature { get; }
    public bool BigEndian { get; }
    /// <summary>The register that is the PC (for the 'T' stop reply).</summary>
    public int PcIndex { get; }
    public IReadOnlyList<Reg> Registers { get; }

    /// <summary>True when mainline GDB knows this architecture.</summary>
    public bool GdbKnows => Architecture != null;

    /// <summary>The target description XML.</summary>
    public string TargetXml()
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\"?>\n<!DOCTYPE target SYSTEM \"gdb-target.dtd\">\n<target version=\"1.0\">\n");
        if (Architecture != null) sb.Append("  <architecture>").Append(Architecture).Append("</architecture>\n");
        sb.Append("  <feature name=\"").Append(Feature).Append("\">\n");
        foreach (var r in Registers)
            sb.Append("    <reg name=\"").Append(r.Name).Append("\" bitsize=\"").Append(r.Bits).Append("\" type=\"").Append(r.Type).Append("\"/>\n");
        sb.Append("  </feature>\n</target>\n");
        return sb.ToString();
    }

    /// <summary>A register's value in target byte order, as hex.</summary>
    public void AppendHex(StringBuilder sb, int index, DebugCpu cpu)
    {
        ArgumentNullException.ThrowIfNull(sb);
        var r = Registers[index];
        ulong v = (ulong)r.Get(cpu);
        int bytes = r.Bits / 8;
        for (int i = 0; i < bytes; i++)
        {
            int shift = BigEndian ? (bytes - 1 - i) * 8 : i * 8;
            sb.Append(((byte)(v >> shift)).ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Reads a register's value from target-order hex.</summary>
    public long ParseHex(int index, ReadOnlySpan<char> hex)
    {
        int bytes = Registers[index].Bits / 8;
        if (hex.Length < bytes * 2) throw new FormatException("register value too short");
        ulong v = 0;
        for (int i = 0; i < bytes; i++)
        {
            ulong b = (ulong)Convert.ToByte(hex.Slice(i * 2, 2).ToString(), 16);
            int shift = BigEndian ? (bytes - 1 - i) * 8 : i * 8;
            v |= b << shift;
        }
        return (long)v;
    }

    /// <summary>Bytes of all the registers in the 'g' packet.</summary>
    public int PacketBytes => Registers.Sum(r => r.Bits / 8);

    static int Index(DebugCpu c, string name)
    {
        for (int i = 0; i < c.RegisterNames.Count; i++) if (c.RegisterNames[i] == name) return i;
        return -1;
    }

    /// <summary>A register read and written through the processor's own register of that name.</summary>
    static Reg Of(string gdbName, int bits, string ours, string type = "int") =>
        new(gdbName, bits, c => Index(c, ours) is int i and >= 0 ? c.GetRegister(i) : 0,
            (c, v) => Index(c, ours) is int i and >= 0 && c.SetRegister(i, v), type);

    /// <summary>The layout for a processor, by its instruction set.</summary>
    public static GdbArch For(DebugCpu cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        switch (cpu.Disassembler.Name)
        {
            case "ARM7TDMI":
            {
                var regs = new List<Reg>();
                for (int i = 0; i < 13; i++) regs.Add(Of("r" + i, 32, "R" + i));
                regs.Add(Of("sp", 32, "SP", "data_ptr"));
                regs.Add(Of("lr", 32, "LR"));
                regs.Add(Of("pc", 32, "PC", "code_ptr"));
                regs.Add(Of("cpsr", 32, "CPSR"));
                return new GdbArch("arm", "org.gnu.gdb.arm.core", false, 15, [.. regs]);
            }
            case "68000":
            {
                var regs = new List<Reg>();
                for (int i = 0; i < 8; i++) regs.Add(Of("d" + i, 32, "D" + i));
                for (int i = 0; i < 6; i++) regs.Add(Of("a" + i, 32, "A" + i, "data_ptr"));
                regs.Add(Of("fp", 32, "A6", "data_ptr"));
                regs.Add(Of("sp", 32, "A7", "data_ptr"));
                regs.Add(Of("ps", 32, "SR"));
                regs.Add(Of("pc", 32, "PC", "code_ptr"));
                return new GdbArch("m68k", "org.gnu.gdb.m68k.core", true, 17, [.. regs]);
            }
            case "Z80":
            {
                Reg[] regs =
                [
                    Of("af", 16, "AF"), Of("bc", 16, "BC"), Of("de", 16, "DE"), Of("hl", 16, "HL"),
                    Of("sp", 16, "SP", "data_ptr"), Of("pc", 16, "PC", "code_ptr"), Of("ix", 16, "IX"), Of("iy", 16, "IY"),
                    Of("af'", 16, "AF'"), Of("bc'", 16, "BC'"), Of("de'", 16, "DE'"), Of("hl'", 16, "HL'"),
                    new("ir", 16, c => Index(c, "I") is int i and >= 0 ? c.GetRegister(i) << 8 | c.GetRegister(Index(c, "R")) : 0, (_, _) => false),
                ];
                return new GdbArch("z80", "org.gnu.gdb.z80.cpu", false, 5, regs);
            }
            case "SM83":
                return new GdbArch(null, "org.beamracer.sm83", false, 9,
                [
                    Of("a", 8, "A"), Of("f", 8, "F"), Of("b", 8, "B"), Of("c", 8, "C"), Of("d", 8, "D"), Of("e", 8, "E"),
                    Of("h", 8, "H"), Of("l", 8, "L"), Of("sp", 16, "SP", "data_ptr"), Of("pc", 16, "PC", "code_ptr"),
                ]);
            case "65816":
                return new GdbArch(null, "org.beamracer.65816", false, 9,
                [
                    Of("a", 16, "A"), Of("x", 16, "X"), Of("y", 16, "Y"), Of("s", 16, "S"), Of("d", 16, "D"),
                    Of("dbr", 8, "DBR"), Of("pbr", 8, "PBR"), Of("p", 8, "P"), Of("e", 8, "E"),
                    new("pc", 32, c => c.Pc, (c, v) => Index(c, "PC") is int i and >= 0 && c.SetRegister(i, v & 0xFFFF), "code_ptr"),
                ]);
            case "SPC700":
                return new GdbArch(null, "org.beamracer.spc700", false, 5,
                    [Of("a", 8, "A"), Of("x", 8, "X"), Of("y", 8, "Y"), Of("sp", 8, "SP"), Of("psw", 8, "PSW"), Of("pc", 16, "PC", "code_ptr")]);
            case "SH-2":
            {
                // GDB's sh register numbering: r0-r15, pc, pr, gbr, vbr, mach, macl, sr (sh-tdep.c's SH-1 / SH-2 set; no standard
                // feature, so GDB takes the architecture's own layout)
                var regs = new List<Reg>();
                for (int i = 0; i < 16; i++) regs.Add(Of("r" + i, 32, "R" + i, i == 15 ? "data_ptr" : "int"));
                regs.Add(Of("pc", 32, "PC", "code_ptr"));
                regs.Add(Of("pr", 32, "PR"));
                regs.Add(Of("gbr", 32, "GBR"));
                regs.Add(Of("vbr", 32, "VBR"));
                regs.Add(Of("mach", 32, "MACH"));
                regs.Add(Of("macl", 32, "MACL"));
                regs.Add(Of("sr", 32, "SR"));
                return new GdbArch("sh2", "org.gnu.gdb.sh.core", true, 16, [.. regs]);
            }
            case "i386":
            {
                // org.gnu.gdb.i386.core: the eight general registers, eip, eflags, the six segment registers, then the x87 state
                // (st0-st7 as 80-bit values and the control words; the FPU's registers are not shown by the debugger, so GDB
                // reads them as zero)
                var regs = new List<Reg>();
                foreach (var r in new[] { "EAX", "ECX", "EDX", "EBX", "ESP", "EBP", "ESI", "EDI" })
                    regs.Add(Of(r.ToLowerInvariant(), 32, r, r is "ESP" or "EBP" ? "data_ptr" : "int32"));
                regs.Add(Of("eip", 32, "EIP", "code_ptr"));
                regs.Add(Of("eflags", 32, "EFLAGS", "int32"));
                foreach (var r in new[] { "CS", "SS", "DS", "ES", "FS", "GS" }) regs.Add(Of(r.ToLowerInvariant(), 32, r, "int32"));
                for (int i = 0; i < 8; i++) regs.Add(new("st" + i, 80, _ => 0, (_, _) => false, "i387_ext"));
                foreach (var f in new[] { "fctrl", "fstat", "ftag", "fiseg", "fioff", "foseg", "fooff", "fop" })
                    regs.Add(new(f, 32, _ => 0, (_, _) => false, "int"));
                return new GdbArch("i386", "org.gnu.gdb.i386.core", false, 8, [.. regs]);
            }
            case "6502" or "65C02" or "HuC6280":
            {
                // the 6502 family (the NES's 6502, the HuC6280 with its MPRs)
                bool huc = cpu.Disassembler.Name == "HuC6280";
                string sp = huc ? "S" : "SP";
                var regs = new List<Reg>
                {
                    Of("a", 8, "A"), Of("x", 8, "X"), Of("y", 8, "Y"), Of("p", 8, "P"),
                    new("sp", 8, c => Index(c, sp) is int i and >= 0 ? c.GetRegister(i) & 0xFF : 0, (c, v) => Index(c, sp) is int i and >= 0 && c.SetRegister(i, v & 0xFF)),
                    Of("pc", 16, "PC", "code_ptr"),
                };
                if (huc) for (int i = 0; i < 8; i++) regs.Add(Of("mpr" + i, 8, "MPR" + i));
                return new GdbArch(null, "org.beamracer.6502", false, 5, [.. regs]);
            }
            default:
            {
                // a processor GDB has no architecture for (the V810, the S1C88, the SM510, the Super FX, the Jaguar's RISCs; the R3000A too, as GDB's MIPS
                // description spans several features and this layout has one): every
                // register the debugger shows, in its order and width, for tools that read the description themselves
                var regs = new List<Reg>();
                int pcIndex = 0;
                for (int i = 0; i < cpu.RegisterNames.Count; i++)
                {
                    string name = cpu.RegisterNames[i];
                    int bits = Math.Max(8, (cpu.RegisterDigits(i) + 1) / 2 * 8);
                    bool pc = string.Equals(name, "PC", StringComparison.OrdinalIgnoreCase); // the R3000A names its registers in lower case
                    if (pc) pcIndex = i;
                    regs.Add(Of(name.ToLowerInvariant(), bits, name, pc ? "code_ptr" : "int"));
                }
                string feature = "org.beamracer." + new string([.. cpu.Disassembler.Name.ToLowerInvariant().Where(char.IsLetterOrDigit)]);
                // the Jaguar's RISCs are big-endian like the bus they share with the 68000; the rest of these are little-endian
                bool big = cpu.Disassembler.Name.StartsWith("Jaguar", StringComparison.Ordinal);
                return new GdbArch(null, feature, big, pcIndex, [.. regs]);
            }
        }
    }
}
