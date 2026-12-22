namespace MsxCore;

/// <summary>Which MSX generation the machine is.</summary>
public enum MsxModel : byte
{
    /// <summary>MSX1: TMS9918A video, 64 KB of RAM.</summary>
    Msx1,
    /// <summary>MSX2: V9938 video with 128 KB of VRAM, a 256 KB memory mapper, the SUB-ROM and the clock chip.</summary>
    Msx2,
}

/// <summary>The machine's region: the keyboard layout and character set (Japan: JIS keyboard, the yen sign; Europe and USA:
/// the international keyboard) and its default video standard (Europe 50 Hz, the others 60 Hz).</summary>
public enum MsxRegion : byte { Japan, Europe, Usa }

/// <summary>Which BIOS the machine runs: Auto = the user's original ROMs when they are set, else BeamRacer's own.</summary>
public enum MsxFirmwareChoice : byte { Auto, BuiltIn, Original }

/// <summary>The user's original MSX system ROMs, run as black boxes when chosen.</summary>
/// <param name="Main">The main ROM (BIOS and BASIC, 32 KB).</param>
/// <param name="Sub">The MSX2 SUB-ROM (16 KB), or null.</param>
/// <param name="Disk">A disk interface ROM (16 KB) for the WD2793 interface, or null.</param>
public sealed record MsxRoms(byte[] Main, byte[]? Sub, byte[]? Disk)
{
    /// <summary>The identity of this set for states and netplay (CRC32 of the ROMs; never the built-in id 0).</summary>
    public uint Id
    {
        get
        {
            uint c = NesCore.Cartridge.Crc32Of([.. Main, .. Sub ?? [], .. Disk ?? []]);
            return c == NesCore.Systems.BiosIds.BuiltIn ? 1 : c;
        }
    }
}
