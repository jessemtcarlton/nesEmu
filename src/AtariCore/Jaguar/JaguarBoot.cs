namespace AtariCore;

/// <summary>
/// The built-in boot, used without the console's boot ROM or for files it would refuse: it leaves the machine as the boot ROM
/// leaves it when it starts a cartridge (the memory configuration, the video time base for the region, an object list that
/// stops at once, the 68000 in supervisor mode; values learnt by running the boot ROM black-box,
/// docs/cleanroom/JAGUAR.md) and starts the program at its entry address.
/// </summary>
public static class JaguarBoot
{
    /// <summary>The boot ROM's place when there is none: the space reads FFFFh.</summary>
    public static readonly byte[] Placeholder = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

    /// <summary>Where the boot ROM leaves the object list when it starts the cartridge (a stop object).</summary>
    public const uint StopObject = 0x1000;
    /// <summary>The 68000's stack when the cartridge starts.</summary>
    public const uint Stack = 0x4000;

    // the time base the boot ROM leaves: (register offset, NTSC value, PAL value), observed black-box
    static readonly (uint Reg, ushort Ntsc, ushort Pal)[] Video =
    [
        (0x2E, 0x34C, 0x352), // HP
        (0x30, 0x6B1, 0x6AF), // HBB
        (0x32, 0x07D, 0x09E), // HBE
        (0x34, 0x6CD, 0x6D5), // HS
        (0x36, 0x28B, 0x259), // HVS
        (0x54, 0x30E, 0x30E), // HEQ
        (0x38, 0x0CB, 0x0CB), // HDB1
        (0x3A, 0x0CB, 0x0CB), // HDB2
        (0x3C, 0x681, 0x681), // HDE
        (0x3E, 0x20B, 0x26F), // VP
        (0x40, 0x1F4, 0x258), // VBB
        (0x42, 0x018, 0x022), // VBE
        (0x44, 0x205, 0x26A), // VS
        (0x46, 0x026, 0x026), // VDB
        (0x48, 0x206, 0x206), // VDE
        (0x4A, 0x1FF, 0x265), // VEB
        (0x4C, 0x006, 0x006), // VEE
        (0x4E, 0x207, 0x207), // VI
        (0x2A, 0, 0), (0x2C, 0, 0), (0x58, 0, 0), // BORD1, BORD2, BG
    ];

    public static void Start(Jaguar j, uint entry, JaguarCart.Program? program)
    {
        var tom = j.Tom;
        tom.Write16(0xF00000, 0x1865); // MEMCON1 as the boot ROM leaves it (ROM at E00000h, the cartridge 32 bits wide)
        tom.Write16(0xF00002, 0x35CC); // MEMCON2
        foreach (var (reg, ntsc, pal) in Video) tom.Write16(0xF00000 + reg, j.Pal ? pal : ntsc);
        j.Jerry.Write16(0xF10012, (ushort)(j.Pal ? 0xE2 : 0xB5)); // the clock control registers it writes
        j.Jerry.Write16(0xF10014, 4);
        j.Jerry.Write16(0xF14000, 0x8107); // JOYSTICK: outputs and audio on
        // the object list: one stop object
        j.Write32(StopObject, 0);
        j.Write32(StopObject + 4, 4);
        tom.Write16(0xF00020, unchecked((ushort)StopObject));
        tom.Write16(0xF00022, (ushort)(StopObject >> 16));
        tom.Write16(0xF00028, 0x06C1); // VMODE: video on, CRY, background on, PWIDTH 4
        if (program is not null)
        {
            program.Data.CopyTo(j.Dram.AsSpan((int)program.Address));
            entry = program.Entry;
        }
        // the 68000: supervisor mode, interrupt mask 0 (SR 2000h, as the boot ROM leaves it)
        var cpu = j.Cpu;
        cpu.SetSR(0x2000);
        cpu.A[7] = Stack;
        cpu.PC = entry;
        cpu.Halted = cpu.Stopped = false;
        cpu.Refill();
    }
}
