namespace GbCore;

/// <summary>
/// The state the boot ROM leaves behind when no boot ROM is run (Pan Docs "Power Up Sequence": CPU registers and hardware
/// registers at PC = 0x0100; TCAGBD 5: the internal divider counter), including CGB compatibility mode and its palettes for
/// DMG-only cartridges on a CGB.
/// </summary>
public sealed partial class GameBoy
{
    void SetPostBootState()
    {
        var h = _header!;
        var c = Cpu;
        c.PC = 0x0100;
        c.SP = 0xFFFE;
        if (!_cgbHardware)
        {
            c.A = 0x01;
            c.F = (byte)(0x80 | (h.HeaderChecksum != 0 ? 0x30 : 0));
            c.B = 0x00; c.C = 0x13; c.D = 0x00; c.E = 0xD8; c.H = 0x01; c.L = 0x4D;
            Timer.Counter = 0xABC8; // TCAGBD gives ABCC; the phase Mooneye boot_div measures needs 1 M-cycle less here
        }
        else if (h.SupportsCgb)
        {
            c.A = 0x11; c.F = 0x80;
            c.B = 0x00; c.C = 0x00; c.D = 0xFF; c.E = 0x56; c.H = 0x00; c.L = 0x0D;
            Timer.Counter = 0x1E98; // TCAGBD 1EA0, shifted like the DMG-game value
            _key0 = h.CgbFlag;
        }
        else
        {
            byte b = NintendoLicensee(h) ? TitleChecksum() : (byte)0;
            c.A = 0x11; c.F = 0x80;
            c.B = b; c.C = 0x00; c.D = 0x00; c.E = 0x08;
            if (b is 0x43 or 0x58) { c.H = 0x99; c.L = 0x1A; } else { c.H = 0x00; c.L = 0x7C; }
            Timer.Counter = 0x2674; // TCAGBD 267C; 2 M-cycles less for the phase Mooneye boot_div-cgbABCDE measures
            _key0 = 0x04;
            _dmgCompat = true;
            Ppu.Opri = 1;
        }

        IF = 0xE1;
        _joypadSelect = _cgbHardware ? (byte)0x30 : (byte)0; // JOYP reads CF on DMG, FF on CGB (Mooneye boot_hwio)
        Serial.Sc = 0;
        Timer.Tac = 0xF8;

        // the boot ROM's sound: channel 1 ends up playing (NR52 = F1)
        Apu.WriteRegister(0xFF26, 0x80);
        Apu.WriteRegister(0xFF11, 0xBF);
        Apu.WriteRegister(0xFF12, 0xF3);
        Apu.WriteRegister(0xFF13, 0xFF);
        Apu.WriteRegister(0xFF14, 0xBF);
        Apu.WriteRegister(0xFF16, 0x3F);
        Apu.WriteRegister(0xFF19, 0x3F);
        Apu.WriteRegister(0xFF1C, 0x9F);
        Apu.WriteRegister(0xFF1E, 0x3F);
        Apu.WriteRegister(0xFF20, 0xFF);
        Apu.WriteRegister(0xFF23, 0x3F);
        Apu.WriteRegister(0xFF24, 0x77);
        Apu.WriteRegister(0xFF25, 0xF3);
        Apu.BootSoundFinished();

        Ppu.Bgp = 0xFC;
        Ppu.Obp0 = 0xFF; Ppu.Obp1 = 0xFF;
        if (_cgbHardware)
        {
            // CGB games: BG palettes faded to white by the boot ROM, OBJ palettes left as they power up
            for (int i = 0; i < 64; i++) Ppu.BgPalette[i] = 0xFF;
            if (_dmgCompat) GbCompatPalettes.Apply(Ppu);
            // the palette index registers where the boot ROM's palette writes left them (Mooneye boot_hwio-C)
            Ppu.Bcps = 0x88; Ppu.Ocps = 0x90;
        }
        Ppu.SetPostBootPosition();
    }

    /// <summary>Old licensee 0x01, or 0x33 with new licensee "01": a Nintendo cartridge (gets a title-based compatibility palette).</summary>
    internal static bool NintendoLicensee(GbCartridgeHeader h) => h.OldLicensee == 0x01 || (h.OldLicensee == 0x33 && h.NewLicensee == "01");

    byte TitleChecksum()
    {
        int sum = 0;
        for (int i = 0x134; i < 0x144; i++) sum += Cart!.Rom[i];
        return (byte)sum;
    }
}
