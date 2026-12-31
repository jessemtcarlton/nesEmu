using M68kCore;

namespace MdCore;

// The 68000's code pages (M68k.Code.cs): the 2 KB pages whose instruction fetches the CPU may read straight from an array, since
// the bus would return the same bytes with no wait states and no side effects. Cartridge ROM (through the Super Street Fighter
// II banks), except the pages the save memory's range touches, the 32X's vector page and every ROM page while cheat codes patch
// ROM; work RAM, unless a debug hook traces it. The Sega CD hands its own (MegaCd.Code.cs). Everything else (I/O, the VDP, the
// Z80's area, the 32X's windows) is fetched through the bus as before. A change of any of these conditions calls
// M68k.InvalidateCode: a bank switch (Md.Cart.cs), new cheat codes (Md.Cheats.cs), the RAM trace (Md.cs), and every reset, load
// and state load (M68k.Reset, M68k.Attach).
public sealed partial class Md : IM68kCodePages
{
    byte[]? IM68kCodePages.CodePage(int page, out int offset)
    {
        offset = 0;
        uint a = (uint)page << M68k.CodePageBits;
        uint end = a + (1u << M68k.CodePageBits) - 1;
        if (a >= 0xE00000)
        {
            if (_ramTrace != null) return null;
            offset = (int)(a & 0xFFFF);
            return _ram;
        }
        if (a >= 0x400000) return null;
        if (Mcd != null) return Mcd.MainCodePage(a, out offset);
        if (_cheatPatches != null || (Mars != null && a < 0x100)) return null;
        if (_saveKind != MdSaveKind.None && a <= _saveEnd && end >= (_saveStart & ~1u)) return null;
        int o = RomOffset(a);
        if (o + (1 << M68k.CodePageBits) > _rom.Length) return null; // the words past the ROM's end read 0
        offset = o;
        return _rom;
    }
}
