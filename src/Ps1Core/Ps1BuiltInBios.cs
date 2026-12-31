using System.Text;

namespace Ps1Core;

/// <summary>
/// BeamRacer's own PlayStation BIOS, so that discs run without Sony's: a real 512 KB ROM at BFC00000h. Its code is assembled
/// from src/Ps1Core/Ps1Boot/*.s (rom.s: the reset; kernel.s: the kernel's RAM image with the exception handler, the A / B / C
/// function tables and the functions; shell.s: the boot of the disc) by <c>NesTest ps1bios build</c> into
/// Ps1BuiltInBios.Data.cs, and <c>NesTest ps1bios</c> checks that the committed bytes are what the sources give. The heavy
/// functions (the CD file system, the memory card files, loading an executable) are a reserved instruction that
/// <see cref="Ps1Kernel"/> answers in C#. The character sets are BeamRacer's: the Shinonome 16-dot font (public domain) for
/// the Shift-JIS sets that Krom2RawAdd reaches, NesCore's 5x7 font for the 8x15 ASCII set.
/// <para>ROM layout (psx-spx "BIOS ROM Map", "Character Sets in ROM"): 00000h the reset code and the header at 100h; 10000h
/// the kernel image; 20000h the shell; 66000h character set 2 (524 glyphs of 16x15, the JIS X 0208 symbols of rows 1-8);
/// 69D68h character set 3 (2965 glyphs, the JIS level 1 kanji of rows 16-47); 7F8DEh character set 4 (8x15, ASCII
/// 21h-7Eh); 7FF32h the version string. docs/cleanroom/PS1.md gives the sources and the choices.</para>
/// </summary>
public static class Ps1BuiltInBios
{
    /// <summary>Where the parts go in the ROM.</summary>
    public const int KernelOffset = 0x10000, ShellOffset = 0x20000, Charset2 = 0x66000, Charset3 = 0x69D68, Charset4 = 0x7F8DE,
        VersionOffset = 0x7FF32;
    /// <summary>The glyph sizes: 16x15 (two bytes a row) and 8x15.</summary>
    public const int WideGlyph = 30, NarrowGlyph = 15;

    static readonly byte[]?[] Cache = new byte[]?[3];
    static readonly Lock CacheLock = new();

    /// <summary>The ROM's code parts as the sources assemble to (the test compares them).</summary>
    public static ReadOnlySpan<byte> Rom => Ps1BuiltInBiosData.Rom;
    /// <summary>The kernel's RAM image (copied to 00000000h at reset).</summary>
    public static ReadOnlySpan<byte> Kernel => Ps1BuiltInBiosData.Kernel;
    /// <summary>The shell (copied to 80030000h).</summary>
    public static ReadOnlySpan<byte> Shell => Ps1BuiltInBiosData.Shell;

    /// <summary>The built-in BIOS for a region ('U', 'E', 'J'; others as 'U'): the same code, the region's letter in the
    /// version string.</summary>
    public static Ps1Bios For(char region)
    {
        int i = region switch { 'E' => 1, 'J' => 2, _ => 0 };
        byte[] image;
        lock (CacheLock) image = Cache[i] ??= Build("UEJ"[i]);
        return Ps1Bios.BuiltIn(image, "UEJ"[i]);
    }

    static byte[] Build(char region)
    {
        var rom = new byte[Ps1Bios.Size];
        Rom.CopyTo(rom);
        Kernel.CopyTo(rom.AsSpan(KernelOffset));
        Shell.CopyTo(rom.AsSpan(ShellOffset));
        var kanji = Ps1Kanji.Font;
        for (int g = 0; g < Ps1Kanji.Charset2Count; g++) Ps1Kanji.Wide(kanji, Ps1Kanji.Charset2Glyph(g), rom.AsSpan(Charset2 + g * WideGlyph, WideGlyph));
        for (int g = 0; g < Ps1Kanji.Charset3Count; g++) Ps1Kanji.Wide(kanji, Ps1Kanji.Charset3Glyph(g), rom.AsSpan(Charset3 + g * WideGlyph, WideGlyph));
        // set 4: ASCII 20h..7Eh, the 95 cells up to set 5 at 7FE6Fh
        for (int c = 0x20; c <= 0x7E; c++) Ps1Kanji.Narrow((char)c, rom.AsSpan(Charset4 + (c - 0x20) * NarrowGlyph, NarrowGlyph));
        char letter = region switch { 'E' => 'E', 'J' => 'J', _ => 'A' };
        Encoding.ASCII.GetBytes($"BeamRacer System ROM Version 1.0 12/31/26 {letter}\0BeamRacer, MIT licence\0").CopyTo(rom.AsSpan(VersionOffset));
        return rom;
    }
}
