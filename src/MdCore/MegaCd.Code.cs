using M68kCore;

namespace MdCore;

// The code pages of the Sega CD's two 68000s (M68k.Code.cs): the pages whose instruction fetches the CPU may read straight from
// an array. The sub CPU: its 512 KB of program RAM (Word RAM and the registers go through the bus). The main CPU: the boot ROM
// except its first page (the H-interrupt vector at 72h is a register), and 2M Word RAM while the main CPU owns it; not the
// program RAM window (a read there first runs the sub CPU up to now), nor anything while the area trace is set. Word RAM's
// owner and mode changes call WordRamMapChanged; the boot ROM changing calls the main CPU's InvalidateCode (UseBios); every
// reset and state load forgets the pages (M68k.Reset, M68k.Attach).
public sealed partial class MegaCd
{
    byte[]? IM68kCodePages.CodePage(int page, out int offset)
    {
        uint a = (uint)page << M68k.CodePageBits;
        offset = (int)a;
        return a < 0x80000 ? _prg : null;
    }

    /// <summary>The main CPU's code page at <paramref name="a"/> (below 400000h), for <see cref="Md"/>'s.</summary>
    internal byte[]? MainCodePage(uint a, out int offset)
    {
        offset = 0;
        if (_mainAreaTrace != null) return null;
        if (a < 0x20000)
        {
            if (a == 0) return null;
            offset = (int)a;
            return _bios.Main;
        }
        if (a >= 0x200000 && a < 0x240000 && !_mode1M && _ret)
        {
            offset = (int)(a & 0x3FFFF);
            return _wram;
        }
        return null;
    }

    /// <summary>Word RAM changed owner or mode: the main CPU's code pages there are asked for again.</summary>
    void WordRamMapChanged() => _md.Cpu.InvalidateCode(0x200000, 0x23FFFF);
}
