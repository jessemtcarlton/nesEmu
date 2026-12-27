using BeamRacer.Sdk;

namespace AtariCore;

/// <summary>The controller drawings of the Atari platforms (own designs in the app's style: shapes and labels only, no
/// logos).</summary>
public static class AtariDrawings
{
    /// <summary>The 2600 / 7800 joystick seen from above: a square base, the stick's four directions, the fire button in a top
    /// corner; the console's Select and Reset switches drawn under it.</summary>
    public static ControllerDrawing Joystick2600() => new(64, 52,
        [
            new DrawingPart(DrawingPartKind.Case, 0, 0, 52, 52, 6),
            new DrawingPart(DrawingPartKind.Cross, 28, 28, 8, 8),
        ],
        [
            new ButtonPlace("Up", ButtonShape.Arm, 24, 15, 8, 8), new ButtonPlace("Down", ButtonShape.Arm, 24, 33, 8, 8),
            new ButtonPlace("Left", ButtonShape.Arm, 15, 24, 8, 8), new ButtonPlace("Right", ButtonShape.Arm, 33, 24, 8, 8),
            new ButtonPlace("Fire", ButtonShape.Face, 4, 4, 10, 10, null, 0xFFC8402F),
            new ButtonPlace("Trigger", ButtonShape.Face, 40, 4, 8, 8, "T"),
            new ButtonPlace("Select", ButtonShape.Pill, 54, 16, 9, 4, "Sel"),
            new ButtonPlace("Reset", ButtonShape.Pill, 54, 28, 9, 4, "Rst"),
        ])
    {
        LabelX = 26, LabelY = 48,
    };

    /// <summary>The 7800's joystick: a handle with a button on each side of its base, the console's Select, Reset and Pause
    /// drawn beside it.</summary>
    public static ControllerDrawing Joystick7800() => new(70, 52,
        [
            new DrawingPart(DrawingPartKind.Case, 0, 8, 52, 40, 10),
            new DrawingPart(DrawingPartKind.Cross, 26, 28, 8, 8),
        ],
        [
            new ButtonPlace("Up", ButtonShape.Arm, 22, 15, 8, 8), new ButtonPlace("Down", ButtonShape.Arm, 22, 33, 8, 8),
            new ButtonPlace("Left", ButtonShape.Arm, 13, 24, 8, 8), new ButtonPlace("Right", ButtonShape.Arm, 31, 24, 8, 8),
            new ButtonPlace("Left button", ButtonShape.Face, 2, 34, 9, 9, "L", 0xFFC8402F),
            new ButtonPlace("Right button", ButtonShape.Face, 41, 34, 9, 9, "R", 0xFFC8402F),
            new ButtonPlace("Select", ButtonShape.Pill, 57, 10, 11, 4, "Sel"),
            new ButtonPlace("Reset", ButtonShape.Pill, 57, 22, 11, 4, "Rst"),
            new ButtonPlace("Pause", ButtonShape.Pill, 57, 34, 11, 4, "Pau"),
        ])
    {
        LabelX = 26, LabelY = 50,
    };

    /// <summary>The Lynx seen from the front: a wide case, the screen in the middle, the pad on the left, A and B on the right,
    /// Option 1 / Option 2 beside the screen and Pause under it.</summary>
    public static ControllerDrawing Lynx() => new(104, 44,
        [
            new DrawingPart(DrawingPartKind.Case, 0, 0, 104, 44, 14),
            new DrawingPart(DrawingPartKind.Screen, 33, 8, 38, 26, 2),
            new DrawingPart(DrawingPartKind.Cross, 14, 22, 8, 8),
        ],
        [
            new ButtonPlace("Up", ButtonShape.Arm, 10, 12, 8, 8), new ButtonPlace("Down", ButtonShape.Arm, 10, 28, 8, 8),
            new ButtonPlace("Left", ButtonShape.Arm, 2, 20, 8, 8), new ButtonPlace("Right", ButtonShape.Arm, 18, 20, 8, 8),
            new ButtonPlace("A", ButtonShape.Face, 84, 22, 9, 9, "A"), new ButtonPlace("B", ButtonShape.Face, 92, 12, 9, 9, "B"),
            new ButtonPlace("Option 1", ButtonShape.Pill, 74, 8, 8, 4, "1"), new ButtonPlace("Option 2", ButtonShape.Pill, 74, 30, 8, 4, "2"),
            new ButtonPlace("Pause", ButtonShape.Pill, 22, 34, 9, 4, "II"),
        ])
    {
        LabelX = 52, LabelY = 40,
    };

    /// <summary>The 5200 controller seen from the front: the stick in the upper half, a fire button on each side (top and
    /// bottom), Start / Pause / Reset across the middle and the twelve-key keypad below.</summary>
    public static ControllerDrawing Controller5200()
    {
        var places = new List<ButtonPlace>
        {
            new("Up", ButtonShape.Arm, 21, 6, 8, 8), new("Down", ButtonShape.Arm, 21, 22, 8, 8),
            new("Left", ButtonShape.Arm, 12, 14, 8, 8), new("Right", ButtonShape.Arm, 30, 14, 8, 8),
            new("Top button", ButtonShape.Face, 1, 8, 8, 8, "T", 0xFFC8402F), new("Bottom button", ButtonShape.Face, 1, 20, 8, 8, "B", 0xFFC8402F),
            new("Start", ButtonShape.Pill, 6, 34, 11, 4, "Sta"), new("Pause", ButtonShape.Pill, 20, 34, 11, 4, "Pau"),
            new("Reset", ButtonShape.Pill, 34, 34, 11, 4, "Rst"),
        };
        string[] keys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "*", "0", "#"];
        for (int k = 0; k < 12; k++) places.Add(new(keys[k], ButtonShape.Face, 10 + k % 3 * 11, 42 + k / 3 * 9, 8, 7, keys[k]));
        return new ControllerDrawing(50, 80,
            [
                new DrawingPart(DrawingPartKind.Case, 0, 0, 50, 80, 6),
                new DrawingPart(DrawingPartKind.Cross, 25, 18, 8, 8),
            ],
            places)
        {
            LabelX = 25, LabelY = 79,
        };
    }

    /// <summary>The Jaguar controller seen from the front: the pad on the left, C, B and A on the right, Pause and Option
    /// between them and the twelve-key keypad below.</summary>
    public static ControllerDrawing ControllerJaguar()
    {
        var places = new List<ButtonPlace>
        {
            new("Up", ButtonShape.Arm, 12, 6, 8, 8), new("Down", ButtonShape.Arm, 12, 22, 8, 8),
            new("Left", ButtonShape.Arm, 4, 14, 8, 8), new("Right", ButtonShape.Arm, 20, 14, 8, 8),
            new("C", ButtonShape.Face, 42, 18, 8, 8, "C", 0xFFC8402F), new("B", ButtonShape.Face, 50, 12, 8, 8, "B", 0xFFC8402F),
            new("A", ButtonShape.Face, 58, 6, 8, 8, "A", 0xFFC8402F),
            new("Pause", ButtonShape.Pill, 26, 30, 9, 4, "Pau"), new("Option", ButtonShape.Pill, 38, 30, 9, 4, "Opt"),
        };
        string[] keys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "*", "0", "#"];
        for (int k = 0; k < 12; k++) places.Add(new(keys[k], ButtonShape.Face, 20 + k % 3 * 11, 38 + k / 3 * 9, 8, 7, keys[k]));
        return new ControllerDrawing(70, 76,
            [
                new DrawingPart(DrawingPartKind.Case, 0, 0, 70, 76, 10),
                new DrawingPart(DrawingPartKind.Cross, 16, 18, 8, 8),
            ],
            places)
        {
            LabelX = 35, LabelY = 75,
        };
    }
}
