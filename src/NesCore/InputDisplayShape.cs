using NesCore.Systems;

namespace NesCore;

/// <summary>How a button of an <see cref="InputDisplayShape"/> is drawn: a d-pad arm, a round face button, a small pill
/// (Select / Start), a shoulder tab with its letter.</summary>
public enum PadSlotKind : byte { Arm, Face, Pill, Tab }

/// <summary>Where one button sits on a controller drawing, in design units (1 unit = 1 game pixel at medium size).
/// Face buttons are circles (<see cref="CenterX"/>, <see cref="CenterY"/>, radius <see cref="W"/> / 2); everything else a rectangle
/// at <see cref="X"/>, <see cref="Y"/> of <see cref="W"/> x <see cref="H"/>. <see cref="Color"/>: the button's own colour
/// (0xAARRGGBB, 0 = the theme's outline colour), used for its outline and letter while it is up.</summary>
public sealed record PadSlot(string Button, PadSlotKind Kind, float X, float Y, float W, float H, string? Label = null, uint Color = 0)
{
    public float CenterX => X + W / 2;
    public float CenterY => Y + H / 2;
}

/// <summary>Body parts of a controller drawing (no buttons): the case as a rectangle or a capsule (rounded ends, drawn as a thick
/// line from (<see cref="X"/>, <see cref="Y"/>) to (<see cref="W"/>, <see cref="H"/>) with width <see cref="R"/>), a screen, or
/// the d-pad's cross behind its arms (centre <see cref="X"/>, <see cref="Y"/>, arm <see cref="W"/>).</summary>
public readonly record struct PadPart(PadPartKind Kind, float X, float Y, float W, float H, float R = 0);

/// <summary>See <see cref="PadPart"/>.</summary>
public enum PadPartKind : byte { Case, Capsule, Screen, Cross }

/// <summary>
/// A simple, original vector drawing of one controller for the input display, per system: the NES pad (a rectangle), the Super NES
/// pad (a capsule with four coloured face buttons and two shoulders), the Game Boy's button cluster, the Game Boy Advance
/// (a wide capsule with shoulders), the Master System pad, the Game Gear, the Mega Drive six-button pad and the PC Engine pad. Buttons are placed by name (<see cref="Slots"/>); a button of the layout that the drawing has no
/// place for is drawn as a labelled pill under it, so any layout can be shown. No logos, no trademarks.
/// </summary>
public sealed class InputDisplayShape
{
    public string Name { get; }
    public float Width { get; }
    public float Height { get; }
    public IReadOnlyList<PadPart> Parts { get; }
    public IReadOnlyList<PadSlot> Slots { get; }
    /// <summary>Top-left of the player number ("P1"); NaN when the drawing has no room for it (single-player handhelds).</summary>
    public float LabelX { get; }
    public float LabelY { get; }

    InputDisplayShape(string name, float w, float h, PadPart[] parts, PadSlot[] slots, float labelX = float.NaN, float labelY = float.NaN)
    {
        Name = name; Width = w; Height = h; Parts = parts; Slots = slots; LabelX = labelX; LabelY = labelY;
    }

    /// <summary>The slot for a button name (case-insensitive), or null.</summary>
    public PadSlot? Find(string button)
    {
        foreach (var s in Slots) if (string.Equals(s.Button, button, StringComparison.OrdinalIgnoreCase)) return s;
        return null;
    }

    // ------------------------------------------------------------------ the drawings

    static PadSlot[] DPad(float cx, float cy, float a) =>
    [
        new("Up", PadSlotKind.Arm, cx - a / 2, cy - a * 1.5f, a, a), new("Down", PadSlotKind.Arm, cx - a / 2, cy + a / 2, a, a),
        new("Left", PadSlotKind.Arm, cx - a * 1.5f, cy - a / 2, a, a), new("Right", PadSlotKind.Arm, cx + a / 2, cy - a / 2, a, a),
    ];

    static PadSlot Face(string name, float cx, float cy, uint color = 0, float r = 5.5f, string? label = null) =>
        new(name, PadSlotKind.Face, cx - r, cy - r, 2 * r, 2 * r, label ?? name, color);

    /// <summary>The NES pad: d-pad, Select and Start, B and A.</summary>
    public static readonly InputDisplayShape Nes = new("NES", 72, 26,
        [new(PadPartKind.Case, 0, 0, 72, 26), new(PadPartKind.Cross, 13, 13, 6, 0)],
        [.. DPad(13, 13, 6), new("Select", PadSlotKind.Pill, 25, 16, 8, 4), new("Start", PadSlotKind.Pill, 36, 16, 8, 4),
         Face("B", 52.5f, 13), Face("A", 64.5f, 13)],
        24, 4);

    /// <summary>Super Famicom colours for the face buttons, red replaced by magenta (red is the slowdown mark's alone).</summary>
    public const uint SnesA = Branding.Theme.Magenta, SnesB = Branding.Theme.Amber, SnesX = 0xFF5B8CFF, SnesY = Branding.Theme.Green;

    /// <summary>The Super NES pad: L and R on top, a capsule with the d-pad, Select and Start, and the X / Y / A / B diamond.</summary>
    public static readonly InputDisplayShape SuperNes = new("Super NES", 86, 42,
        [new(PadPartKind.Capsule, 17, 26, 69, 26, 32), new(PadPartKind.Cross, 17, 26, 6, 0)],
        [new("L", PadSlotKind.Tab, 5, 0, 20, 9, "L"), new("R", PadSlotKind.Tab, 61, 0, 20, 9, "R"),
         .. DPad(17, 26, 6), new("Select", PadSlotKind.Pill, 34, 28, 8, 4), new("Start", PadSlotKind.Pill, 45, 28, 8, 4),
         Face("X", 69, 17, SnesX), Face("Y", 60, 26, SnesY), Face("A", 78, 26, SnesA), Face("B", 69, 35, SnesB)],
        37, 14);

    /// <summary>The Game Boy (and Color): d-pad, B and A on a slant, Select and Start below.</summary>
    public static readonly InputDisplayShape GameBoy = new("Game Boy", 60, 34,
        [new(PadPartKind.Case, 0, 0, 60, 34), new(PadPartKind.Cross, 13, 13, 6, 0)],
        [.. DPad(13, 13, 6), Face("B", 38, 17), Face("A", 50, 11), new("Select", PadSlotKind.Pill, 18, 27, 8, 4), new("Start", PadSlotKind.Pill, 30, 27, 8, 4)]);

    /// <summary>The Game Boy Advance: a wide capsule with a screen between the d-pad and A / B, L and R on top, Select and Start
    /// under the screen.</summary>
    public static readonly InputDisplayShape GameBoyAdvance = new("Game Boy Advance", 78, 42,
        [new(PadPartKind.Capsule, 17, 26, 61, 26, 32), new(PadPartKind.Screen, 28, 14, 22, 14), new(PadPartKind.Cross, 16, 26, 6, 0)],
        [new("L", PadSlotKind.Tab, 3, 0, 20, 9, "L"), new("R", PadSlotKind.Tab, 55, 0, 20, 9, "R"),
         .. DPad(16, 26, 6), Face("B", 56, 30), Face("A", 67, 23),
         new("Select", PadSlotKind.Pill, 29, 32, 8, 4), new("Start", PadSlotKind.Pill, 41, 32, 8, 4)]);

    /// <summary>The Master System / SG-1000 pad: a rectangle with the d-pad and the 1 and 2 buttons; the console's Pause as a pill
    /// in the middle.</summary>
    public static readonly InputDisplayShape MasterSystem = new("Master System", 66, 26,
        [new(PadPartKind.Case, 0, 0, 66, 26), new(PadPartKind.Cross, 13, 13, 6, 0)],
        [.. DPad(13, 13, 6), new("Pause", PadSlotKind.Pill, 27, 16, 10, 4), Face("1", 46.5f, 13), Face("2", 58.5f, 13)],
        24, 4);

    /// <summary>The Game Gear: a wide capsule with a screen between the d-pad and 1 / 2, Start above the buttons.</summary>
    public static readonly InputDisplayShape GameGear = new("Game Gear", 80, 34,
        [new(PadPartKind.Capsule, 17, 17, 63, 17, 34), new(PadPartKind.Screen, 28, 6, 24, 20), new(PadPartKind.Cross, 15, 18, 6, 0)],
        [.. DPad(15, 18, 6), new("Start", PadSlotKind.Pill, 58, 5, 9, 4), Face("1", 60, 21), Face("2", 71, 17)]);

    /// <summary>The Mega Drive six-button pad: a wide rounded body with the d-pad, Start in the middle, the X / Y / Z row
    /// above the A / B / C row (slanted a little, as the pad has them), Mode as a tab on the top right.</summary>
    public static readonly InputDisplayShape MegaDrive = new("Mega Drive", 88, 48,
        [new(PadPartKind.Capsule, 18, 29, 70, 29, 36), new(PadPartKind.Cross, 17, 29, 6, 0)],
        [new("Mode", PadSlotKind.Tab, 62, 0, 16, 9, "M"),
         .. DPad(17, 29, 6), new("Start", PadSlotKind.Pill, 33, 32, 10, 4),
         Face("X", 54, 20, 0, 5.4f), Face("Y", 65, 19, 0, 5.4f), Face("Z", 76, 18, 0, 5.4f),
         Face("A", 53, 34), Face("B", 65, 32.5f), Face("C", 77, 31)],
        34, 19);

    /// <summary>The PC Engine pad (with the six-button pad's extra row): a flat rectangle with the d-pad, Select and Run in the
    /// middle under the two turbo switches, III / II / I on the bottom row and IV / V / VI above them (numbered 1-6 in the
    /// circles: the roman numerals do not fit).</summary>
    public static readonly InputDisplayShape PcEngine = new("PC Engine", 94, 38,
        [new(PadPartKind.Case, 0, 0, 94, 38), new(PadPartKind.Cross, 13, 21, 6, 0)],
        [.. DPad(13, 21, 6), new("Turbo II", PadSlotKind.Tab, 26, 12, 14, 9, "T2"), new("Turbo I", PadSlotKind.Tab, 42, 12, 14, 9, "T1"),
         new("Select", PadSlotKind.Pill, 28, 28, 9, 4), new("Run", PadSlotKind.Pill, 43, 28, 9, 4),
         Face("IV", 63, 12, 0, 5.4f, "4"), Face("V", 75, 12, 0, 5.4f, "5"), Face("VI", 87, 12, 0, 5.4f, "6"),
         Face("III", 63, 28, 0, 5.4f, "3"), Face("II", 75, 28, 0, 5.4f, "2"), Face("I", 87, 28, 0, 5.4f, "1")],
        27, 2);

    /// <summary>A drawing described elsewhere (a plugin platform's <c>ControllerDrawing</c>).</summary>
    public static InputDisplayShape Custom(string name, float width, float height, PadPart[] parts, PadSlot[] slots, float labelX = float.NaN, float labelY = float.NaN) =>
        new(name, Math.Clamp(width, 1, 400), Math.Clamp(height, 1, 400), parts, slots, labelX, labelY);

    /// <summary>The drawing for a system, or null (any other system's buttons are drawn as a row of labelled pills).</summary>
    public static InputDisplayShape? For(ConsoleSystem system) => system switch
    {
        ConsoleSystem.Nes => Nes,
        ConsoleSystem.SuperNes => SuperNes,
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor => GameBoy,
        ConsoleSystem.GameBoyAdvance => GameBoyAdvance,
        ConsoleSystem.Sg1000 or ConsoleSystem.MasterSystem => MasterSystem,
        ConsoleSystem.GameGear => GameGear,
        ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X => MegaDrive,
        ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd => PcEngine,
        _ => Platforms.Find(system)?.Drawing,
    };

    /// <summary>Every drawing (tests).</summary>
    public static IReadOnlyList<InputDisplayShape> All => [Nes, SuperNes, GameBoy, GameBoyAdvance, MasterSystem, GameGear, MegaDrive, PcEngine];
}
