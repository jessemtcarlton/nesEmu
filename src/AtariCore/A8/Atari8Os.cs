namespace AtariCore;

/// <summary>
/// BeamRacer's OS ROM for the 400/800/XL/XE (16 KB, C000h-FFFFh), written from the documented interface only: the OS vectors at
/// E450h-E47Fh (DISKIV, DSKINV, CIOV, SIOV, SETVBV, SYSVBV, XITVBV, SIOINV, SENDEV, INTINV, CIOINV, BLKBDV, WARMSV, COLDSV),
/// the device handler tables at E400h (E:, S:, K:, P:, C:: open, close, get, put, status, special minus one, then JMP init), the
/// RAM variables and vectors of pages 0-3 (the OS manual's and De Re Atari's equates), the character set at E000h (CHBAS E0h)
/// and the 6502 vectors. The routines behind the entry points are C# (<see cref="Atari8"/>'s OS partial): each entry is one
/// byte of ROM the machine takes as a trap when the CPU reaches it. Only the NMI handler, the IRQ entry, the VBI exit and the
/// wait loop are 6502 code (their timing is the machine's).
/// <para>The image has no code of Atari's: the font is BeamRacer's own (<see cref="AtariFont"/>).</para>
/// </summary>
public static class Atari8Os
{
    // handler tables
    public const int EditorTable = 0xE400, ScreenTable = 0xE410, KeyboardTable = 0xE420, PrinterTable = 0xE430, CassetteTable = 0xE440;
    // trap entry points: one per handler routine (open, close, get, put, status, special, init) per device
    public const int EditorBase = 0xE480, ScreenBase = 0xE488, KeyboardBase = 0xE490, PrinterBase = 0xE498, CassetteBase = 0xE4A0;
    public const int Cio = 0xE4B0, Sio = 0xE4B1, SetVbv = 0xE4B2, SysVbv = 0xE4B3, DskInv = 0xE4B4, Warm = 0xE4B5, Cold = 0xE4B6,
        IrqDispatch = 0xE4B7, KeyIrq = 0xE4B8, BreakIrq = 0xE4B9, CioResume = 0xE4BA, BootResume = 0xE4BB, Nop = 0xE4BC,
        SysVbvPushed = 0xE4BD, ReturnOk = 0xE4BE, NotOpen = 0xE4BF;
    public const int XitVbv = 0xE4D0, WaitLoop = 0xE4E0, Nmi = 0xE500, Irq = 0xE520, MemoPad = 0xE530;
    /// <summary>Handler routine order in a table: open, close, get, put, status, special, then the init entry.</summary>
    public const int Open = 0, Close = 1, Get = 2, Put = 3, Status = 4, Special = 5, Init = 6;

    static byte[]? _image;
    public static byte[] Image => _image ??= Build();

    static byte[] Build()
    {
        var rom = new byte[0x4000];
        Array.Fill(rom, (byte)0x60); // RTS everywhere a stray jump lands
        void Put(int a, params byte[] b) => b.CopyTo(rom, a - 0xC000);
        void Word(int a, int v) => Put(a, (byte)v, (byte)(v >> 8));
        AtariFont.Set.CopyTo(rom, 0xE000 - 0xC000);
        // handler tables: six routine addresses minus one, then JMP init
        foreach (var (table, b) in new[] { (EditorTable, EditorBase), (ScreenTable, ScreenBase), (KeyboardTable, KeyboardBase), (PrinterTable, PrinterBase), (CassetteTable, CassetteBase) })
        {
            for (int i = 0; i < 6; i++) Word(table + i * 2, b + i - 1);
            Put(table + 12, 0x4C, (byte)(b + Init), (byte)((b + Init) >> 8));
        }
        // the OS vectors (JMP each)
        int[] vectors = [DskInv, DskInv, Cio, Sio, SetVbv, SysVbv, XitVbv, Nop, Nop, Nop, Nop, MemoPad, Warm, Cold];
        for (int i = 0; i < vectors.Length; i++) Put(0xE450 + i * 3, 0x4C, (byte)vectors[i], (byte)(vectors[i] >> 8));
        // XITVBV: PLA TAY PLA TAX PLA RTI
        Put(XitVbv, 0x68, 0xA8, 0x68, 0xAA, 0x68, 0x40);
        Put(0xE4C8, 0x68, 0x40); // PLA RTI (the IRQ handlers' end), RTI
        Put(WaitLoop, 0x4C, WaitLoop & 0xFF, WaitLoop >> 8);
        // NMI: BIT NMIST / BPL vbi / JMP (VDSLST) / vbi: CLD PHA TXA PHA TYA PHA STA NMIRES JMP (VVBLKI)
        Put(Nmi, 0x2C, 0x0F, 0xD4, 0x10, 0x03, 0x6C, 0x00, 0x02, 0xD8, 0x48, 0x8A, 0x48, 0x98, 0x48, 0x8D, 0x0F, 0xD4, 0x6C, 0x22, 0x02);
        // IRQ: JMP (VIMIRQ)
        Put(Irq, 0x6C, 0x16, 0x02);
        // the memo pad: GET RECORD on IOCB 0 (E:) into LBUFF, forever
        Put(MemoPad,
            0xA2, 0x00, 0xA9, 0x05, 0x9D, 0x42, 0x03, 0xA9, 0x80, 0x9D, 0x44, 0x03, 0xA9, 0x05, 0x9D, 0x45, 0x03,
            0xA9, 0x78, 0x9D, 0x48, 0x03, 0xA9, 0x00, 0x9D, 0x49, 0x03, 0x20, 0x56, 0xE4, 0x4C, MemoPad & 0xFF, MemoPad >> 8);
        Word(0xFFFA, Nmi);
        Word(0xFFFC, Cold);
        Word(0xFFFE, Irq);
        return rom;
    }
}
