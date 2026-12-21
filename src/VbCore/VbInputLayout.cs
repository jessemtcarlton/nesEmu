using NesCore;
using NesCore.Systems;

namespace VbCore;

/// <summary>
/// The Virtual Boy's input frame: the game pad at bytes 0-1 (bit 0..13 = Left Up, Left Down, Left Left, Left Right, Right Up,
/// Right Down, Right Left, Right Right, A, B, L, R, Start, Select; "Left" and "Right" are the pad's two D-pads), reset / power at
/// byte 11 with the NES's bit values.
/// </summary>
public sealed class VbInputLayout : InputLayout
{
    /// <summary>The button names, bit 0 first.</summary>
    public static readonly string[] Buttons =
        ["Left Up", "Left Down", "Left Left", "Left Right", "Right Up", "Right Down", "Right Left", "Right Right", "A", "B", "L", "R", "Start", "Select"];

    /// <summary>Bits of the port's mask (<see cref="Buttons"/> order).</summary>
    public const int LeftUp = 1, LeftDown = 2, LeftLeft = 4, LeftRight = 8, RightUp = 0x10, RightDown = 0x20, RightLeft = 0x40,
        RightRight = 0x80, A = 0x100, B = 0x200, L = 0x400, R = 0x800, Start = 0x1000, Select = 0x2000;

    /// <summary>Frame byte of the reset / power flags.</summary>
    public const int FlagsByte = 11;

    /// <summary>The one instance.</summary>
    public static readonly VbInputLayout Instance = new();

    VbInputLayout() : base([new InputPort("Game Pad", Buttons, 0, 2)], FlagsByte, PortInput.FlagReset, PortInput.FlagPower) { }
}
