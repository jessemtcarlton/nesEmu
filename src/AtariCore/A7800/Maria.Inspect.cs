namespace AtariCore;

// What the debug viewers need of MARIA (Atari7800.Inspect.cs): the display list list walked without running it, into one entry
// per object header, and a copy of the chip that draws one object's line at a time into its line buffer.
public sealed partial class Maria
{
    /// <summary>One object header of the display lists: the zone it is in (its first line and height, the holey DMA bits) and
    /// the header's fields.</summary>
    internal readonly record struct ObjectEntry(int Zone, int Line, int Height, bool H16, bool H8, int Header, bool Indirect,
        bool WriteMode, int Lo, int Hi, int Palette, int Width, int Hpos);

    /// <summary>The display lists from DPPH / DPPL as they are in memory now, for lines <paramref name="firstLine"/> to
    /// <paramref name="lastLine"/> (no state is changed; <paramref name="read"/> has no side effects).</summary>
    internal List<ObjectEntry> WalkObjects(Func<int, byte> read, int firstLine, int lastLine)
    {
        var list = new List<ObjectEntry>();
        int dll = Dpph << 8 | Dppl, line = firstLine;
        bool writeMode = _writeMode;
        for (int zone = 0; line <= lastLine && zone < 256; zone++)
        {
            byte b0 = read(dll);
            int dl = read((dll + 1) & 0xFFFF) << 8 | read((dll + 2) & 0xFFFF);
            dll = (dll + 3) & 0xFFFF;
            int height = (b0 & 0x0F) + 1;
            bool h16 = (b0 & 0x40) != 0, h8 = (b0 & 0x20) != 0;
            for (int guard = 0; guard < 64; guard++)
            {
                byte e0 = read(dl), e1 = read((dl + 1) & 0xFFFF);
                if ((e1 & 0x5F) == 0) break;
                int header = dl;
                if ((e1 & 0x1F) == 0)
                {
                    writeMode = (e1 & 0x80) != 0;
                    byte pw = read((dl + 3) & 0xFFFF);
                    list.Add(new ObjectEntry(zone, line, height, h16, h8, header, (e1 & 0x20) != 0, writeMode, e0, read((dl + 2) & 0xFFFF),
                        pw >> 5, 32 - (pw & 0x1F), read((dl + 4) & 0xFFFF)));
                    dl = (dl + 5) & 0xFFFF;
                }
                else
                {
                    list.Add(new ObjectEntry(zone, line, height, h16, h8, header, false, writeMode, e0, read((dl + 2) & 0xFFFF),
                        e1 >> 5, 32 - (e1 & 0x1F), read((dl + 3) & 0xFFFF)));
                    dl = (dl + 4) & 0xFFFF;
                }
            }
            line += height;
        }
        return list;
    }

    /// <summary>Takes <paramref name="m"/>'s registers (this copy's memory reader stays).</summary>
    internal void CopyFrom(Maria m)
    {
        Backgrnd = m.Backgrnd; Ctrl = m.Ctrl; Dpph = m.Dpph; Dppl = m.Dppl; Charbase = m.Charbase; Offset = m.Offset;
        m.Colour.CopyTo(Colour, 0);
        _writeMode = m._writeMode;
    }

    /// <summary>Clears the line buffer and draws object <paramref name="o"/>'s line at zone offset <paramref name="offset"/> from
    /// x = 0, as <see cref="RunLine"/> draws it.</summary>
    internal void DrawObjectLine(in ObjectEntry o, int offset)
    {
        Array.Clear(Buffer);
        ZoneOffset = offset;
        ZoneH16 = o.H16;
        ZoneH8 = o.H8;
        int x = 0;
        if (!o.Indirect)
        {
            int addr = ((o.Hi + offset) & 0xFF) << 8 | o.Lo;
            for (int i = 0; i < o.Width; i++)
            {
                int a = (addr + i) & 0xFFFF;
                if (Holey(a)) { x += BytePixels(o.WriteMode); continue; }
                x = Draw(_read(a), o.Palette, o.WriteMode, x);
            }
            return;
        }
        int chars = WideChars ? 2 : 1;
        for (int i = 0; i < o.Width; i++)
        {
            byte ch = _read((o.Hi << 8 | o.Lo) + i & 0xFFFF);
            for (int k = 0; k < chars; k++)
            {
                int a = (((Charbase + offset) & 0xFF) << 8 | ch) + k & 0xFFFF;
                if (Holey(a)) { x += BytePixels(o.WriteMode); continue; }
                x = Draw(_read(a), o.Palette, o.WriteMode, x);
            }
        }
    }

    /// <summary>The object's width in 320-mode pixels (the line buffer's).</summary>
    internal int ObjectPixels(in ObjectEntry o) =>
        Math.Min(Width, o.Width * (o.Indirect && WideChars ? 2 : 1) * (ReadMode switch { 0 => o.WriteMode ? 2 : 4, 2 => o.WriteMode ? 4 : 2, 3 => o.WriteMode ? 2 : 4, _ => 4 }) * 2);
}
