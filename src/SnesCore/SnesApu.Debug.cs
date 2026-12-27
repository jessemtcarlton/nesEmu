namespace SnesCore;

public sealed partial class SnesApu
{
    /// <summary>The SPC700's view of its address space without side effects (the debugger): RAM, the IPL ROM at FFC0h-FFFFh while
    /// it is mapped, and the RAM behind the I/O registers at F0h-FFh (the registers themselves are not read: their reads clear
    /// timer counters).</summary>
    public byte PeekAram(int a)
    {
        a &= 0xFFFF;
        if (a >= 0xFFC0 && (_control & 0x80) != 0) return BootRom[a - 0xFFC0];
        return Ram[a];
    }
}
