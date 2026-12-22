using System.Text;
using NesCore.Branding;
using NesCore.Scripting;
using NesCore.Systems;

namespace NesCore;

/// <summary>
/// The input display's picture of an emulated keyboard (<see cref="InputKeyboard"/>): a small plan of the keys with the held ones
/// lit (diagram mode), or the held keys' names (text mode). Shown while a key is held, so a computer's display stays out of the
/// way while it is only played with a joystick.
/// </summary>
public static class KeyboardDrawer
{
    /// <summary>Game pixels per key unit in the diagram, before the display's scale.</summary>
    public const float Unit = 5;

    /// <summary>The diagram's size in game pixels at scale 1.</summary>
    public static (float W, float H) Size(InputKeyboard kb)
    {
        ArgumentNullException.ThrowIfNull(kb);
        return (kb.Width * Unit + 3, kb.Height * Unit + 3);
    }

    /// <summary>The text line: the device name and the held keys' labels ("Keyboard SHIFT A").</summary>
    public static string Text(InputKeyboard kb, in InputFrame frame)
    {
        ArgumentNullException.ThrowIfNull(kb);
        var sb = new StringBuilder(kb.Name);
        foreach (var k in kb.Keys)
            if (kb.IsDown(frame, k.Bit)) sb.Append(' ').Append(Label(k));
        return sb.ToString();
    }

    /// <summary>A key's short name for text: its legend in upper case, or its name when the legend is a symbol only the drawing shows.</summary>
    public static string Label(KeyboardKey k)
    {
        ArgumentNullException.ThrowIfNull(k);
        string l = k.Label.Length > 0 ? k.Label : k.Name;
        foreach (char c in l) if (c > 0x7E || c < 0x20) return k.Name.ToUpperInvariant();
        return l.ToUpperInvariant();
    }

    static uint A(uint c, float alpha) => ((uint)Math.Clamp((int)MathF.Round((c >> 24) * alpha), 0, 255) << 24) | (c & 0xFFFFFF);

    /// <summary>Draws the diagram, top-left at (x, y), scale s.</summary>
    public static void Draw(OverlayBuilder b, OverlaySpace sp, InputKeyboard kb, in InputFrame frame, float x, float y, float s, float alpha)
    {
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(kb);
        var (w, h) = Size(kb);
        Rect(b, sp, x, y, w * s, h * s, s, A(InputDisplayDrawer.Case, alpha), A(InputDisplayDrawer.CaseEdge, alpha));
        foreach (var k in kb.Keys)
        {
            bool on = kb.IsDown(frame, k.Bit);
            float kx = x + (1.5f + k.X * Unit + 0.5f) * s, ky = y + (1.5f + k.Y * Unit + 0.5f) * s;
            float kw = (k.W * Unit - 1) * s, kh = (k.H * Unit - 1) * s;
            Rect(b, sp, kx, ky, kw, kh, s, A(on ? InputDisplayDrawer.Held : InputDisplayDrawer.ButtonUp, alpha), 0);
        }
    }

    /// <summary>Draws the text line, held keys in the accent, top-left at (x, y).</summary>
    public static void DrawText(OverlayBuilder b, OverlaySpace sp, InputKeyboard kb, in InputFrame frame, float x, float y, float s, float alpha)
    {
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(kb);
        b.Add(new OverlayCmd { Kind = OverlayKind.Text, Space = sp, X1 = x, Y1 = y, Color = A(InputDisplayDrawer.Name, alpha), Size = s, Text = kb.Name });
        int col = kb.Name.Length + 1;
        foreach (var k in kb.Keys)
        {
            if (!kb.IsDown(frame, k.Bit)) continue;
            string l = Label(k);
            b.Add(new OverlayCmd { Kind = OverlayKind.Text, Space = sp, X1 = x + col * Font5x7.Advance * s, Y1 = y, Color = A(InputDisplayDrawer.Held, alpha), Size = s, Text = l });
            col += l.Length + 1;
        }
    }

    static void Rect(OverlayBuilder b, OverlaySpace sp, float x, float y, float w, float h, float s, uint fill, uint outline) => b.Add(new OverlayCmd
    {
        Kind = OverlayKind.Rect, Space = sp, X1 = x, Y1 = y, X2 = x + w - 1, Y2 = y + h - 1, Color = fill, Outline = outline, Size = s,
    });

    /// <summary>Theme colour of a held key (for front ends drawing the keyboard themselves).</summary>
    public const uint HeldColor = Theme.Cyan;
}
