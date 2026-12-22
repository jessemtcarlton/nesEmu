namespace MsxCore;

// What the disk ROM and BeamRacer DOS use of the BIOS: the slot IDs, the console, and the page 0 inter-slot entries of a program
// running under DOS (page 0 is RAM there: the routines run here and return to the caller themselves).
public sealed partial class MsxBios
{
    /// <summary>The slot ID byte of a slot (primary * 4 + secondary): bit 7 set for an expanded slot.</summary>
    internal byte SlotIdOf(int slot) => SlotId(slot);

    /// <summary>The slot table (SLTTBL) after the slots were changed directly.</summary>
    internal void SyncSlots() => SyncSlotTable();

    /// <summary>The DOS entry <paramref name="pc"/> (000Ch, 0014h, 001Ch, 0024h, 0030h) of a program under DOS.</summary>
    internal void DosSlotCall(ushort pc)
    {
        switch (pc)
        {
            case 0x000C: Rdslt(); break;
            case 0x0014: Wrslt(); break;
            case 0x0024: Enaslt(); break;
            case 0x001C: Calslt(); break;
            case 0x0030: Callf(); return;
        }
        // CALSLT and CALLF jump to the routine (it returns to the caller); the others return here
        if (Cpu.PC == pc) Cpu.PC = Pop();
    }

    /// <summary>The disk's screen when it has nothing BeamRacer can start.</summary>
    internal void DiskScreen(string message)
    {
        Initxt();
        Print("BeamRacer MSX" + (Msx2 ? "2" : "") + " BIOS\r\n\r\n" + message + "\r\n");
        Cpu.PC = (ushort)_idle;
        Cpu.Iff1 = Cpu.Iff2 = true;
    }
}
