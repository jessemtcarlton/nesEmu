namespace AtariCore;

/// <summary>
/// BeamRacer's own 5200 firmware: a 2 KB image for F800h-FFFFh with BeamRacer's character set at F800h (games point CHBASE at
/// it) and the entry points games use, whose work is done in C# by <see cref="Atari5200"/> (the traps) or by a few bytes of
/// plain 6502 code. What it does was taken from public documents (the page-zero shadows and page-two vectors as cc65's 5200
/// headers list them; the hardware manual's chapter 13) and from watching the original firmware run as a black box (where games
/// jump into it, which registers it writes, how the stack moves; nothing of its code was read):
/// <list type="bullet">
/// <item>Reset: a cartridge with FFh at BFFDh is started at once through its vector at BFFEh, nothing set up. Any other is
/// started after RAM and the chips are cleared and the vectors set (VIMIRQ FC03h, VVBLKI FCB8h, VVBLKD FCB2h, VDSLST FEA1h,
/// VKEYBD FD02h, VKEYPD FCB2h), with the VBI and DLIs enabled, the keyboard scan on and display list DMA on a blank display
/// list. Page zero is left as the original leaves it after its title screen (SDLSTL 2000h, SDMCTL 22h, PCOLR0 1Dh, COLOR1
/// 0Fh, RTCLOK FFh): games that build their display list at 2000h and only write DLISTL / DLISTH themselves rely on the shadow
/// pointing there. The original shows a title screen first; this one does not.</item>
/// <item>NMI (FCA2h): NMIRES, then JMP (VDSLST) for a DLI, JMP (VVBLKI) for the VBI, nothing pushed.</item>
/// <item>IRQ (FC00h: JMP (VIMIRQ); the dispatcher at FC03h): pushes A; the top buttons' break interrupt goes on through
/// VBRKKY (20Ch) with only A pushed (games' handlers end PLA RTI); for the others X and Y are pushed too, the POKEY interrupt
/// is answered (IRQEN = the other bits, then POKMSK) and the dispatcher jumps through its vector (VKEYBD 208h, VSERIN 210h,
/// VSEROR 212h, VSEROC 214h, VTIMR1 216h, VTIMR2 218h, VTIMR4 21Ah); a BRK goes to VBREAK 20Eh.</item>
/// <item>The default vectors as a table at FE95h (VIMIRQ to VKEYPD, 12 bytes): games that start at once copy it into page
/// two themselves.</item>
/// <item>The system VBI (FCB8h): pushes A, X, Y, counts RTCLOK (02h, then 01h and ATRACT 04h when it wraps), copies the
/// shadows (DLIST from 05h-06h, DMACTL from 07h, COLBK..COLPM0 from 10h..08h, POT7..POT0 into 18h..11h, then POTGO) unless
/// CRITIC (03h) is set, and jumps through VVBLKD. Games that push the registers themselves jump to FCBDh, the work after
/// the pushes.</item>
/// <item>The exit (FCB2h): PLA TAY PLA TAX PLA RTI; games end their handlers by jumping here.</item>
/// <item>The keypad handler (FD02h): the key in A (0-9 for the digits, 0Ah *, 0Bh #, 0Ch Start, 0Dh Pause, 0Eh Reset: the
/// values games' VKEYPD routines compare with; the codes of * and # are unverified), then JMP (VKEYPD).</item>
/// </list>
/// The original firmware (a black box) can be chosen instead.
/// </summary>
public static class Bios5200
{
    public const int Irq = 0xFC00, IrqDispatch = 0xFC03, Nmi = 0xFCA2, Exit = 0xFCB2, SystemVbi = 0xFCB8, SystemVbiPushed = 0xFCBD, Keypad = 0xFD02,
        VectorTable = 0xFE95, Dli = 0xFEA1, ColdStart = 0xFD23;

    static byte[]? _image;

    public static byte[] Image => _image ??= Build();

    static byte[] Build()
    {
        var rom = new byte[0x800];
        Array.Fill(rom, (byte)0xEA);
        AtariFont.Set.CopyTo(rom, 0);
        void Put(int addr, params byte[] code) => code.CopyTo(rom, addr - 0xF800);
        Put(Irq, 0x6C, 0x00, 0x02); // JMP (VIMIRQ)
        // NMI: BIT NMIST / STA NMIRES / BMI dli / JMP (VVBLKI) / dli: JMP (VDSLST)
        Put(Nmi, 0x2C, 0x0F, 0xD4, 0x8D, 0x0F, 0xD4, 0x30, 0x03, 0x6C, 0x02, 0x02, 0x6C, 0x06, 0x02);
        Put(Exit, 0x68, 0xA8, 0x68, 0xAA, 0x68, 0x40); // PLA TAY PLA TAX PLA RTI
        Put(Dli, 0x40); // RTI
        ushort[] vectors = [IrqDispatch, SystemVbi, Exit, Dli, Keypad, Exit];
        for (int i = 0; i < vectors.Length; i++) Put(VectorTable + i * 2, (byte)vectors[i], (byte)(vectors[i] >> 8));
        Put(0xFFFA, Nmi & 0xFF, Nmi >> 8, ColdStart & 0xFF, ColdStart >> 8, Irq & 0xFF, Irq >> 8);
        return rom;
    }
}
