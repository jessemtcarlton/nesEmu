namespace NesCore.Inspect.Cpu;

/// <summary>One frame of a guessed call stack: the address of the code, and the call that led there (-1 for the top frame).</summary>
public readonly record struct StackFrameGuess(long Pc, long CallSite, bool Heuristic);

/// <summary>
/// A best-effort call stack for any processor of the debugger. None of these processors keeps frame pointers that a debugger can
/// trust, so the walk reads the stack upward from the stack pointer and keeps each value that looks like a return address: the
/// instruction just before it decodes (with the processor's own disassembler) to a call of exactly that length. The 6502 family
/// pushes the return address minus one; the 68000 and the ARM push 32 bits; the ARM's first return address is also in LR. Frames
/// found this way are marked <see cref="StackFrameGuess.Heuristic"/>: data that happens to look like a return address gives a
/// false frame, and a routine that left the stack unbalanced hides one. Reading changes nothing (it uses <see cref="DebugCpu.Peek"/>).
/// </summary>
public static class StackWalker
{
    /// <summary>The guessed frames of <paramref name="cpu"/>, the current PC first, at most <paramref name="maxFrames"/>.</summary>
    public static List<StackFrameGuess> Walk(DebugCpu cpu, int maxFrames = 32)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        var frames = new List<StackFrameGuess> { new(cpu.Pc, -1, false) };
        var isa = cpu.Disassembler.Name;
        long sp = cpu.StackPointer;
        long mask = cpu.AddressBits >= 63 ? -1 : (1L << cpu.AddressBits) - 1;
        int mode = cpu.DisasmMode;
        switch (isa)
        {
            case "6502" or "65C02" or "HuC6280" or "SPC700":
            {
                // page-1 stack, 8-bit pointer: entries are the bytes above SP up to the top of the page
                long page = sp & ~0xFFL;
                for (long s = (sp & 0xFF) + 1; s + 1 <= 0xFF && frames.Count < maxFrames; s++)
                {
                    long ret = (cpu.Peek(page | s) | cpu.Peek(page | (s + 1)) << 8) + (isa == "SPC700" ? 0 : 1);
                    if (TryCall(cpu, ret, mode, 1, 3, out long site)) { frames.Add(new(ret, site, true)); s++; }
                }
                break;
            }
            case "65816":
            {
                // bank 0 stack: JSR pushes 2 bytes (return - 1), JSL 3 (with the program bank)
                long pbr = cpu.Pc >> 16 & 0xFF;
                for (long s = sp + 1; s + 1 <= (sp | 0xFF) + 0x100 && s < 0x10000 && frames.Count < maxFrames; s++)
                {
                    long lo = cpu.Peek(s) | cpu.Peek(s + 1) << 8;
                    long bank = cpu.Peek(s + 2);
                    long retLong = (bank << 16 | lo) + 1;
                    if (TryCall(cpu, retLong, mode, 4, 4, out long siteL)) { frames.Add(new(retLong, siteL, true)); s += 2; pbr = bank; continue; }
                    long ret = (pbr << 16 | lo) + 1;
                    if (TryCall(cpu, ret, mode, 3, 3, out long site)) { frames.Add(new(ret, site, true)); s++; }
                }
                break;
            }
            case "Z80" or "SM83":
            {
                for (long s = sp; s + 1 <= 0xFFFF && s < sp + 512 && frames.Count < maxFrames; s += 2)
                {
                    long ret = cpu.Peek(s) | cpu.Peek(s + 1) << 8;
                    if (TryCall(cpu, ret, mode, 1, 3, out long site)) frames.Add(new(ret, site, true));
                }
                break;
            }
            case "68000":
            {
                for (long s = sp & ~1L; s + 3 <= mask && s < sp + 1024 && frames.Count < maxFrames; s += 2)
                {
                    long ret = (long)cpu.Peek(s) << 24 | (long)cpu.Peek(s + 1) << 16 | (long)cpu.Peek(s + 2) << 8 | cpu.Peek(s + 3);
                    ret &= mask;
                    if ((ret & 1) == 0 && TryCall(cpu, ret, mode, 2, 6, out long site)) { frames.Add(new(ret, site, true)); s += 2; }
                }
                break;
            }
            case "ARM7TDMI":
            {
                int lrIndex = IndexOf(cpu, "LR");
                if (lrIndex >= 0)
                {
                    long lr = cpu.GetRegister(lrIndex);
                    if (Arm(cpu, lr, out long ret, out long site)) frames.Add(new(ret, site, true));
                }
                for (long s = sp & ~3L; s + 3 <= mask && s < sp + 2048 && frames.Count < maxFrames; s += 4)
                {
                    long v = cpu.Peek(s) | (long)cpu.Peek(s + 1) << 8 | (long)cpu.Peek(s + 2) << 16 | (long)cpu.Peek(s + 3) << 24;
                    if (Arm(cpu, v, out long ret, out long site) && frames[^1].Pc != ret) frames.Add(new(ret, site, true));
                }
                break;
            }
            default: break;
        }
        return frames;
    }

    static int IndexOf(DebugCpu cpu, string name)
    {
        var names = cpu.RegisterNames;
        for (int i = 0; i < names.Count; i++) if (names[i] == name) return i;
        return -1;
    }

    /// <summary>An ARM return address: BL in ARM state (4 bytes before), or the BL pair in Thumb (bit 0 set, 4 bytes before).</summary>
    static bool Arm(DebugCpu cpu, long v, out long ret, out long site)
    {
        bool thumb = (v & 1) != 0;
        ret = v & ~1L;
        site = -1;
        if (!thumb && (ret & 3) != 0) return false;
        int mode = thumb ? DisasmArm7.Thumb : 0;
        return TryCall(cpu, ret, mode, 4, 4, out site);
    }

    /// <summary>True when an instruction of <paramref name="min"/> to <paramref name="max"/> bytes ending at
    /// <paramref name="ret"/> is a call.</summary>
    static bool TryCall(DebugCpu cpu, long ret, int mode, int min, int max, out long site)
    {
        site = -1;
        if (ret <= 0) return false;
        var d = cpu.Disassembler;
        Span<byte> code = stackalloc byte[Math.Min(16, d.MaxLength)];
        long mask = cpu.AddressBits >= 63 ? -1 : (1L << cpu.AddressBits) - 1;
        for (int k = min; k <= max; k++)
        {
            long at = ret - k;
            if (at < 0) break;
            for (int i = 0; i < code.Length; i++) code[i] = cpu.Peek((at + i) & mask);
            var line = d.Decode(code, at, mode);
            if (line.Length == k && (line.Flow & DisasmFlow.Call) != 0) { site = at; return true; }
        }
        return false;
    }
}
