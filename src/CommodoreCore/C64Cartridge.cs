using NesCore;

namespace CommodoreCore;

/// <summary>
/// A C64 cartridge on the expansion port: its ROMs (ROML at 8000h, ROMH at A000h or E000h), the EXROM / GAME lines that
/// tell the PLA how to map them, and the bank switching of the common hardware types, each as its published description
/// (the .crt format's hardware type list and the cartridges' documentation): normal 8K / 16K / Ultimax (0), Simons' BASIC (4),
/// Ocean type 1 (5), Fun Play / Power Play (7), Super Games (8), Epyx FastLoad (10), Westermann (11), C64 Game System / System 3
/// (15), Dinamic (17), Zaxxon / Super Zaxxon (18), Magic Desk / Domark / HES (19), Comal-80 (21) and EasyFlash (32, read-only:
/// its flash cannot be written). Freezer and utility cartridges run as plain ROMs (their freeze buttons are not emulated).
/// </summary>
public sealed class C64Cartridge
{
    /// <summary>The .crt hardware types whose banking and lines are emulated (the list above); others run as plain ROMs.</summary>
    public static bool Emulates(int hardware) => hardware is 0 or 4 or 5 or 7 or 8 or 10 or 11 or 15 or 17 or 18 or 19 or 21 or 32;

    [NonState] public readonly int Hardware;
    [NonState] readonly byte[][] _roml, _romh; // by bank; empty arrays where a bank has no chip
    [NonState] public readonly string Name;
    public int Bank;
    public bool Exrom, Game; // true = the line is pulled low (active)
    public byte Control;
    public readonly byte[] Ram = new byte[256]; // EasyFlash's RAM at DF00h
    [NonState] readonly bool _exrom0, _game0;
    int _capacitor; // Epyx FastLoad: cycles until the ROM switches itself off

    public C64Cartridge(CrtFile crt)
    {
        ArgumentNullException.ThrowIfNull(crt);
        Hardware = crt.Hardware;
        Name = crt.Name;
        int banks = crt.Chips.Max(c => c.Bank) + 1;
        _roml = new byte[banks][];
        _romh = new byte[banks][];
        for (int i = 0; i < banks; i++) { _roml[i] = []; _romh[i] = []; }
        foreach (var c in crt.Chips)
        {
            if (c.Data.Length > 0x2000 && c.Address == 0x8000)
            {
                // a 16 KB chip at 8000h: ROML and ROMH in one
                _roml[c.Bank] = c.Data[..0x2000];
                _romh[c.Bank] = c.Data[0x2000..Math.Min(c.Data.Length, 0x4000)];
            }
            else if (c.Address == 0x8000) _roml[c.Bank] = c.Data;
            else _romh[c.Bank] = c.Data; // A000h, or E000h (Ultimax)
        }
        _exrom0 = crt.ExromActive;
        _game0 = crt.GameActive;
        Reset();
    }

    /// <summary>A cartridge made of raw ROM images (a .bin of 8 or 16 KB at 8000h).</summary>
    public static C64Cartridge FromBin(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        // build a minimal .crt in memory: normal cartridge, 8 KB (EXROM) or 16 KB (EXROM + GAME)
        var ms = new MemoryStream();
        var head = new byte[0x40];
        "C64 CARTRIDGE   "u8.CopyTo(head);
        head[0x13] = 0x40; head[0x14] = 1;
        head[0x18] = 0; head[0x19] = (byte)(data.Length > 0x2000 ? 0 : 1);
        ms.Write(head);
        var chip = new byte[16];
        "CHIP"u8.CopyTo(chip);
        int size = Math.Min(data.Length, 0x4000);
        int len = 16 + size;
        chip[4] = (byte)(len >> 24); chip[5] = (byte)(len >> 16); chip[6] = (byte)(len >> 8); chip[7] = (byte)len;
        chip[12] = 0x80; chip[14] = (byte)(size >> 8); chip[15] = (byte)size;
        ms.Write(chip);
        ms.Write(data, 0, size);
        return new C64Cartridge(new CrtFile(ms.ToArray()));
    }

    /// <summary>The CBM80 signature at a cartridge's bytes 4-8 (the autostart check the KERNAL makes at $8004).</summary>
    static readonly byte[] Cbm80 = [0xC3, 0xC2, 0xCD, 0x38, 0x30];

    /// <summary>The ROM image of a raw .bin cartridge dump, or null when the bytes are not one. 8 KB or 16 KB at 8000h is one; so is the
    /// same with a two-byte load address ($8000, as a .prg would carry) in front, which some dumps keep, when the CBM80 signature
    /// follows it; a 4 KB image with the signature is shown twice in the 8 KB window at 8000h (the chip's missing address line mirrors
    /// it). Any other size is refused: a dump's bank switching is not in its bytes.</summary>
    public static byte[]? RawImage(ReadOnlySpan<byte> data)
    {
        if (data.Length is 0x2000 or 0x4000) return data.ToArray();
        if (data.Length is 0x2002 or 0x4002 && data[0] == 0x00 && data[1] == 0x80 && data.Slice(2 + 4, Cbm80.Length).SequenceEqual(Cbm80))
            return data[2..].ToArray();
        if (data.Length == 0x1000 && data.Slice(4, Cbm80.Length).SequenceEqual(Cbm80))
        {
            var image = new byte[0x2000];
            data.CopyTo(image);
            data.CopyTo(image.AsSpan(0x1000));
            return image;
        }
        return null;
    }

    public bool Ultimax => Game && !Exrom;

    public void Reset()
    {
        Bank = 0;
        Control = 0;
        _capacitor = 512;
        Exrom = _exrom0;
        Game = _game0;
        switch (Hardware)
        {
            case 4: Exrom = true; Game = false; break; // Simons' BASIC starts in 8K mode
            case 8: case 11: case 21: Exrom = true; Game = true; break;
            case 10: Exrom = true; Game = false; break;
            case 18: Exrom = true; Game = true; break;
            case 19: case 15: Exrom = true; Game = false; break;
            case 32: Exrom = false; Game = true; Control = 0; break; // EasyFlash boots in Ultimax mode (its jumper)
        }
    }

    byte[] L => Bank < _roml.Length ? _roml[Bank] : [];
    byte[] H => Bank < _romh.Length ? _romh[Bank] : [];

    /// <summary>Called once per CPU cycle (the Epyx capacitor).</summary>
    public void Tick()
    {
        if (Hardware == 10 && Exrom && --_capacitor <= 0) Exrom = false;
    }

    public byte ReadRomL(int a, byte open)
    {
        if (Hardware == 10) _capacitor = 512;
        if (Hardware == 18) { Bank = (a & 0x1000) != 0 ? 1 : 0; var z = _roml.Length > 0 ? _roml[0] : []; return z.Length == 0 ? open : z[a & (z.Length - 1) & 0x0FFF]; }
        var r = L;
        return r.Length == 0 ? open : r[a & 0x1FFF & (r.Length - 1)];
    }

    public byte ReadRomH(int a, byte open)
    {
        var r = Hardware == 18 ? (Bank < _romh.Length ? _romh[Bank] : []) : H;
        if (Hardware == 5 && r.Length == 0 && Bank >= 16 && Bank < _roml.Length) r = _roml[Bank]; // 512K Ocean: upper banks at A000h
        return r.Length == 0 ? open : r[a & 0x1FFF & (r.Length - 1)];
    }

    public byte ReadIo1(int a, byte open)
    {
        switch (Hardware)
        {
            case 4: Game = false; return open;
            case 10: _capacitor = 512; Exrom = true; return open;
            case 15: Bank = 0; return open;
            case 17: Bank = a & 0x0F; return open;
            case 32: return open;
        }
        return open;
    }

    public void WriteIo1(int a, byte v)
    {
        switch (Hardware)
        {
            case 4: Game = true; break;
            case 5: Bank = v & 0x3F; break;
            case 7:
                if (v == 0x86) { Exrom = false; Game = false; }
                else Bank = ((v >> 3) & 7) | ((v & 1) << 3);
                break;
            case 15: Bank = a & 0x3F; break;
            case 19:
                Bank = v & 0x7F;
                Exrom = (v & 0x80) == 0;
                break;
            case 21: Bank = v & 3; if ((v & 0x40) != 0) { Exrom = false; Game = false; } break;
            case 32:
                if ((a & 2) == 0) Bank = v & 0x3F;
                else
                {
                    Control = v;
                    // bit 2: mode (1 = bits 0 / 1 set the lines, 0 = the boot jumper); bit 0 GAME, bit 1 EXROM (1 = active)
                    Game = (v & 4) != 0 ? (v & 1) != 0 : true;
                    Exrom = (v & 2) != 0;
                }
                break;
        }
    }

    public byte ReadIo2(int a, byte open)
    {
        switch (Hardware)
        {
            case 10: { var r = _roml.Length > 0 ? _roml[0] : []; return r.Length < 0x2000 ? open : r[0x1F00 | (a & 0xFF)]; }
            case 11: Game = false; return open;
            case 32: return Ram[a & 0xFF];
        }
        return open;
    }

    public void WriteIo2(int a, byte v)
    {
        switch (Hardware)
        {
            case 8:
                if ((Control & 8) != 0) break;
                Control = v;
                Bank = v & 3;
                if ((v & 4) != 0) { Exrom = false; Game = false; } else { Exrom = true; Game = true; }
                break;
            case 32: Ram[a & 0xFF] = v; break;
        }
    }
}
