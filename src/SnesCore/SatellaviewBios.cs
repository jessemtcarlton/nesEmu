namespace SnesCore;

/// <summary>
/// BeamRacer's replacement for the BS-X BIOS, written for this project from fullsnes "SNES Cart Satellaview" (the MCC ports,
/// the memory map, the FLASH file header, the SRAM layout and the BIOS function summary); the original BIOS was never read or
/// disassembled. The original shows a town to walk through, receives broadcasts and starts files from the memory pack; this
/// one starts the memory pack's program at once, the way the original's "start file" does: the MCC maps the pack as the
/// header's LoROM or HiROM (copied to PSRAM first when the header asks for that), the BIOS is switched out, and the program
/// starts at its reset vector without further initialisation (fullsnes: "Machine Code programs are started WITHOUT even the
/// most basic initialization"). Not emulated: the satellite broadcast (time-limited data, SoundLink audio and the files a
/// program downloads), the "limited starts" count (never decreased), the town, and programs in the BIOS's token language.
/// Calls a program makes into the BIOS land on RTL (the whole image is filled with it) and the SRAM hook table is filled
/// with RTL too; the "reboot BIOS" entry at 105C3Ch restarts the program.
/// </summary>
public static class SatellaviewBios
{
    const byte TrapBoot = 0x01;

    /// <summary>Where the boot code sits (CPU address in bank 80h / 00h).</summary>
    const int ResetAt = 0x8100;

    /// <summary>The built-in image (32 KiB, mirrored over the BIOS banks).</summary>
    public static readonly byte[] BuiltInImage = Build();

    static byte[] Build()
    {
        var img = new byte[0x8000];
        Array.Fill(img, (byte)0x6B); // RTL
        void Put(int cpuAddr, params byte[] bytes) => bytes.CopyTo(img, cpuAddr - 0x8000);
        Put(ResetAt,
            0x78,             // SEI
            0x18, 0xFB,       // CLC, XCE
            0xE2, 0x30,       // SEP #$30
            0xA9, 0x80,       // LDA #$80
            0x8D, 0x00, 0x21, // STA $2100   forced blank
            0x9C, 0x00, 0x42, // STZ $4200
            0x9C, 0x0C, 0x42, // STZ $420C
            0x42, TrapBoot,   // WDM: map and start the memory pack's program
            0xDB);            // STP         (nothing to start)
        Put(0x8180, 0x40);    // RTI: interrupts while the BIOS itself runs
        Array.Fill(img, (byte)0, 0x7FB0, 0x30);
        "BEAMRACER BS-X BIOS"u8.ToArray().CopyTo(img, 0x7FC0);
        img[0x7FD5] = 0x30;
        void Vec(int at, int target) { img[at - 0x8000] = (byte)target; img[at - 0x7FFF] = (byte)(target >> 8); }
        foreach (int v in (ReadOnlySpan<int>)[0xFFE4, 0xFFE6, 0xFFE8, 0xFFEA, 0xFFEE, 0xFFF4, 0xFFF8, 0xFFFA, 0xFFFE]) Vec(v, 0x8180);
        Vec(0xFFFC, ResetAt);
        return img;
    }

    /// <summary>The SRAM code at 0C3Ch (105C3Ch, "reboot BIOS"): BIOS on in both halves, apply, back to the reset code.</summary>
    static readonly byte[] Reboot =
    [
        0xE2, 0x20,                   // SEP #$20
        0xA9, 0x80,                   // LDA #$80
        0x8F, 0x00, 0x50, 0x07,       // STA $075000
        0x8F, 0x00, 0x50, 0x08,       // STA $085000
        0x8F, 0x00, 0x50, 0x0E,       // STA $0E5000
        0x5C, ResetAt & 0xFF, ResetAt >> 8, 0x80, // JML $808100
    ];

    internal static void Trap(Snes snes, SatellaviewBoard board, byte n)
    {
        if (n != TrapBoot) return;
        int h = SatellaviewBoard.HeaderOffset(board.Flash);
        if (h < 0) return;
        // the hook and function vectors in SRAM (0974h-0C3Bh) return at once; reboot restarts the program
        Array.Fill(board.Sram, (byte)0x6B, 0x0974, 0x0C3C - 0x0974);
        Reboot.CopyTo(board.Sram, 0x0C3C);

        bool hiRom = (board.Flash[h + 0x28] & 1) != 0;
        bool toPsram = (board.Flash[h + 0x29] >> 5 & 3) == 1; // execution area: relocate FLASH to PSRAM
        if (toPsram) board.Flash.AsSpan(0, Math.Min(board.Flash.Length, SatellaviewBoard.PsramSize)).CopyTo(board.Psram);
        int mcc = 1 << SatellaviewBoard.McFlashRead;
        if (hiRom) mcc |= 1 << SatellaviewBoard.McHiRom;
        if (toPsram) mcc |= 1 << SatellaviewBoard.McPsramLow;
        else mcc |= 1 << SatellaviewBoard.McFlash40 | 1 << SatellaviewBoard.McFlash50;
        board.Mcc = board.MccLatch = (ushort)mcc;

        var cpu = snes.Cpu;
        int reset = board.Flash[h + 0x4C] | board.Flash[h + 0x4D] << 8;
        cpu.E = true;
        cpu.P = Cpu65816.FlagM | Cpu65816.FlagX | Cpu65816.FlagI;
        cpu.S = 0x01FF; cpu.D = 0; cpu.DBR = 0; cpu.X &= 0xFF; cpu.Y &= 0xFF; cpu.A &= 0xFF;
        cpu.PBR = 0x80; cpu.PC = (ushort)reset;
    }
}
