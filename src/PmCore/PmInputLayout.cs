using NesCore;
using NesCore.Systems;

namespace PmCore;

/// <summary>
/// The Pokémon Mini's input frame: one port at bytes 0-1 (bit 0..8 = A, B, C, Up, Down, Left, Right, Power, Shake; Shake is the
/// shock sensor: pressing it is one shake), reset / power at byte 11 with the NES's bit values.
/// </summary>
public sealed class PmInputLayout : InputLayout
{
    /// <summary>The button names, bit 0 first.</summary>
    public static readonly string[] Buttons = ["A", "B", "C", "Up", "Down", "Left", "Right", "Power", "Shake"];

    /// <summary>Bits of the port's mask (<see cref="Buttons"/> order; bits 0-7 are KEY_PAD's bits).</summary>
    public const int A = 1, B = 2, C = 4, Up = 8, Down = 0x10, Left = 0x20, Right = 0x40, Power = 0x80, Shake = 0x100;

    /// <summary>Frame byte of the reset / power flags.</summary>
    public const int FlagsByte = 11;

    /// <summary>The one instance.</summary>
    public static readonly PmInputLayout Instance = new();

    PmInputLayout() : base([new InputPort("Pokémon Mini", Buttons, 0, 2)], FlagsByte, PortInput.FlagReset, PortInput.FlagPower) { }
}
