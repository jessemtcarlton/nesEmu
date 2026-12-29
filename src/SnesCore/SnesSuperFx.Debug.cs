using NesCore;
using NesCore.Inspect.Cpu;

namespace SnesCore;

// The processor debugger's view of the Super FX (NesCore.Inspect.Cpu): its registers, the program as the chip fetches it (from the
// code cache where the cache holds it) and the hook it calls before each instruction. Reading these changes nothing.
public sealed partial class SnesSuperFx
{
    /// <summary>The debugger's hook; null when no debugger is open.</summary>
    [NonState] internal CpuDebugHook? Debug;

    /// <summary>A prefix (ALT1-3, TO, FROM, WITH) is waiting for the opcode it applies to: the debugger counts the prefixes and the
    /// opcode as one instruction (<see cref="DisasmSuperFx"/>). A TO R0 or FROM R0 prefix leaves no trace, so the opcode after
    /// one is seen as an instruction of its own.</summary>
    bool PrefixPending => (_sfr & (FlagAlt1 | FlagAlt2 | FlagB)) != 0 || _sreg != 0 || _dreg != 0;

    static readonly string[] DebugRegisterNames =
        ["R0", "R1", "R2", "R3", "R4", "R5", "R6", "R7", "R8", "R9", "R10", "R11", "R12", "R13", "R14", "R15",
         "SFR", "PBR", "ROMBR", "RAMBR", "CBR", "SCBR", "SCMR", "COLR", "POR", "CFGR", "CLSR"];

    /// <summary>The chip as the debugger sees it. R10 is taken as the stack pointer (the convention of the chip's software, which
    /// has no stack of its own), calls are LINK with the return address in R11, and the byte after a jump runs before it lands.</summary>
    internal DebugCpu DebugCpu() => new DebugCpuOf("Super FX", DisasmSuperFx.Instance, 24, DebugRegisterNames,
        i => i switch
        {
            < 16 => _r[i], 16 => _sfr, 17 => _pbr, 18 => _romb, 19 => _ramb, 20 => _cbr, 21 => _scbr, 22 => _scmr, 23 => _colr,
            24 => _por, 25 => _cfgr, _ => _clsr,
        },
        () => (long)_pbr << 16 | _r[15], () => _r[10], () => _clock, PeekProgram, h => Debug = h,
        flags: () => DebugCpuOf.Flags(_sfr >> 1 & 0x3F, "rgoscz"),
        digits: [4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 2, 2, 1, 4, 2, 2, 2, 2, 2, 2],
        // the general registers only: R15 moves the program (the next opcode byte is fetched from it), R14 would not reload the
        // ROM buffer
        setRegister: (i, v) =>
        {
            if (i >= 14) return false;
            _r[i] = (ushort)v;
            return true;
        },
        linkRegister: true, delaySlots: 1,
        returnAddress: (pc, line) => line.Target >= 0 ? line.Target : pc + line.Length);

    /// <summary>A byte of the program as the chip would fetch it at <paramref name="address"/> (bank &lt;&lt; 16 | address): from the
    /// code cache when the address is in the 512 bytes at CBR and that line is loaded, else from ROM or RAM.</summary>
    public byte PeekProgram(long address)
    {
        ushort a = (ushort)address;
        byte bank = (byte)(address >> 16);
        if (bank == _pbr && (ushort)(a - _cbr) < 0x200 && _cacheValid[(a >> 4) & 31]) return _cache[a & 0x1FF];
        return CodeMemory(bank, a);
    }

    /// <summary>The ROM offset of a program address (banks 00-5Fh), or -1 (RAM, nothing).</summary>
    internal long RomOffsetOf(long address)
    {
        var rom = _rom;
        int bank = (int)(address >> 16 & 0xFF);
        if (rom is null || rom.Length == 0 || bank >= 0x60) return -1;
        ushort addr = (ushort)address;
        long linear = bank < 0x40 ? bank * 0x8000L + (addr & 0x7FFF) : (bank - 0x40) * 0x10000L + addr;
        return linear % rom.Length;
    }
}
