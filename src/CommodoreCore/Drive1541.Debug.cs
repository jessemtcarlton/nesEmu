namespace CommodoreCore;

public sealed partial class Drive1541
{
    /// <summary>The drive CPU's address space without side effects (the debugger): RAM, the DOS ROM; the VIAs read as 0.</summary>
    public byte Peek(ushort address)
    {
        if (address >= 0x8000) return _rom[address & 0x3FFF];
        int a = address & 0x1FFF;
        return a < 0x1800 ? _ram[a & 0x7FF] : (byte)0;
    }
}
