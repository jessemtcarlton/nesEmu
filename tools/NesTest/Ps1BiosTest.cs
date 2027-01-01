using System.Globalization;
using System.Text;
using Ps1Core;

// ps1bios              BeamRacer's built-in PlayStation BIOS: the committed bytes (src/Ps1Core/Ps1BuiltInBios.Data.cs) are
//                      what src/Ps1Core/Ps1Boot/*.s assemble to, then the function, event, thread, interrupt, boot, file and
//                      memory card checks (Ps1BiosTest.Checks.cs)
// ps1bios build        assembles the sources into Ps1BuiltInBios.Data.cs
// ps1bios probe        --bios file|builtin [--disc path]: the state a boot executable starts in (Ps1BiosTest.Probe.cs)
// ps1bios trace        --bios file|builtin --disc path [--frames n]: the BIOS functions a game calls (Ps1BiosTest.Trace.cs)
// ps1bios discs        [--bios file] [--frames n] [--press n] path|dir...: how far each disc gets on each BIOS (Ps1BiosTest.Discs.cs)
// ps1bios coverage     the A0h / B0h / C0h functions by kind (MIPS, trap, stub, missing), as Markdown for cores/ps1.md
// (the boot of real discs on the built-in BIOS: NesTest ps1test --bios builtin --disc path...)
static partial class Ps1BiosTest
{
    static string RepoRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "NesEmu.slnx"))) return d.FullName;
        throw new DirectoryNotFoundException("run from inside the repository");
    }

    static string BootDir => Path.Combine(RepoRoot(), "src", "Ps1Core", "Ps1Boot");
    static string DataFile => Path.Combine(RepoRoot(), "src", "Ps1Core", "Ps1BuiltInBios.Data.cs");

    const long Kseg0 = 0x80000000, KernelMax = 0xDF80, ShellOrigin = 0x80030000, RomOrigin = 0xBFC00000;

    /// <summary>The kernel labels the C# side uses (C# name, label).</summary>
    static readonly (string Name, string Label)[] Exported =
    [
        ("BootName", "boot_name"), ("FcbTable", "fcb_table"), ("DcbTable", "dcb_table"), ("DeviceNames", "device_names"),
        ("CardFindMode", "card_find_mode"), ("ExcHandler", "exc_handler"), ("BTable", "b_table"), ("CTable", "c_table"),
        ("ChangeClearPad", "change_clear_pad"), ("ConfValues", "conf_values"), ("ExitPtr", "exit_ptr"), ("ClearPad", "clear_pad"),
        ("PadEnable", "pad_enable"), ("EarlyCard", "early_card"), ("ExecHeader", "exec_header"), ("KernelEnd", "KERNEL_END"),
    ];

    /// <summary>The three parts as the sources assemble to, and the kernel's symbols.</summary>
    internal static (byte[] Rom, byte[] Kernel, byte[] Shell, IReadOnlyDictionary<string, long> Symbols) Assemble(bool report)
    {
        var ka = new AsmMips();
        var k = ka.Assemble(Path.Combine(BootDir, "kernel.s"), Kseg0, (int)KernelMax);
        int kernelSize = (int)((ka.HighWater - Kseg0 + 3) & ~3);
        var sa = new AsmMips();
        foreach (var (name, v) in ka.Symbols) if (!name.Contains('@', StringComparison.Ordinal)) sa.Predefine(name, v);
        var s = sa.Assemble(Path.Combine(BootDir, "shell.s"), ShellOrigin, 0x8000);
        int shellSize = (int)((sa.HighWater - ShellOrigin + 3) & ~3);
        var ra = new AsmMips();
        ra.Predefine("KERNEL_SIZE", kernelSize);
        ra.Predefine("SHELL_SIZE", shellSize);
        var r = ra.Assemble(Path.Combine(BootDir, "rom.s"), RomOrigin, Ps1BuiltInBios.KernelOffset);
        int romSize = (int)((ra.HighWater - RomOrigin + 3) & ~3);
        if (report)
            Console.WriteLine($"ps1bios: rom.s {romSize:X}h bytes, kernel.s {kernelSize:X}h of {KernelMax:X}h (up to {Kseg0 + kernelSize:X8}h), shell.s {shellSize:X}h");
        return (r[..romSize], k[..kernelSize], s[..shellSize], ka.Symbols);
    }

    public static int Run(string[] a)
    {
        string mode = a.Length > 1 ? a[1] : "";
        return mode switch
        {
            "build" => Build(),
            "probe" => Probe(a),
            "trace" => Trace(a),
            "coverage" => Coverage(),
            "discs" => Discs(a),
            _ => Checks(a),
        };
    }

    static int Build()
    {
        var parts = Assemble(true);
        File.WriteAllText(DataFile, DataText(parts));
        Console.WriteLine($"wrote {DataFile}");
        return 0;
    }

    /// <summary>The committed bytes are the sources' (the first check).</summary>
    static bool ImageMatches()
    {
        var parts = Assemble(true);
        bool same = File.Exists(DataFile) && File.ReadAllText(DataFile).ReplaceLineEndings("\n") == DataText(parts) // the checkout may have CRLF
            && Ps1BuiltInBios.Rom.SequenceEqual(parts.Rom) && Ps1BuiltInBios.Kernel.SequenceEqual(parts.Kernel)
            && Ps1BuiltInBios.Shell.SequenceEqual(parts.Shell);
        Console.WriteLine($"ps1bios: {(same ? "the committed image is what the sources assemble to" : "FAIL: Ps1BuiltInBios.Data.cs is out of date (run ps1bios build)")}");
        return same;
    }

    static string DataText((byte[] Rom, byte[] Kernel, byte[] Shell, IReadOnlyDictionary<string, long> Symbols) p)
    {
        var sb = new StringBuilder();
        sb.Append("// Generated by `NesTest ps1bios build` from src/Ps1Core/Ps1Boot/*.s; do not edit.\n");
        sb.Append("namespace Ps1Core;\n\n");
        sb.Append("/// <summary>BeamRacer's built-in PlayStation BIOS as its sources assemble to, and the kernel's labels the C# side uses.</summary>\n");
        sb.Append("static class Ps1BuiltInBiosData\n{\n");
        foreach (var (name, label) in Exported)
            sb.Append("    public const uint ").Append(name).Append(" = 0x")
                .Append(((uint)p.Symbols[label]).ToString("X8", CultureInfo.InvariantCulture)).Append(";\n");
        sb.Append('\n');
        Emit(sb, "Rom", p.Rom);
        sb.Append('\n');
        Emit(sb, "Kernel", p.Kernel);
        sb.Append('\n');
        Emit(sb, "Shell", p.Shell);
        sb.Append("}\n");
        return sb.ToString();
    }

    static void Emit(StringBuilder sb, string name, byte[] data)
    {
        sb.Append("    public static readonly byte[] ").Append(name).Append(" =\n    [\n");
        for (int i = 0; i < data.Length; i += 16)
        {
            sb.Append("        ");
            for (int k = i; k < Math.Min(i + 16, data.Length); k++) sb.Append("0x").Append(data[k].ToString("X2", CultureInfo.InvariantCulture)).Append(", ");
            sb.Length--;
            sb.Append('\n');
        }
        sb.Append("    ];\n");
    }

    /// <summary>Each table's entries by kind, from the tables' sources and the assembled kernel: MIPS (the code is the kernel's
    /// own), trap (its first instruction is a reserved hle the C# side answers), returns 0, SystemError, not written (logged,
    /// returns 0), none (a jump to 0, as psx-spx lists it).</summary>
    static int Coverage()
    {
        var (_, kernel, _, sym) = Assemble(false);
        foreach (var (file, label, count) in new[] { ("atable.s", "a_table", 0xC0), ("bctables.s", "b_table", 0x100), ("bctables.s", "c_table", 0x80) })
        {
            var names = TableNames(Path.Combine(BootDir, file), label);
            var kinds = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
            for (int i = 0; i < Math.Min(count, names.Count); i++)
            {
                string n = names[i];
                string kind = n switch
                {
                    "0" => "none (a jump to 0, as in psx-spx)",
                    "ret0" => "returns 0",
                    "unk_a" or "unk_b" or "unk_c" => "not written (logged, returns 0)",
                    "syserr" => "SystemError",
                    _ => IsTrap(kernel, sym[n]) ? "trap (C#)" : "MIPS",
                };
                if (!kinds.TryGetValue(kind, out var list)) kinds[kind] = list = [];
                list.Add(kind is "MIPS" or "trap (C#)" ? $"{i:X2}h {n}" : $"{i:X2}h");
            }
            char t = char.ToUpperInvariant(label[0]);
            Console.WriteLine($"**{t}({0:X2}h..{count - 1:X2}h)**, {count} entries:\n");
            foreach (var (kind, list) in kinds) Console.WriteLine($"- {kind} ({list.Count}): {string.Join(", ", list)}");
            Console.WriteLine();
        }
        return 0;
    }

    static bool IsTrap(byte[] kernel, long address)
    {
        int o = (int)(address - Kseg0);
        if (o < 0 || o + 4 > kernel.Length) return false;
        uint w = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(kernel.AsSpan(o));
        return (w & 0xFC00003F) == 0x01;
    }

    /// <summary>The names in a table's .word lines, from its label to the next .assert.</summary>
    static List<string> TableNames(string file, string label)
    {
        var names = new List<string>();
        bool inside = false;
        foreach (var raw in File.ReadLines(file))
        {
            var line = raw.Split(';')[0].Trim();
            if (line.StartsWith(label + ":", StringComparison.Ordinal)) { inside = true; continue; }
            if (!inside) continue;
            if (line.StartsWith(".assert", StringComparison.Ordinal)) break;
            if (line.StartsWith(".word", StringComparison.Ordinal))
                names.AddRange(line[5..].Split(',').Select(x => x.Trim()).Where(x => x.Length > 0));
            else if (line.StartsWith(".fill", StringComparison.Ordinal))
            {
                var p = line[5..].Split(',').Select(x => x.Trim()).ToArray();
                int n = Convert.ToInt32(p[0], p[0].StartsWith("0x", StringComparison.Ordinal) ? 16 : 10);
                names.AddRange(Enumerable.Repeat(p[1], n));
            }
        }
        return names;
    }
}
