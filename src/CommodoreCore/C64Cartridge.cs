using NesCore;

namespace CommodoreCore;

/// <summary>
/// A C64 cartridge on the expansion port: its ROMs (ROML at 8000h, ROMH at A000h or E000h), the EXROM / GAME lines that
/// tell the PLA how to map them, and the bank switching of the common hardware types, each as its published description
/// (the .crt format's hardware type list and the cartridges' documentation): normal 8K / 16K / Ultimax (0), Simons' BASIC (4),
/// Ocean type 1 (5), Fun Play / Power Play (7), Super Games (8), Epyx FastLoad (10), Westermann (11), C64 Game System / System 3
/// (15), Dinamic (17), Zaxxon / Super Zaxxon (18), Magic Desk / Domark / HES (19), Comal-80 (21) and EasyFlash (32, read-only:
/// its flash cannot be written); and the banking of these utility and freezer boards: Action Replay (1) and Atomic / Nordic
/// Power (9, mapped as the Action Replay: unverified), Final Cartridge III (3), Rex Utility (12), Final Cartridge (13) and Warp
/// Speed (16). The freeze buttons are not emulated; the other types run as plain ROMs.
/// </summary>
public sealed class C64Cartridge
{
    /// <summary>The .crt hardware types whose banking and lines are emulated (the list above); others run as plain ROMs.</summary>
    public static bool Emulates(int hardware) => hardware is 0 or 1 or 3 or 4 or 5 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 15 or 16 or 17 or 18 or 19 or 21 or 32;

    [NonState] public readonly int Hardware;
    [NonState] readonly byte[][] _roml, _romh; // by bank; empty arrays where a bank has no chip
    [NonState] public readonly string Name;
    public int Bank;
    public bool Exrom, Game; // true = the line is pulled low (active)
    public byte Control;
    public readonly byte[] Ram; // EasyFlash's 256 bytes at DF00h; the Action Replay's 8 KB at 8000h
    [NonState] readonly bool _exrom0, _game0;
    int _capacitor; // Epyx FastLoad: cycles until the ROM switches itself off

    public C64Cartridge(CrtFile crt)
    {
        ArgumentNullException.ThrowIfNull(crt);
        Hardware = crt.Hardware;
        Name = crt.Name;
        Ram = new byte[IsActionReplay ? 0x2000 : 256];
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

    /// <summary>The Action Replay's register (DE00h, also the Atomic / Nordic Power's), as the board is publicly described: bit 0
    /// GAME (1 = active), bit 1 EXROM (1 = inactive), bit 2 the cartridge off until reset, bits 3-4 the 8 KB bank, bit 5 its RAM
    /// at 8000h (and at DF00h) in place of the ROM, bit 6 the end of a freeze. I/O 2 shows the last page of the bank (or RAM); the
/// bank's ROM also answers at A000h / E000h when the lines select 16K or Ultimax mode (the board's one ROM window).
    /// (unverified beyond starting the user's cartridges to their own screens)</summary>
    bool IsActionReplay => Hardware is 1 or 9;
    bool ArRam => IsActionReplay && (Control & 0x20) != 0 && !AtomicHigh;
    /// <summary>The Atomic / Nordic Power's own mode (as it is publicly described; unverified): the register's lines bits 10b
    /// with its RAM bit set put the board in 16K mode with the ROM bank at 8000h and its RAM at A000h.</summary>
    bool AtomicHigh => Hardware == 9 && (Control & 0x27) == 0x22;
    bool ArOff => IsActionReplay && (Control & 0x04) != 0;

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
            case 1: case 9: case 12: Exrom = true; Game = false; break; // 8K mode at reset
            case 3: case 13: case 16: Exrom = true; Game = true; break; // 16K mode at reset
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
        if (ArRam) return Ram[a & 0x1FFF];
        if (Hardware == 18) { Bank = (a & 0x1000) != 0 ? 1 : 0; var z = _roml.Length > 0 ? _roml[0] : []; return z.Length == 0 ? open : z[a & (z.Length - 1) & 0x0FFF]; }
        var r = L;
        return r.Length == 0 ? open : r[a & 0x1FFF & (r.Length - 1)];
    }

    public byte ReadRomH(int a, byte open)
    {
        // the Action Replay has one 8 KB ROM window: its bank also shows at A000h (16K mode) and E000h (Ultimax)
        if (AtomicHigh) return Ram[a & 0x1FFF];
        var r = Hardware == 18 ? (Bank < _romh.Length ? _romh[Bank] : []) : IsActionReplay && H.Length == 0 ? L : H;
        if (Hardware == 5 && r.Length == 0 && Bank >= 16 && Bank < _roml.Length) r = _roml[Bank]; // 512K Ocean: upper banks at A000h
        return r.Length == 0 ? open : r[a & 0x1FFF & (r.Length - 1)];
    }

    /// <summary>A write at 8000h-9FFFh while the cartridge maps ROML (the C64's RAM below takes it as well).</summary>
    public void WriteRomL(int a, byte v)
    {
        if (ArRam) Ram[a & 0x1FFF] = v;
    }

    /// <summary>A write at A000h-BFFFh while the cartridge maps ROMH (the Atomic Power's RAM there).</summary>
    public void WriteRomH(int a, byte v)
    {
        if (AtomicHigh) Ram[a & 0x1FFF] = v;
    }

    /// <summary>The last two pages of ROML's bank, which some boards show at I/O 1 / I/O 2.</summary>
    byte RomPage(int page, int a, byte open) { var r = L; return r.Length < 0x2000 ? open : r[page << 8 | (a & 0xFF)]; }

    public byte ReadIo1(int a, byte open)
    {
        switch (Hardware)
        {
            case 3: return RomPage(0x1E, a, open);
            case 13: Exrom = false; Game = false; return RomPage(0x1E, a, open); // the Final Cartridge: I/O 1 switches it off
            case 16: return RomPage(0x1E, a, open);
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
            case 1: case 9:
                if (ArOff) break;
                Control = v;
                Bank = (v >> 3) & 3;
                Game = (v & 1) != 0;
                Exrom = (v & 2) == 0;
                if ((v & 4) != 0) { Exrom = false; Game = false; }
                else if (AtomicHigh) { Exrom = true; Game = true; }
                break;
            case 13: Exrom = false; Game = false; break;
            case 16: Exrom = true; Game = true; break; // Warp Speed: a write to I/O 1 switches it on, to I/O 2 off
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
            case 1: case 9:
                if (ArOff) return open;
                return ArRam ? Ram[0x1F00 | (a & 0xFF)] : RomPage(0x1F, a, open);
            case 3: return RomPage(0x1F, a, open);
            case 12: Exrom = (a & 0xFF) >= 0xC0; return open; // Rex Utility: reading DFC0h-DFFFh switches it on, below that off
            case 13: Exrom = true; Game = true; return RomPage(0x1F, a, open); // I/O 2 switches the Final Cartridge on
            case 16: return RomPage(0x1F, a, open);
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
            case 1: case 9:
                if (ArRam && !ArOff) Ram[0x1F00 | (a & 0xFF)] = v;
                break;
            case 3:
                // the Final Cartridge III's register at DFFFh: bits 0-1 the 16 KB bank, bit 4 EXROM and bit 5 GAME (0 = active),
                // bit 7 hides the register until reset (bit 6, the freeze NMI, is not emulated)
                if ((a & 0xFF) != 0xFF || (Control & 0x80) != 0) break;
                Control = v;
                Bank = v & 3;
                Exrom = (v & 0x10) == 0;
                Game = (v & 0x20) == 0;
                break;
            case 13: Exrom = true; Game = true; break;
            case 16: Exrom = false; Game = false; break;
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
