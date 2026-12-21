using NesCore;
using NesCore.Systems;

namespace GwCore;

/// <summary>
/// The Game &amp; Watch's input frame: the unit's buttons at bytes 0-1 (bit 0..8 = Left, Right, Up, Down, Game A, Game B, Time,
/// Alarm, Action), reset / power at byte 11 with the NES's bit values. Which input line of the chip each button drives is
/// <see cref="GwKeyMap"/>'s business; the ACL (all clear) button on the unit is the host's reset.
/// </summary>
public sealed class GwInputLayout : InputLayout
{
    /// <summary>The button names, bit 0 first.</summary>
    public static readonly string[] Buttons = ["Left", "Right", "Up", "Down", "Game A", "Game B", "Time", "Alarm", "Action"];

    /// <summary>Bits of the port's mask (<see cref="Buttons"/> order).</summary>
    public const int Left = 1, Right = 2, Up = 4, Down = 8, GameA = 0x10, GameB = 0x20, Time = 0x40, Alarm = 0x80, Action = 0x100;

    /// <summary>Frame byte of the reset / power flags.</summary>
    public const int FlagsByte = 11;

    /// <summary>The one instance.</summary>
    public static readonly GwInputLayout Instance = new();

    GwInputLayout() : base([new InputPort("Game & Watch", Buttons, 0, 2)], FlagsByte, PortInput.FlagReset, PortInput.FlagPower) { }
}
