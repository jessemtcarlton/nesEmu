using NesCore;

namespace MsxCore;

// Cartridges whose bank registers the detector cannot see: the program computes the register's address, or its code stores to
// another board's addresses, so the store count picks the wrong board and the first telling write is a stray one. Their boards
// were found black-box: each game run on every board (NesTest msxshot --mapper), the one it plays on kept (docs/cleanroom/MSX.md).
public sealed partial class MsxCartridge
{
    static readonly (uint Crc, MsxMapper Board)[] KnownBoards =
    [
        (0xC29EDD84, MsxMapper.Ascii16), // Aleste (Japan)
        (0x17F9EE7F, MsxMapper.Ascii16), // Dragon Slayer Jr. - Romancia (Japan)
        (0x1BDFAEEB, MsxMapper.Ascii16), // Fantasy Zone II - The Tears of Opa-Opa (Japan)
        (0xB1B24DA1, MsxMapper.Ascii16), // Penguin-kun Wars 2 (Japan)
        (0x4A3ABB65, MsxMapper.Ascii16), // Strategic Mars (Japan)
        (0x9F152E9B, MsxMapper.Ascii8), // Fleet Commander II - Koukon no Kaiiki (Japan)
        (0x3B5B3FD8, MsxMapper.Ascii8), // Aoki Ookami to Shiroki Mejika - Genghis Khan (Japan): battery RAM by its title
        (0xD83966D0, MsxMapper.Ascii16), // Craze (Japan)
        (0xFEA70207, MsxMapper.Ascii16), // Vaxol - Heavy Armed Storm Vehicle (Japan)
        (0x5DC45624, MsxMapper.Ascii8), // Super Laydock - Mission Striker (Japan)
        (0x8CF0E6C0, MsxMapper.Ascii8), // Bomber King (Japan)
        (0xB9B69A43, MsxMapper.Konami), // Tumego 120 (Japan)
        (0xA0481321, MsxMapper.Ascii16), // King Knight (Japan)
        (0x99EF860E, MsxMapper.Ascii16), // Gall Force - Defense of Chaos (Japan)
        (0x96B7FACA, MsxMapper.HarryFox), // Harryfox MSX Special (Japan)
        (0xC7FE3EE1, MsxMapper.HarryFox), // Harryfox Yki No Maoh (Japan)
    ];

    /// <summary>The board of a cartridge in <see cref="KnownBoards"/> (by the ROM's CRC-32), or null.</summary>
    static MsxMapper? KnownBoard(byte[] rom)
    {
        uint crc = Cartridge.Crc32Of(rom);
        foreach (var (c, board) in KnownBoards) if (c == crc) return board;
        return null;
    }
}
