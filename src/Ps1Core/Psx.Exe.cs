using System.Buffers.Binary;

namespace Ps1Core;

public sealed partial class Psx
{
    /// <summary>
    /// Starts a PS-X EXE (psx-spx "CDROM File Playstation EXE and SYSTEM.CNF"): its code at its load address, the CPU at its
    /// entry with GP and, when the header gives one, SP and FP; R4 = 1, R5 = 0 as the BIOS passes them. Used in place of the
    /// shell (fast boot, test programs), once the BIOS has set up its kernel. Returns false for a file that is not one or does
    /// not fit in RAM.
    /// </summary>
    public bool StartExe(ReadOnlySpan<byte> exe)
    {
        if (exe.Length < 0x800 || !exe[..8].SequenceEqual("PS-X EXE"u8)) return false;
        uint pc = BinaryPrimitives.ReadUInt32LittleEndian(exe[0x10..]);
        uint gp = BinaryPrimitives.ReadUInt32LittleEndian(exe[0x14..]);
        uint dest = BinaryPrimitives.ReadUInt32LittleEndian(exe[0x18..]);
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(exe[0x1C..]);
        uint bss = BinaryPrimitives.ReadUInt32LittleEndian(exe[0x28..]);
        uint bssSize = BinaryPrimitives.ReadUInt32LittleEndian(exe[0x2C..]);
        uint spBase = BinaryPrimitives.ReadUInt32LittleEndian(exe[0x30..]);
        uint spOff = BinaryPrimitives.ReadUInt32LittleEndian(exe[0x34..]);
        uint ram = R3000A.Physical(dest) & 0x1FFFFFFF;
        size = (uint)Math.Min(size, exe.Length - 0x800);
        if (ram >= RamSize || ram + size > RamSize) return false;
        exe.Slice(0x800, (int)size).CopyTo(Ram.AsSpan((int)ram));
        if (bssSize != 0)
        {
            uint b = R3000A.Physical(bss);
            if (b < RamSize && b + bssSize <= RamSize) Array.Clear(Ram, (int)b, (int)bssSize);
        }
        Cpu.InvalidateDecode();
        Cpu.R[28] = gp;
        if (spBase != 0) Cpu.R[29] = Cpu.R[30] = spBase + spOff;
        Cpu.R[4] = 1;
        Cpu.R[5] = 0;
        Cpu.Jump(pc);
        return true;
    }
}
