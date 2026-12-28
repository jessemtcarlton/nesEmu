namespace NesCore.Inspect;

/// <summary>
/// A console's colour palettes as the viewers list them: each palette's entries as RGB, and the raw value the console stores.
/// Optional and side-effect free, as <see cref="ISpriteInspector"/>.
/// </summary>
public interface IPaletteInspector
{
    /// <summary>Palettes the console has now (the Game Boy in colour mode: 8 background and 8 object palettes).</summary>
    int PaletteCount { get; }

    /// <summary>Entries per palette (4 on the Game Boy and Game Boy Color).</summary>
    int ColorsPerPalette { get; }

    /// <summary>Name for the viewer of palette <paramref name="palette"/>.</summary>
    string PaletteName(int palette);

    /// <summary>Entry <paramref name="index"/> of palette <paramref name="palette"/> as 0xAARRGGBB, as the console draws it.</summary>
    uint PaletteColor(int palette, int index);

    /// <summary>The raw value of the entry as the console stores it (a 15-bit colour, a register byte), for display.</summary>
    int PaletteRawValue(int palette, int index);
}
