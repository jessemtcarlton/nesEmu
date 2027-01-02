using System.Buffers.Binary;

namespace N64Core;

/// <summary>
/// The boot without Nintendo's PIF ROM. The PIF's IPL1 and IPL2 are replaced by what they leave behind, from the public
/// descriptions of the boot (n64brew "PIF-NUS", "IPL3"): the cartridge's first 4 KB (header and IPL3) in SP DMEM, the PIF's
/// boot info (the CIC seed) in PIF RAM, the CPU in kernel mode with CU0 / CU1 / FR set and Config 0006E463h, the stack in
/// IMEM, the registers the IPL3 reads (s3 ROM type, s4 TV type, s5 reset type, s6 CIC seed, s7 version), and the PI
/// timings from the header. Then the cartridge's own IPL3 runs from A4000040h, as on the console: it sets up RDRAM, checks the
/// game's checksum with the seed, loads the first megabyte of the game and jumps to it.
/// <para><see cref="BootDirect"/> does the IPL3's work too (a shortcut for test programs and for a game whose IPL3 is not
/// known): it loads the game's first megabyte at its entry point and sets the low RDRAM words the IPL3 leaves.</para>
/// </summary>
public sealed partial class N64
{
    /// <summary>Prepares the cold boot into the cartridge's IPL3 (<paramref name="resetType"/> 1 after the reset button).</summary>
    public void BootIpl3(int resetType = 0)
    {
        var rom = Cart.Rom;
        rom.AsSpan(0, Math.Min(0x1000, rom.Length)).CopyTo(Rsp.Mem);
        uint seed = Cartridge.Seed(Cart.Cic);
        Pif.WriteBootInfo(seed, Vi.TvType == 0);
        SetBootRegisters(seed, resetType);
        // RI: the RDRAM interface as the boot leaves it ready (the IPL3 sees it configured; n64brew "RDRAM Interface")
        RiRegs[0] = 0x0E; RiRegs[1] = 0x40; RiRegs[3] = 0x14; RiRegs[4] = 0x00063634;
        Cpu.Jump(0xA4000040);
        Ipl3Running = true;
    }

    /// <summary>The cartridge's IPL3 is running (from <see cref="BootIpl3"/> until it jumps to the game in RDRAM).</summary>
    public bool Ipl3Running;

    /// <summary>Once the IPL3 has handed over to the game (the CPU in RDRAM above the system area): the IPL3 writes the RDRAM
    /// size it found at 80000318h (n64brew "RDRAM", "Expansion Pak Detection": 400000h, or 800000h with the Expansion Pak).
    /// It finds the modules by their current calibration over the RDRAM register protocol, which the core does not model
    /// (one set of registers answers for all of them), so it finds none and writes 0; the games that read osMemSize then
    /// place their heap or stack at 0 and crash at once (Pilotwings 64, Aerofighters Assault, about 35 games of the
    /// library). The size the IPL3 would have found is written in its place. Goes when the RDRAM modules are modelled.</summary>
    void Ipl3Done()
    {
        uint pc = Cpu.Pc;
        if (pc < 0x80000400 || pc >= 0x80000000 + RdramSize) return;
        Ipl3Running = false;
        var size = Rdram.AsSpan(0x318, 4);
        if (BinaryPrimitives.ReadUInt32BigEndian(size) != 0) return;
        Fence.BeforeWrite(0x318);
        BinaryPrimitives.WriteUInt32BigEndian(size, RdramSize);
        RdramWritten(0x318, 4);
    }

    void SetBootRegisters(uint seed, int resetType)
    {
        var c = Cpu;
        Array.Clear(c.R);
        c.R[19] = 0;                                  // s3: ROM type (0 = cartridge)
        c.R[20] = (ulong)Vi.TvType;                    // s4: TV type (0 PAL, 1 NTSC, 2 MPAL)
        c.R[21] = (ulong)resetType;                    // s5: reset type (0 cold, 1 NMI)
        c.R[22] = seed;                               // s6: the IPL3 seed
        c.R[23] = 0;                                  // s7: version (unverified)
        c.R[29] = 0xFFFFFFFFA4001FF0;                 // sp: in IMEM (n64brew "IPL3": IPL1's value)
        c.Status = 0x34000000;                        // CU0, CU1, FR; boot vectors off
        c.Config = 0x0006E463;
        // the PI's domain 1 timing from the header's first word (IPL2 sets it: n64brew "IPL3")
        uint h = BinaryPrimitives.ReadUInt32BigEndian(Cart.Rom);
        Pi.Dom[0] = h & 0xFF;
        Pi.Dom[1] = (h >> 8) & 0xFF;
        Pi.Dom[2] = (h >> 16) & 0x0F;
        Pi.Dom[3] = (h >> 20) & 0x03;
    }

    /// <summary>Boots past the IPL3: the game's first megabyte at its entry point, the low RDRAM words set, the CPU there.</summary>
    public void BootDirect(int resetType = 0)
    {
        var rom = Cart.Rom;
        rom.AsSpan(0, Math.Min(0x1000, rom.Length)).CopyTo(Rsp.Mem);
        uint seed = Cartridge.Seed(Cart.Cic);
        Pif.WriteBootInfo(seed, Vi.TvType == 0);
        SetBootRegisters(seed, resetType);
        uint entry = Cart.EntryPoint;
        // the CIC 6103 and 6106 IPL3s load and start at an offset from the header's address (n64brew "IPL3"; unverified)
        uint load = Cart.Cic switch
        {
            N64Cic.Cic6103 => entry - 0x100000,
            N64Cic.Cic6106 => entry - 0x200000,
            _ => entry,
        };
        uint dst = load & 0x1FFFFFFF;
        int n = Math.Min(0x100000, Math.Max(0, rom.Length - 0x1000));
        if (dst + n <= RdramSize) rom.AsSpan(0x1000, n).CopyTo(Rdram.AsSpan((int)dst));
        RdramWritten(dst, n);
        // the words the IPL3 leaves for the libraries (osTvType, osRomType, osRomBase, osResetType, osCicId, osVersion, osMemSize)
        uint memSizeAt = Cart.Cic == N64Cic.Cic6105 ? 0x3F0u : 0x318u;
        BinaryPrimitives.WriteUInt32BigEndian(Rdram.AsSpan(0x300), (uint)Vi.TvType);
        BinaryPrimitives.WriteUInt32BigEndian(Rdram.AsSpan(0x304), 0);
        BinaryPrimitives.WriteUInt32BigEndian(Rdram.AsSpan(0x308), 0xB0000000);
        BinaryPrimitives.WriteUInt32BigEndian(Rdram.AsSpan(0x30C), (uint)resetType);
        BinaryPrimitives.WriteUInt32BigEndian(Rdram.AsSpan(0x310), seed);
        BinaryPrimitives.WriteUInt32BigEndian(Rdram.AsSpan(0x314), 0);
        BinaryPrimitives.WriteUInt32BigEndian(Rdram.AsSpan((int)memSizeAt), RdramSize);
        RdramWritten(0x300, 0x100);
        Cpu.R[29] = 0xFFFFFFFFA4001FF0;
        Cpu.Jump(load);
    }
}
