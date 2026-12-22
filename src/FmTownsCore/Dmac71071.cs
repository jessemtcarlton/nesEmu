namespace FmTownsCore;

/// <summary>
/// The NEC uPD71071 DMA controller as the FM Towns wires it at 00A0h-00AFh (FM TOWNS Technical Databook 3.3): four channels
/// (0 floppy, 1 SCSI, 2 printer, 3 CD-ROM) with base and current address / count registers, mode (direction, auto-initialise,
/// byte or word), mask, request and terminal-count status. A transfer of count N moves N + 1 units, like the 8237 family. The
/// devices move data with <see cref="DeviceToMemory"/> / <see cref="MemoryToDevice"/>; the machine supplies physical memory.
/// </summary>
public sealed class Dmac71071
{
    public readonly uint[] BaseAddr = new uint[4], Addr = new uint[4];
    public readonly ushort[] BaseCount = new ushort[4], CurCount = new ushort[4];
    public readonly byte[] ModeReg = new byte[4];
    /// <summary>The selected channel and whether accesses go to the base registers only.</summary>
    public int Selected;
    public bool BaseOnly;
    public byte Mask = 0x0F, Status, Request;
    public byte DeviceCtrlLow, DeviceCtrlHigh;
    /// <summary>The external A31-A24 latch (one for all channels).</summary>
    public byte HighAddr;

    /// <summary>Power-on / initialise command.</summary>
    public void Reset()
    {
        Array.Clear(BaseAddr); Array.Clear(Addr); Array.Clear(BaseCount); Array.Clear(CurCount); Array.Clear(ModeReg);
        Selected = 0; BaseOnly = false;
        Mask = 0x0F; Status = 0; Request = 0;
        DeviceCtrlLow = DeviceCtrlHigh = 0;
    }

    /// <summary>A read of port 00A0h + <paramref name="reg"/>.</summary>
    public byte Read(int reg)
    {
        int c = Selected;
        switch (reg)
        {
            case 0: return 0;
            case 1: return (byte)((BaseOnly ? 0x10 : 0) | (1 << c));
            case 2: return (byte)(BaseOnly ? BaseCount[c] : CurCount[c]);
            case 3: return (byte)((BaseOnly ? BaseCount[c] : CurCount[c]) >> 8);
            case 4: return (byte)(BaseOnly ? BaseAddr[c] : Addr[c]);
            case 5: return (byte)((BaseOnly ? BaseAddr[c] : Addr[c]) >> 8);
            case 6: return (byte)((BaseOnly ? BaseAddr[c] : Addr[c]) >> 16);
            case 7: return HighAddr;
            case 8: return DeviceCtrlLow;
            case 9: return DeviceCtrlHigh;
            case 0xA: return ModeReg[c];
            case 0xB:
            {
                byte s = (byte)(Status | (Request & 0x0F) << 4);
                Status = 0;
                return s;
            }
            case 0xE: return Request;
            case 0xF: return Mask;
            default: return 0;
        }
    }

    /// <summary>A write of port 00A0h + <paramref name="reg"/>.</summary>
    public void Write(int reg, byte v)
    {
        int c = Selected;
        switch (reg)
        {
            case 0:
                if ((v & 1) != 0) Reset();
                break;
            case 1:
                Selected = v & 3;
                BaseOnly = (v & 4) != 0;
                break;
            case 2:
                BaseCount[c] = (ushort)((BaseCount[c] & 0xFF00) | v);
                if (!BaseOnly) CurCount[c] = (ushort)((CurCount[c] & 0xFF00) | v);
                break;
            case 3:
                BaseCount[c] = (ushort)((BaseCount[c] & 0x00FF) | v << 8);
                if (!BaseOnly) CurCount[c] = (ushort)((CurCount[c] & 0x00FF) | v << 8);
                break;
            case 4:
            case 5:
            case 6:
            {
                int shift = (reg - 4) * 8;
                uint m = ~(0xFFu << shift);
                BaseAddr[c] = (BaseAddr[c] & m) | (uint)v << shift;
                if (!BaseOnly) Addr[c] = (Addr[c] & m) | (uint)v << shift;
                break;
            }
            case 7: HighAddr = v; break;
            case 8: DeviceCtrlLow = v; break;
            case 9: DeviceCtrlHigh = v; break;
            case 0xA: ModeReg[c] = v; break;
            case 0xE: Request = (byte)(v & 0x0F); break;
            case 0xF: Mask = (byte)(v & 0x0F); break;
        }
    }

    /// <summary>Channel <paramref name="c"/> will take a device request: unmasked, DMA not disabled, and not past its count.</summary>
    public bool Ready(int c) => (Mask & (1 << c)) == 0 && (DeviceCtrlLow & 4) == 0;

    /// <summary>The transfer unit of a channel: 2 bytes in word mode.</summary>
    public int Unit(int c) => (ModeReg[c] & 1) != 0 ? 2 : 1;

    /// <summary>The physical address of channel <paramref name="c"/>'s next transfer (A31-A24 from the shared latch).</summary>
    public uint Address(int c) => (Addr[c] & 0xFFFFFF) | (uint)HighAddr << 24;

    /// <summary>Advances channel <paramref name="c"/> after one unit; true when it reached terminal count (and stopped or
    /// re-initialised).</summary>
    public bool Step(int c)
    {
        int unit = Unit(c);
        uint a = Addr[c] & 0xFFFFFF;
        a = (ModeReg[c] & 0x20) != 0 ? a - (uint)unit : a + (uint)unit;
        Addr[c] = a & 0xFFFFFF;
        if (CurCount[c]-- != 0) return false;
        Status |= (byte)(1 << c);
        if ((ModeReg[c] & 0x10) != 0)
        {
            Addr[c] = BaseAddr[c];
            CurCount[c] = BaseCount[c];
        }
        else Mask |= (byte)(1 << c);
        return true;
    }

    /// <summary>Moves bytes from a device into memory through channel <paramref name="c"/> (I/O to memory): stops at terminal
    /// count. Returns how many bytes were taken.</summary>
    public int DeviceToMemory(int c, ReadOnlySpan<byte> data, Action<uint, byte> writeMem)
    {
        ArgumentNullException.ThrowIfNull(writeMem);
        int i = 0;
        int unit = Unit(c);
        while (i + unit <= data.Length && Ready(c))
        {
            uint a = Address(c);
            writeMem(a, data[i]);
            if (unit == 2) writeMem(a + 1, data[i + 1]);
            i += unit;
            if (Step(c)) break;
        }
        return i;
    }

    /// <summary>Moves bytes from memory to a device through channel <paramref name="c"/>; returns how many were moved.</summary>
    public int MemoryToDevice(int c, Span<byte> into, Func<uint, byte> readMem)
    {
        ArgumentNullException.ThrowIfNull(readMem);
        int i = 0;
        int unit = Unit(c);
        while (i + unit <= into.Length && Ready(c))
        {
            uint a = Address(c);
            into[i] = readMem(a);
            if (unit == 2) into[i + 1] = readMem(a + 1);
            i += unit;
            if (Step(c)) break;
        }
        return i;
    }
}
