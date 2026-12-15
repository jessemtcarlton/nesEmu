namespace NesCore;

/// <summary>Console type from the header: iNES flag 7 bits 0-1 / NES 2.0 byte 7 bits 0-1.</summary>
public enum ConsoleType { Nes = 0, VsSystem = 1, PlayChoice10 = 2, Extended = 3 }

public sealed partial class Cartridge
{
    public ConsoleType Console;
    /// <summary>NES 2.0 Vs. PPU type (byte 13 low nibble): 0 = 2C03/2C05, 2-5 = 2C04-0001..0004, 6 = RC2C03B, 7-11 = RC2C05-01..05. -1 when unknown (iNES 1.0).</summary>
    public int VsPpuType = -1;
    /// <summary>NES 2.0 Vs. hardware type (byte 13 high nibble).</summary>
    public int VsHardware;
    /// <summary>PlayChoice-10 8 KB INST-ROM (instruction screens for the Z80 side), if present.</summary>
    [NonState] public byte[]? InstRom;
    /// <summary>PlayChoice-10 PROM: 16 bytes Data + 16 bytes CounterOut (security chip), if present.</summary>
    [NonState] public byte[]? PRom;

    /// <summary>True for consoles with an RGB PPU (PlayChoice-10, Vs. System).</summary>
    public bool UsesRgbPpu => Console == ConsoleType.PlayChoice10 || Console == ConsoleType.VsSystem;

    /// <summary>Parses console type and the PlayChoice-10 trailer; <paramref name="trailerOffset"/> is the file offset just after PRG+CHR.</summary>
    void ParseConsole(byte[] data, int trailerOffset)
    {
        Console = (ConsoleType)(data[7] & 3);
        if (Console == ConsoleType.Extended && IsNes20)
        {
            // extended console type in byte 13 low nibble: treat Vs. System / PC-10 values if given there
            int ext = data[13] & 0x0F;
            Console = ext == 1 ? ConsoleType.VsSystem : ext == 2 ? ConsoleType.PlayChoice10 : ConsoleType.Nes;
        }
        else if (Console == ConsoleType.Extended) Console = ConsoleType.Nes;
        // iNES 1.0 with garbage in bytes 8-15 cannot be trusted for flag 7
        if (!IsNes20 && (data[12] != 0 || data[13] != 0 || data[14] != 0 || data[15] != 0)) Console = ConsoleType.Nes;

        if (Console == ConsoleType.VsSystem && IsNes20) { VsPpuType = data[13] & 0x0F; VsHardware = data[13] >> 4; }
        if (Console == ConsoleType.PlayChoice10)
        {
            int avail = Math.Max(0, data.Length - trailerOffset);
            if (avail >= 8192)
            {
                InstRom = new byte[8192];
                Array.Copy(data, trailerOffset, InstRom, 0, 8192);
                int pl = Math.Min(32, avail - 8192);
                if (pl > 0) { PRom = new byte[32]; Array.Copy(data, trailerOffset + 8192, PRom, 0, pl); }
            }
        }
    }

    /// <summary>Palette table for this cartridge's RGB PPU, or null for the regular composite PPU.</summary>
    public uint[]? RgbPaletteTable()
    {
        if (!UsesRgbPpu) return null;
        // PlayChoice-10 uses a 2C03 (RC2C03B); Vs. uses the type from the header (default: 2C03/2C05 table when unknown).
        return Palettes.BuildForRgbPpu(Console == ConsoleType.VsSystem ? VsPpuType : 0);
    }

    /// <summary>NES 2.0 CPU/PPU timing byte (12) says Dendy, or the game database lists the game as Dendy-only. The cartridge's
    /// <see cref="Region"/> stays NTSC (long-standing default); <see cref="ConsoleRevisions.Suggest"/> offers the Dendy chips.</summary>
    public bool IsDendy => TimingDendy || DbMatch?.System == "Dendy";
    /// <summary>NES 2.0 header byte 12 = 3 (Dendy timing).</summary>
    [NonState] public bool TimingDendy;

    /// <summary>True for RC2C05 variants (Vs. PPU types 7-11), which swap $2000/$2001.</summary>
    public bool Ppu2C05Swap => Console == ConsoleType.VsSystem && VsPpuType >= 7 && VsPpuType <= 11;
}
