namespace AtariCore;

/// <summary>
/// BeamRacer's own start-up for the Lynx, in place of Atari's boot ROM (docs/cleanroom/ATARI.md, "Lynx boot"). On the console the
/// boot ROM clears RAM, decrypts the loader at the start of the cartridge and runs it; the loader reads the cartridge's directory
/// entry for the game's first file, copies the file into RAM and jumps to it. This does the same without decrypting anything:
/// it reads the directory entry itself and loads the file.
/// <para>The cartridge layout, as observed (the boot ROM run as a black box on the whole set, watching the bus): the encrypted
/// loader takes 1 + 51 × (256 − first byte) bytes; the directory entry of the first file sits 256 bytes after it. An entry is 8
/// bytes: page, offset in the page (2), flags, load address (2), length (2). The file is read from the cartridge as the loader
/// reads it (page by page, the counter running through each page) to the load address, and the CPU starts there.</para>
/// </summary>
public static class LynxBoot
{
    /// <summary>The directory entry at <paramref name="entry"/>: the file's place in the cartridge, its load address and
    /// length, or null when it makes no sense.</summary>
    public static (int Source, int Dest, int Length)? Entry(LynxCart cart, int entry)
    {
        var rom = cart.Rom;
        if (entry < 0 || entry + 8 > rom.Length) return null;
        int page = rom[entry], offset = rom[entry + 1] | rom[entry + 2] << 8;
        int dest = rom[entry + 4] | rom[entry + 5] << 8, length = rom[entry + 6] | rom[entry + 7] << 8;
        int source = page * cart.PageSize + offset;
        if (offset >= cart.PageSize || dest < 0x0200 || length == 0 || dest + length > 0xFC00 || source + length > rom.Length) return null;
        return (source, dest, length);
    }

    /// <summary>The directory's first entry: 256 bytes after the encrypted loader (whose first byte gives its block count).</summary>
    public static int DirectoryStart(LynxCart cart)
    {
        var rom = cart.Rom;
        int blocks = 256 - rom[0];
        return rom.Length < 0x200 || blocks <= 0 ? -1 : 1 + 51 * blocks + 256;
    }

    /// <summary>The files the loader loads and the one it starts: the first entry (the title picture) and the second (the
    /// program), started at the second's load address; when there is no sensible second entry, the first file, started there.</summary>
    public static ((int Source, int Dest, int Length)[] Files, int Start)? Plan(LynxCart cart)
    {
        int dir = DirectoryStart(cart);
        if (Entry(cart, dir) is not { } first) return null;
        if (Entry(cart, dir + 8) is not { } second) return ([first], first.Dest);
        return ([first, second], second.Dest);
    }

    public static void Run(Lynx l)
    {
        // the display and line timers as the boot ROM leaves them: 159 µs lines, 105 lines a frame (59.9 Hz)
        var m = l.Mikey;
        m.TBackup[0] = 158; m.TCount[0] = 158; m.TCtlA[0] = 0x18;
        m.TBackup[2] = 104; m.TCount[2] = 104; m.TCtlA[2] = 0x1F;
        m.DispCtl = 0x09;
        l.MapCtl = 0;
        l.Cpu.S = 0xFF;
        l.Cpu.P = Mos6502Core.Mos6502.FlagU | Mos6502Core.Mos6502.FlagI;
        Array.Clear(l.Ram, 0x0200, 0xFC00 - 0x0200);
        var plan = Plan(l.Cart);
        if (plan is not { } p)
        {
            // nothing to load: a CPU that spins (BRA *) at 0200h, so the console shows a blank screen rather than crashing
            l.Ram[0x0200] = 0x80; l.Ram[0x0201] = 0xFE;
            l.Cpu.Jump(0x0200);
            return;
        }
        foreach (var f in p.Files) Array.Copy(l.Cart.Rom, f.Source, l.Ram, f.Dest, f.Length);
        // the cartridge port's pins as the loader leaves them (IODIR / IODAT 1Ah)
        m.IoDir = 0x1A;
        m.IoDat = 0x1A;
        // the cartridge's page and counter where the loader leaves them: just past the last file
        var last = p.Files[^1];
        int end = last.Source + last.Length;
        l.Cart.Page = end / l.Cart.PageSize & 0xFF;
        l.Cart.Offset = end % l.Cart.PageSize;
        l.Cpu.Jump((ushort)p.Start);
    }
}
