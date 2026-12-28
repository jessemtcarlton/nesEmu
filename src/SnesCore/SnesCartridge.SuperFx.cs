namespace SnesCore;

/// <summary>The Super FX boards' memory map (fullsnes "SNES Cart GSU-n Memory Map", the GSU-1 and GSU-2 maps at the SNES side) and
/// their game RAM's size.</summary>
public sealed partial class SnesCartridge
{
    /// <summary>The game RAM of a Super FX board: the extended header's expansion RAM size (FFBDh, 1 SHL n KB, when FFDAh is 33h);
    /// 32 KB for the games without an extended header (fullsnes: Star Fox's size; Powerslide's and Star Fox 2's are unknown).</summary>
    static int SuperFxRamSize(byte[] rom, int h)
    {
        if (rom[h + 0x1A] == 0x33 && rom[h - 3] is >= 1 and <= 7) return 1024 << rom[h - 3];
        return 0x8000;
    }

    /// <summary>Every cartridge page goes to the chip (<see cref="SnesSuperFx.Read"/> decides who has the bus): the register window
    /// at 3000-3FFF and the first 8 KB of RAM at 6000-7FFF of banks 00-3F, ROM in LoROM fashion at their 8000-FFFF and in HiROM
    /// fashion at 40-5F, the RAM at 70-71; the same from bank 80 up (the GSU-1's mirrors; on the GSU-2 fullsnes lists an optional
    /// CPU-only ROM there that no board has, so the mirror is an assumption). The rest is open bus.</summary>
    void MapSuperFx()
    {
        Chip = SnesChip.SuperFx;
        Array.Clear(_pageKind);
        Array.Clear(_pageBase);
        foreach (int hi in new[] { 0x00, 0x80 })
        {
            SetPages(hi + 0x00, hi + 0x3F, 0x3000, 0x4000, PageChip, (_, a) => a);
            SetPages(hi + 0x00, hi + 0x3F, 0x6000, 0x8000, PageChip, (_, a) => SnesSuperFx.RamRegister + (a - 0x6000));
            SetPages(hi + 0x00, hi + 0x3F, 0x8000, 0x10000, PageChip, (b, a) => SnesSuperFx.RomRegister + (b & 0x3F) * 0x8000 + (a - 0x8000));
            SetPages(hi + 0x40, hi + 0x5F, 0x0000, 0x10000, PageChip, (b, a) => SnesSuperFx.RomRegister + (b & 0x1F) * 0x10000 + a);
            SetPages(hi + 0x70, hi + 0x71, 0x0000, 0x10000, PageChip, (b, a) => SnesSuperFx.RamRegister + (b & 1) * 0x10000 + a);
        }
    }
}
