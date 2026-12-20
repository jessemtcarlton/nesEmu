using System.Globalization;
using System.Text;
using NesCore.Branding;
using NesCore.Scripting;
using NesCore.Systems;

namespace NesCore;

/// <summary>
/// Draws one player's controller or one device of the input display as overlay commands (<see cref="OverlayBuilder"/>), so it is
/// rasterized by the shared <see cref="OverlayRenderer"/> at the output resolution: identical on the desktop's GPU and GDI paths,
/// Android, Lua canvases and tests. Two looks: a diagram (<see cref="InputDisplayShape"/>; buttons that are held are filled with the
/// theme's accent, the others are dim outlines) and a text line ("P1 &lt;^v&gt; Y B X A L R Sel St", held names in the accent).
/// Coordinates are design units (one game pixel at medium size) times the scale <c>s</c>, from the top-left (<c>x</c>, <c>y</c>).
/// Models are built once per layout and port and cached; drawing itself allocates only the commands.
/// </summary>
public static class InputDisplayDrawer
{
    /// <summary>Colours (Night Drive): backdrop Void, case Night with a Rim edge, buttons Raised with an Edge outline (3:1 on the
    /// backdrop and the case), held buttons Cyan with Void letters, names Dim, released names in text mode Muted.</summary>
    public const uint Backdrop = Theme.Void, Case = Theme.Night, CaseEdge = Theme.Rim, ButtonUp = Theme.Raised, ButtonEdge = Theme.Edge,
        Held = Theme.Cyan, HeldText = Theme.Void, Name = Theme.Dim, Released = Theme.Muted, Value = Theme.Ink;

    /// <summary>Opacity of the backdrop relative to the display's own.</summary>
    public const float BackdropAlpha = 0.8f;

    const float PillH = 9, Gap = 2;

    // ------------------------------------------------------------------ models (built once, cached)

    sealed class PadModel
    {
        public InputDisplayShape? Shape;
        public PadSlot?[] SlotOf = [];
        public (int Bit, string Label, float X, float Y, float W)[] Extras = [];
        public float W, H;
        /// <summary>Text mode: tokens in display order (d-pad first, joined without spaces).</summary>
        public (int Bit, string Label, bool Arrow)[] Tokens = [];
    }

    sealed class DeviceModel
    {
        public string Name = "";
        public InputControl[] Axes = [], Buttons = [];
        public InputControl? Valid;
        public float PlotX, PlotY, PlotW, PlotH;
        public (float X, float Y)[] Bars = [];
        public (float X, float Y, float W)[] Pills = [];
        public float W, H;
    }

    static readonly Dictionary<(InputLayout, ConsoleSystem, int), PadModel> _pads = new();
    static readonly Dictionary<(InputLayout, string), DeviceModel> _devices = new();

    static PadModel Pad(InputLayout layout, ConsoleSystem system, int port)
    {
        lock (_pads)
        {
            if (_pads.TryGetValue((layout, system, port), out var m)) return m;
            m = BuildPad(layout.Ports[port], InputDisplayShape.For(system));
            _pads[(layout, system, port)] = m;
            return m;
        }
    }

    static PadModel BuildPad(InputPort p, InputDisplayShape? shape)
    {
        var m = new PadModel { Shape = shape, SlotOf = new PadSlot?[p.Buttons.Count] };
        var extras = new List<(int, string, float, float, float)>();
        float rowW = Math.Max(shape?.Width ?? 0, 72), y0 = shape != null ? shape.Height + Gap : 0, x = 0, y = y0, w = shape?.Width ?? 0;
        for (int i = 0; i < p.Buttons.Count; i++)
        {
            var slot = shape?.Find(p.Buttons[i]);
            if (slot != null) { m.SlotOf[i] = slot; continue; }
            string label = p.Buttons[i];
            float pw = Font5x7.Advance * label.Length + 3;
            if (x > 0 && x + pw > rowW) { x = 0; y += PillH + Gap; }
            extras.Add((i, label, x, y, pw));
            x += pw + Gap;
            w = Math.Max(w, x - Gap);
        }
        m.Extras = [.. extras];
        m.W = Math.Max(w, 1);
        m.H = extras.Count > 0 ? y + PillH : shape?.Height ?? PillH;
        var tokens = new List<(int Bit, string Label, bool Arrow)>();
        for (int i = 0; i < p.Buttons.Count; i++) tokens.Add((i, TextLabel(p.Buttons[i]), IsArrow(p.Buttons[i])));
        m.Tokens = [.. tokens.OrderBy(t => Rank(p.Buttons[t.Bit])).ThenBy(t => t.Bit)];
        return m;
    }

    static readonly string[] Order = ["Left", "Up", "Down", "Right", "Y", "B", "X", "A", "L", "R", "Select", "Start"];
    static int Rank(string button)
    {
        int i = Array.FindIndex(Order, o => string.Equals(o, button, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? Order.Length : i;
    }
    static bool IsArrow(string b) => Rank(b) < 4;

    /// <summary>The text-mode name of a button: arrows for the d-pad, "Sel" / "St", otherwise the layout's own name.</summary>
    public static string TextLabel(string button) => button.ToLowerInvariant() switch
    {
        "up" => "^", "down" => "v", "left" => "<", "right" => ">", "select" => "Sel", "start" => "St", _ => button,
    };

    static DeviceModel Device(InputLayout layout, string device)
    {
        lock (_devices)
        {
            if (_devices.TryGetValue((layout, device), out var m)) return m;
            m = BuildDevice(layout, device);
            _devices[(layout, device)] = m;
            return m;
        }
    }

    static DeviceModel BuildDevice(InputLayout layout, string device)
    {
        var m = new DeviceModel { Name = device };
        var cs = layout.Controls.Where(c => c.Device == device).ToArray();
        m.Axes = cs.Where(c => c.Kind == InputControlKind.Axis).ToArray();
        m.Buttons = cs.Where(c => c.Kind == InputControlKind.Button).ToArray();
        m.Valid = cs.FirstOrDefault(c => c.Kind == InputControlKind.Valid);
        float w = Math.Max(46, Font5x7.Advance * device.Length - 1 + 6), y = 11;
        int barStart = 0;
        if (m.Axes.Length >= 2)
        {
            var ax = m.Axes[0]; var ay = m.Axes[1];
            m.PlotW = 32;
            m.PlotH = Math.Clamp(MathF.Round(32f * (ay.Max - ay.Min + 1) / (ax.Max - ax.Min + 1)), 8, 32);
            m.PlotX = 3; m.PlotY = y;
            y += m.PlotH + Gap;
            barStart = 2;
        }
        var bars = new List<(float, float)>();
        for (int i = barStart; i < m.Axes.Length; i++) { bars.Add((3, y)); y += 6 + Gap; }
        m.Bars = [.. bars];
        if (m.Bars.Length > 0) w = Math.Max(w, 40 + 6);
        var pills = new List<(float, float, float)>();
        if (m.Buttons.Length > 0)
        {
            bool grid = m.Axes.Length == 0 && m.Buttons.Length >= 6;
            float cell = grid ? m.Buttons.Max(b => Font5x7.Advance * b.Name.Length + 3) : 0;
            float rowW = grid ? 4 * cell + 3 * Gap : w - 6, x = 0;
            int col = 0;
            foreach (var b in m.Buttons)
            {
                float pw = grid ? cell : Font5x7.Advance * b.Name.Length + 3;
                if ((grid && col == 4) || (!grid && x > 0 && x + pw > rowW)) { x = 0; col = 0; y += PillH + Gap; }
                pills.Add((3 + x, y, pw));
                x += pw + Gap; col++;
                w = Math.Max(w, 3 + x - Gap + 3);
            }
            y += PillH + Gap;
        }
        m.Pills = [.. pills];
        m.W = w; m.H = y - Gap + 3;
        return m;
    }

    // ------------------------------------------------------------------ sizes

    /// <summary>Size in design units of the diagram of port <paramref name="port"/>.</summary>
    public static (float W, float H) PadSize(InputLayout layout, ConsoleSystem system, int port)
    {
        var m = Pad(layout, system, port);
        return (m.W, m.H);
    }

    /// <summary>Where <see cref="DrawPad"/> draws each button of port <paramref name="port"/> (index = the button's bit), in design
    /// units from the drawing's top-left: d-pad arms, pills and tabs as drawn, face buttons as the square around their circle,
    /// buttons the drawing has no place for as their labelled pill under it. Round: a face button (the circle in that square).</summary>
    public static (float X, float Y, float W, float H, bool Round)[] PadButtonRects(InputLayout layout, ConsoleSystem system, int port)
    {
        var m = Pad(layout, system, port);
        var r = new (float X, float Y, float W, float H, bool Round)[m.SlotOf.Length];
        for (int i = 0; i < r.Length; i++) if (m.SlotOf[i] is { } s) r[i] = (s.X, s.Y, s.W, s.H, s.Kind == PadSlotKind.Face);
        foreach (var (bit, _, ex, ey, ew) in m.Extras) r[bit] = (ex, ey, ew, PillH, false);
        return r;
    }

    /// <summary>Size in design units of a device's diagram.</summary>
    public static (float W, float H) DeviceSize(InputLayout layout, string device)
    {
        var m = Device(layout, device);
        return (m.W, m.H);
    }

    /// <summary>Size in design units of a text line of <paramref name="chars"/> characters.</summary>
    public static (float W, float H) TextSize(int chars) => (Math.Max(1, chars * Font5x7.Advance - 1), Font5x7.GlyphH);

    /// <summary>Characters of port <paramref name="port"/>'s text line, with <paramref name="label"/> in front ("P1").</summary>
    public static int PadTextLength(InputLayout layout, ConsoleSystem system, int port, string? label)
    {
        var m = Pad(layout, system, port);
        int n = string.IsNullOrEmpty(label) ? 0 : label.Length + 1;
        bool prevArrow = false;
        for (int i = 0; i < m.Tokens.Length; i++)
        {
            var t = m.Tokens[i];
            if (i > 0 && !(t.Arrow && prevArrow)) n++;
            n += t.Label.Length; prevArrow = t.Arrow;
        }
        return n;
    }

    // ------------------------------------------------------------------ text (pure)

    /// <summary>The text line of a port as plain text, released buttons as dots: "P1 &lt;.v. Y . . A L . ... St".</summary>
    public static string PadText(InputLayout layout, ConsoleSystem system, int port, uint buttons, string? label)
    {
        var m = Pad(layout, system, port);
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(label)) sb.Append(label).Append(' ');
        bool prevArrow = false;
        for (int i = 0; i < m.Tokens.Length; i++)
        {
            var t = m.Tokens[i];
            if (i > 0 && !(t.Arrow && prevArrow)) sb.Append(' ');
            if ((buttons & (1u << t.Bit)) != 0) sb.Append(t.Label); else sb.Append('.', t.Label.Length);
            prevArrow = t.Arrow;
        }
        return sb.ToString();
    }

    /// <summary>A device as text: its name, its axes ("128,96", or "off" when it is not aimed at anything) and its buttons
    /// (released as dots): "Zapper 128,96 Trigger".</summary>
    public static string DeviceText(InputLayout layout, string device, in InputFrame frame)
    {
        var m = Device(layout, device);
        var sb = new StringBuilder(device);
        if (m.Axes.Length > 0)
        {
            sb.Append(' ');
            if (m.Valid != null && m.Valid.Read(frame) == 0) sb.Append("off");
            else
                for (int i = 0; i < m.Axes.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(m.Axes[i].Read(frame).ToString(CultureInfo.InvariantCulture));
                }
        }
        foreach (var b in m.Buttons) sb.Append(' ').Append(b.Read(frame) != 0 ? b.Name : new string('.', b.Name.Length));
        return sb.ToString();
    }

    // ------------------------------------------------------------------ drawing

    static uint A(uint c, float alpha) => ((uint)Math.Clamp((int)MathF.Round((c >> 24) * alpha), 0, 255) << 24) | (c & 0xFFFFFF);

    /// <summary>The semi-transparent panel behind the display (Void; <see cref="BackdropAlpha"/> of <paramref name="alpha"/>).</summary>
    public static void DrawBackdrop(OverlayBuilder b, OverlaySpace sp, float x, float y, float w, float h, float alpha) =>
        b.Add(new OverlayCmd { Kind = OverlayKind.Rect, Space = sp, X1 = x, Y1 = y, X2 = x + w - 1, Y2 = y + h - 1, Color = A(Backdrop, alpha * BackdropAlpha), Size = 1 });

    readonly struct Pen(OverlayBuilder b, OverlaySpace sp, float ox, float oy, float s, float alpha)
    {
        public void Rect(float x, float y, float w, float h, uint fill, uint outline) => b.Add(new OverlayCmd
        {
            Kind = OverlayKind.Rect, Space = sp, X1 = ox + x * s, Y1 = oy + y * s, X2 = ox + (x + w) * s - 1, Y2 = oy + (y + h) * s - 1,
            Color = fill == 0 ? 0 : A(fill, alpha), Outline = outline == 0 ? 0 : A(outline, alpha), Size = s,
        });
        public void Circle(float cx, float cy, float r, uint fill, uint outline) => b.Add(new OverlayCmd
        {
            Kind = OverlayKind.Circle, Space = sp, X1 = ox + cx * s - 0.5f, Y1 = oy + cy * s - 0.5f, X2 = r * s - 0.5f,
            Color = A(fill, alpha), Outline = outline == 0 ? 0 : A(outline, alpha), Size = s,
        });
        public void Capsule(float x1, float y1, float x2, float y2, float width, uint color) => b.Add(new OverlayCmd
        {
            Kind = OverlayKind.Line, Space = sp, X1 = ox + x1 * s - 0.5f, Y1 = oy + y1 * s - 0.5f, X2 = ox + x2 * s - 0.5f, Y2 = oy + y2 * s - 0.5f,
            Color = A(color, alpha), Size = width * s,
        });
        public void Text(float x, float y, string text, uint color) => b.Add(new OverlayCmd
        {
            Kind = OverlayKind.Text, Space = sp, X1 = ox + x * s, Y1 = oy + y * s, Color = A(color, alpha), Size = s, Text = text,
        });
    }

    static readonly string[] Digits = ["P1", "P2", "P3", "P4", "P5", "P6", "P7", "P8"];
    /// <summary>"P1".."P8" without allocating.</summary>
    public static string PlayerLabel(int port) => port is >= 0 and < 8 ? Digits[port] : "P" + (port + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>Draws port <paramref name="port"/>'s controller with <paramref name="buttons"/> held, top-left at (x, y), scale s.
    /// <paramref name="label"/>: the player number shown where the drawing has room ("P1"), or null.</summary>
    public static void DrawPad(OverlayBuilder b, OverlaySpace sp, InputLayout layout, ConsoleSystem system, int port, uint buttons,
        float x, float y, float s, float alpha, string? label)
    {
        var m = Pad(layout, system, port);
        var p = new Pen(b, sp, x, y, s, alpha);
        var shape = m.Shape;
        if (shape != null)
        {
            // every capsule's edge before any fill: a body of several capsules (the Virtual Boy's grips) has no seams inside
            foreach (var part in shape.Parts)
                if (part.Kind == PadPartKind.Capsule) p.Capsule(part.X, part.Y, part.W, part.H, part.R + 2, CaseEdge);
            foreach (var part in shape.Parts)
                switch (part.Kind)
                {
                    case PadPartKind.Case: p.Rect(part.X, part.Y, part.W, part.H, Case, CaseEdge); break;
                    case PadPartKind.Capsule: p.Capsule(part.X, part.Y, part.W, part.H, part.R, Case); break;
                    case PadPartKind.Screen: p.Rect(part.X, part.Y, part.W, part.H, Backdrop, CaseEdge); break;
                    case PadPartKind.Cross:
                    {
                        float cx = part.X, cy = part.Y, a = part.W;
                        // the d-pad's outline from three pieces that do not overlap (overlaps would show at reduced opacity)
                        p.Rect(cx - a / 2 - 1, cy - a * 1.5f - 1, a + 2, a * 3 + 2, ButtonEdge, 0);
                        p.Rect(cx - a * 1.5f - 1, cy - a / 2 - 1, a, a + 2, ButtonEdge, 0);
                        p.Rect(cx + a / 2 + 1, cy - a / 2 - 1, a, a + 2, ButtonEdge, 0);
                        p.Rect(cx - a / 2, cy - a / 2, a, a, ButtonUp, 0);
                        break;
                    }
                }
            if (label != null && !float.IsNaN(shape.LabelX)) p.Text(shape.LabelX, shape.LabelY, label, Name);
        }
        for (int i = 0; i < m.SlotOf.Length; i++)
        {
            var slot = m.SlotOf[i];
            if (slot == null) continue;
            bool on = (buttons & (1u << i)) != 0;
            uint own = slot.Color != 0 ? slot.Color : ButtonEdge;
            switch (slot.Kind)
            {
                case PadSlotKind.Arm: p.Rect(slot.X, slot.Y, slot.W, slot.H, on ? Held : ButtonUp, 0); break;
                case PadSlotKind.Pill: p.Rect(slot.X, slot.Y, slot.W, slot.H, on ? Held : ButtonUp, on ? Held : ButtonEdge); break;
                case PadSlotKind.Face:
                    p.Circle(slot.CenterX, slot.CenterY, slot.W / 2, on ? Held : ButtonUp, on ? Held : own);
                    if (slot.Label != null) p.Text(slot.CenterX - 2.5f, slot.CenterY - 3.5f, slot.Label, on ? HeldText : slot.Color != 0 ? slot.Color : Name);
                    break;
                case PadSlotKind.Tab:
                    p.Rect(slot.X, slot.Y, slot.W, slot.H, on ? Held : ButtonUp, on ? Held : ButtonEdge);
                    if (slot.Label != null) p.Text(slot.CenterX - slot.Label.Length * Font5x7.Advance / 2f + 0.5f, slot.Y + 1, slot.Label, on ? HeldText : Name);
                    break;
            }
        }
        foreach (var (bit, text, ex, ey, ew) in m.Extras)
        {
            bool on = (buttons & (1u << bit)) != 0;
            p.Rect(ex, ey, ew, PillH, on ? Held : ButtonUp, on ? Held : ButtonEdge);
            p.Text(ex + 2, ey + 1, text, on ? HeldText : Name);
        }
    }

    /// <summary>Draws a device (light gun, paddle, mat, tilt) from the values in <paramref name="frame"/>, top-left at (x, y).</summary>
    public static void DrawDevice(OverlayBuilder b, OverlaySpace sp, InputLayout layout, string device, in InputFrame frame,
        float x, float y, float s, float alpha)
    {
        var m = Device(layout, device);
        var p = new Pen(b, sp, x, y, s, alpha);
        p.Rect(0, 0, m.W, m.H, Case, CaseEdge);
        p.Text(3, 2, m.Name, Name);
        bool valid = m.Valid == null || m.Valid.Read(frame) != 0;
        if (m.PlotW > 0)
        {
            p.Rect(m.PlotX, m.PlotY, m.PlotW, m.PlotH, Backdrop, ButtonEdge);
            if (!valid) p.Text(m.PlotX + m.PlotW / 2 - 8.5f, m.PlotY + m.PlotH / 2 - 3.5f, "off", Released);
            else
            {
                float fx = Frac(m.Axes[0], frame), fy = Frac(m.Axes[1], frame);
                float dx = m.PlotX + 1 + fx * (m.PlotW - 3), dy = m.PlotY + 1 + fy * (m.PlotH - 3);
                p.Rect(m.PlotX + 1, dy, m.PlotW - 2, 1, (Held & 0xFFFFFF) | 0x80000000, 0);
                p.Rect(dx, m.PlotY + 1, 1, m.PlotH - 2, (Held & 0xFFFFFF) | 0x80000000, 0);
                p.Circle(dx + 0.5f, dy + 0.5f, 2, Held, 0);
            }
        }
        for (int i = 0; i < m.Bars.Length; i++)
        {
            var (bx, by) = m.Bars[i];
            var axis = m.Axes[i + (m.PlotW > 0 ? 2 : 0)];
            p.Rect(bx, by, 40, 6, Backdrop, ButtonEdge);
            if (valid) p.Rect(bx + 1 + Frac(axis, frame) * 36, by + 1, 2, 4, Held, 0);
        }
        for (int i = 0; i < m.Buttons.Length; i++)
        {
            var (px, py, pw) = m.Pills[i];
            bool on = m.Buttons[i].Read(frame) != 0;
            p.Rect(px, py, pw, PillH, on ? Held : ButtonUp, on ? Held : ButtonEdge);
            p.Text(px + (pw - (Font5x7.Advance * m.Buttons[i].Name.Length - 1)) / 2, py + 1, m.Buttons[i].Name, on ? HeldText : Name);
        }
    }

    static float Frac(InputControl c, in InputFrame f) => Math.Clamp((c.Read(f) - c.Min) / (float)(c.Max - c.Min), 0, 1);

    /// <summary>Draws port <paramref name="port"/>'s text line (held names in the accent, released ones quiet), top-left at (x, y).</summary>
    public static void DrawPadText(OverlayBuilder b, OverlaySpace sp, InputLayout layout, ConsoleSystem system, int port, uint buttons,
        float x, float y, float s, float alpha, string? label)
    {
        var m = Pad(layout, system, port);
        var p = new Pen(b, sp, x, y, s, alpha);
        int col = 0;
        if (!string.IsNullOrEmpty(label)) { p.Text(0, 0, label, Name); col = label.Length + 1; }
        bool prevArrow = false;
        for (int i = 0; i < m.Tokens.Length; i++)
        {
            var t = m.Tokens[i];
            if (i > 0 && !(t.Arrow && prevArrow)) col++;
            p.Text(col * Font5x7.Advance, 0, t.Label, (buttons & (1u << t.Bit)) != 0 ? Held : Released);
            col += t.Label.Length; prevArrow = t.Arrow;
        }
    }

    /// <summary>Draws a device's text line (<see cref="DeviceText"/>, held buttons in the accent), top-left at (x, y).</summary>
    public static void DrawDeviceText(OverlayBuilder b, OverlaySpace sp, InputLayout layout, string device, in InputFrame frame,
        float x, float y, float s, float alpha)
    {
        var m = Device(layout, device);
        var p = new Pen(b, sp, x, y, s, alpha);
        p.Text(0, 0, m.Name, Name);
        int col = m.Name.Length + 1;
        if (m.Axes.Length > 0)
        {
            string v = DeviceValues(m, frame);
            p.Text(col * Font5x7.Advance, 0, v, Value);
            col += v.Length + 1;
        }
        foreach (var btn in m.Buttons)
        {
            p.Text(col * Font5x7.Advance, 0, btn.Name, btn.Read(frame) != 0 ? Held : Released);
            col += btn.Name.Length + 1;
        }
    }

    static string DeviceValues(DeviceModel m, in InputFrame frame)
    {
        if (m.Valid != null && m.Valid.Read(frame) == 0) return "off";
        var sb = new StringBuilder();
        for (int i = 0; i < m.Axes.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(m.Axes[i].Read(frame).ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>Characters of a device's text line with the values in <paramref name="frame"/>.</summary>
    public static int DeviceTextLength(InputLayout layout, string device, in InputFrame frame) => DeviceText(layout, device, frame).Length;
}
