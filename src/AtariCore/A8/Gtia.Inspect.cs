namespace AtariCore;

// What the debug viewers need of GTIA (AnticMachine.Inspect.cs): its colour table, and a copy of its colour and priority registers
// with no players or missiles for drawing the playfield alone.
public sealed partial class Gtia
{
    /// <summary>The 256 colours GTIA shows (NTSC or PAL, as the machine set them).</summary>
    internal uint[] PaletteTable => _palette;

    /// <summary>Takes <paramref name="g"/>'s colours, priority and palette, with no player or missile graphics.</summary>
    internal void CopyPlayfieldFrom(Gtia g)
    {
        g.Colour.CopyTo(Colour, 0);
        Prior = g.Prior;
        Pal = g.Pal;
        _palette = g._palette;
        Array.Clear(Grafp);
        Grafm = 0;
        Gractl = 0;
    }
}
