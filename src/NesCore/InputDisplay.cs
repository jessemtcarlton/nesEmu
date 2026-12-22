using NesCore.Display;
using NesCore.Scripting;
using NesCore.Systems;

namespace NesCore;

/// <summary>One placed part of the input display, in game pixels: a player's controller or text line (<see cref="Port"/> &gt;= 0),
/// or a device (<see cref="Device"/> names it), at (<see cref="X"/>, <see cref="Y"/>) of <see cref="W"/> x <see cref="H"/>, drawn at
/// <see cref="Scale"/>. The keyboard (<see cref="InputLayout.Keyboard"/>) is the box with <see cref="Port"/> = <see cref="InputDisplay.KeyboardPort"/>.</summary>
public readonly record struct InputDisplayBox(int Port, string? Device, float X, float Y, float W, float H, float Scale);

/// <summary>
/// The input display of a front end: the user's look (<see cref="Options"/>), a running script's override of it, the last input
/// the host applied, and the drawing for the current state as an <see cref="OverlayFrame"/> (<see cref="Frame(IConsoleCore?, DisplayOptions)"/>) that the
/// renderers draw over the game like a script's overlay (in the picture, scaled with it; GPU and GDI paths and Android alike).
/// Drawings are cached per input state, so a frame whose input was seen before costs a dictionary lookup and no allocation.
/// Thread-safe: the host's emulation thread notes the input, the render thread asks for the frame, scripts change the look.
/// </summary>
public sealed class InputDisplay
{
    /// <summary><see cref="InputDisplayBox.Port"/> of the keyboard's box.</summary>
    public const int KeyboardPort = -2;

    /// <summary>Game pixels between the picture's edge and the display's backdrop, and the backdrop's padding (scaled).</summary>
    public const float Margin = 3, Padding = 2, Spacing = 3;
    const int MaxCached = 256;

    readonly object _lock = new();
    volatile InputDisplayOptions _options = InputDisplayOptions.Default;
    volatile InputDisplayOptions? _script;
    volatile int _scriptOn = -1; // -1: the user's choice; 0 / 1: a script turned the display off / on
    InputFrame _applied;
    readonly Dictionary<InputDisplayState, OverlayFrame> _cache = new();
    (InputLayout? Layout, ConsoleSystem System, InputDisplayOptions? Options, int X, int Y, int W, int H) _geometry;

    volatile bool _userEnabled;

    /// <summary>The user's on-screen display choice (<see cref="OsdItems.InputDisplay"/>), kept here by the front end.</summary>
    public bool UserEnabled { get => _userEnabled; set => _userEnabled = value; }

    /// <summary>The user's look (settings).</summary>
    public InputDisplayOptions Options { get => _options; set => _options = (value ?? InputDisplayOptions.Default).Normalize(); }

    /// <summary>The look in use: a running script's, else the user's.</summary>
    public InputDisplayOptions Current => _script ?? _options;

    /// <summary>A script changed the look or the on / off state (cleared when it stops).</summary>
    public bool ScriptOverride => _script != null || _scriptOn >= 0;

    /// <summary>Is the display on, given the user's on-screen display choice (<see cref="OsdItems.InputDisplay"/>)?</summary>
    public bool IsOn(bool userEnabled) => _scriptOn >= 0 ? _scriptOn == 1 : userEnabled;

    /// <summary>Scripts: the look to use while the script runs (null keeps the current one) and on / off (null = the user's choice).</summary>
    public void SetScript(InputDisplayOptions? options, bool? enabled)
    {
        if (options != null) _script = options.Normalize();
        if (enabled != null) _scriptOn = enabled.Value ? 1 : 0;
    }

    /// <summary>Back to the user's look and on / off choice (the script stopped, or asked for it).</summary>
    public void ClearScript() { _script = null; _scriptOn = -1; }

    /// <summary>Emulation thread: the frame just applied to a core other than the NES (axes of devices such as tilt live there).</summary>
    public void NoteApplied(in InputFrame frame) { lock (_lock) _applied = frame; }

    /// <summary>The last frame <see cref="NoteApplied"/> was given.</summary>
    public InputFrame Applied { get { lock (_lock) return _applied; } }

    /// <summary>The state of <paramref name="core"/> now (see <see cref="InputDisplayState.Capture"/>).</summary>
    public InputDisplayState Capture(IConsoleCore core) => InputDisplayState.Capture(core, Applied);

    /// <summary>
    /// The drawing for <paramref name="core"/>'s input now, in the picture <paramref name="view"/> shows (its crop), or
    /// <see cref="OverlayFrame.Empty"/> when the display is off or nothing is plugged in. The same object comes back while
    /// nothing changes, so renderers can compare references to skip re-rasterizing.
    /// </summary>
    public OverlayFrame Frame(IConsoleCore? core, DisplayOptions view) => Frame(core, view, _userEnabled);

    /// <summary><see cref="Frame(IConsoleCore?, DisplayOptions)"/> with the user's choice given.</summary>
    public OverlayFrame Frame(IConsoleCore? core, DisplayOptions view, bool userEnabled)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (core == null || !core.IsLoaded || !IsOn(userEnabled)) return OverlayFrame.Empty;
        var o = Current;
        var st = InputDisplayState.Capture(core, Applied);
        var layout = core.Input;
        var system = core.System;
        lock (_lock)
        {
            (InputLayout?, ConsoleSystem, InputDisplayOptions?, int, int, int, int) geo = (layout, system, o, view.CropLeft, view.CropTop, view.CroppedWidth, view.CroppedHeight);
            if (!geo.Equals(_geometry)) { _cache.Clear(); _geometry = geo; }
            if (_cache.TryGetValue(st, out var f)) return f;
            if (_cache.Count >= MaxCached) _cache.Clear(); // analog values (aim, paddle) make new states; keep the cache bounded
            f = Build(layout, system, st, o, view.CropLeft, view.CropTop, view.CroppedWidth, view.CroppedHeight);
            _cache[st] = f;
            return f;
        }
    }

    /// <summary>The drawing of a state in the visible picture (<paramref name="rx"/>, <paramref name="ry"/>, <paramref name="rw"/> x
    /// <paramref name="rh"/> game pixels).</summary>
    public static OverlayFrame Build(InputLayout layout, ConsoleSystem system, in InputDisplayState st, InputDisplayOptions o,
        float rx, float ry, float rw, float rh)
    {
        var boxes = Arrange(layout, system, st, o, rx, ry, rw, rh, out var back);
        if (boxes.Count == 0) return OverlayFrame.Empty;
        var b = new OverlayBuilder();
        Draw(b, OverlaySpace.Nes, layout, system, st, o, boxes, back);
        return b.Snapshot(0);
    }

    /// <summary>Draws arranged boxes (<see cref="Arrange"/>) with their backdrop.</summary>
    public static void Draw(OverlayBuilder b, OverlaySpace space, InputLayout layout, ConsoleSystem system, in InputDisplayState st,
        InputDisplayOptions o, List<InputDisplayBox> boxes, (float X, float Y, float W, float H) back)
    {
        ArgumentNullException.ThrowIfNull(b); ArgumentNullException.ThrowIfNull(layout); ArgumentNullException.ThrowIfNull(o); ArgumentNullException.ThrowIfNull(boxes);
        float alpha = o.Opacity / 100f;
        InputDisplayDrawer.DrawBackdrop(b, space, back.X, back.Y, back.W, back.H, alpha);
        bool many = layout.Ports.Count > 1;
        foreach (var box in boxes)
        {
            if (box.Port == KeyboardPort && layout.Keyboard is { } kb)
            {
                if (o.Mode == InputDisplayMode.Text) KeyboardDrawer.DrawText(b, space, kb, st.Frame, box.X, box.Y, box.Scale, alpha);
                else KeyboardDrawer.Draw(b, space, kb, st.Frame, box.X, box.Y, box.Scale, alpha);
                continue;
            }
            if (box.Device != null)
            {
                if (o.Mode == InputDisplayMode.Text) InputDisplayDrawer.DrawDeviceText(b, space, layout, box.Device, st.Frame, box.X, box.Y, box.Scale, alpha);
                else InputDisplayDrawer.DrawDevice(b, space, layout, box.Device, st.Frame, box.X, box.Y, box.Scale, alpha);
                continue;
            }
            uint buttons = layout.GetButtons(st.Frame, box.Port);
            string? label = many || o.Mode == InputDisplayMode.Text ? InputDisplayDrawer.PlayerLabel(box.Port) : null;
            if (o.Mode == InputDisplayMode.Text) InputDisplayDrawer.DrawPadText(b, space, layout, system, box.Port, buttons, box.X, box.Y, box.Scale, alpha, label);
            else InputDisplayDrawer.DrawPad(b, space, layout, system, box.Port, buttons, box.X, box.Y, box.Scale, alpha, label);
        }
    }

    /// <summary>
    /// Places the parts of the display (the shown players that have a controller, then the plugged-in devices) in rows inside the
    /// visible picture, in the options' corner (or at the script's X / Y), shrinking them when they would not fit. Returns the
    /// boxes in game pixels and the backdrop around them (<paramref name="back"/>); no boxes when there is nothing to show.
    /// </summary>
    public static List<InputDisplayBox> Arrange(InputLayout layout, ConsoleSystem system, in InputDisplayState st, InputDisplayOptions o,
        float rx, float ry, float rw, float rh, out (float X, float Y, float W, float H) back)
    {
        ArgumentNullException.ThrowIfNull(layout); ArgumentNullException.ThrowIfNull(o);
        var parts = new List<(int Port, string? Device, float W, float H)>();
        bool text = o.Mode == InputDisplayMode.Text;
        for (int i = 0; i < layout.Ports.Count && i < 31; i++)
        {
            if ((st.Ports & (1 << i)) == 0 || !o.ShowsPlayer(i)) continue;
            var (w, h) = text ? InputDisplayDrawer.TextSize(InputDisplayDrawer.PadTextLength(layout, system, i, InputDisplayDrawer.PlayerLabel(i)))
                              : InputDisplayDrawer.PadSize(layout, system, i);
            parts.Add((i, null, w, h));
        }
        for (int i = 0; i < layout.Devices.Count && i < 31; i++)
        {
            if ((st.Devices & (1 << i)) == 0) continue;
            string d = layout.Devices[i];
            var (w, h) = text ? InputDisplayDrawer.TextSize(InputDisplayDrawer.DeviceTextLength(layout, d, st.Frame)) : InputDisplayDrawer.DeviceSize(layout, d);
            parts.Add((-1, d, w, h));
        }
        if (layout.Keyboard is { } kb && kb.AnyDown(st.Frame)) // shown while a key is held
        {
            var (w, h) = text ? InputDisplayDrawer.TextSize(KeyboardDrawer.Text(kb, st.Frame).Length) : KeyboardDrawer.Size(kb);
            parts.Add((KeyboardPort, kb.Name, w, h));
        }
        var boxes = new List<InputDisplayBox>(parts.Count);
        back = default;
        if (parts.Count == 0 || rw <= 2 * Margin || rh <= 2 * Margin) return boxes;

        // rows: text lines one per row; diagrams side by side while they fit the picture's width
        float s = o.ScaleFor();
        float gapUnits = text ? 1 : Spacing;
        float blockW = 0, blockH = 0;
        var rowOf = new int[parts.Count];
        for (int attempt = 0; attempt < 24; attempt++)
        {
            float maxW = rw - 2 * Margin - 2 * Padding * s, maxH = rh - 2 * Margin - 2 * Padding * s;
            float x = 0, rowH = 0; int row = 0;
            blockW = 0; blockH = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                float w = parts[i].W * s, h = parts[i].H * s;
                if (i > 0 && (text || x + gapUnits * s + w > maxW)) { blockH += rowH + gapUnits * s; x = 0; rowH = 0; row++; }
                else if (i > 0) x += gapUnits * s;
                rowOf[i] = row;
                x += w; rowH = Math.Max(rowH, h);
                blockW = Math.Max(blockW, x);
            }
            blockH += rowH;
            if ((blockW <= maxW && blockH <= maxH) || s <= 0.25f) break;
            s = Math.Max(0.25f, s * 0.85f);
        }
        float pad = Padding * s;
        back = (0, 0, blockW + 2 * pad, blockH + 2 * pad);
        float bx, by;
        if (!float.IsNaN(o.X) && !float.IsNaN(o.Y)) { bx = o.X; by = o.Y; }
        else
        {
            bool right = o.Corner is InputDisplayCorner.TopRight or InputDisplayCorner.BottomRight;
            bool bottom = o.Corner is InputDisplayCorner.BottomLeft or InputDisplayCorner.BottomRight;
            bx = right ? rx + rw - Margin - back.W : rx + Margin;
            by = bottom ? ry + rh - Margin - back.H : ry + Margin;
            bx = Math.Max(bx, rx); by = Math.Max(by, ry);
        }
        back = (bx, by, back.W, back.H);
        {
            float x = 0, y = 0, rowH = 0; int row = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                float w = parts[i].W * s, h = parts[i].H * s;
                if (rowOf[i] != row) { y += rowH + gapUnits * s; x = 0; rowH = 0; row = rowOf[i]; }
                else if (i > 0) x += gapUnits * s;
                boxes.Add(new InputDisplayBox(parts[i].Port, parts[i].Device, bx + pad + x, by + pad + y, w, h, s));
                x += w; rowH = Math.Max(rowH, h);
            }
        }
        return boxes;
    }
}
