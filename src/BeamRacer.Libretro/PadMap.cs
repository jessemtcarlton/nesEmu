using BeamRacer.Libretro.Abi;
using BeamRacer.Sdk;
using NesCore.Systems;

namespace BeamRacer.Libretro;

/// <summary>
/// Where each RetroPad button lands on a BeamRacer port: for every RetroPad id the port's button mask, found by the names in the
/// core's <see cref="InputPort"/> (plugin platforms: by each button's <see cref="StandardButton"/> role). The RetroPad is laid
/// out like a Super NES pad (B bottom, A right, Y left, X top), so the NES, Game Boy, GBA and Super NES keep their own names; the
/// others follow the usual libretro conventions (Mega Drive A / B / C on Y / B / A; PC Engine I / II on A / B; Master System 1 / 2
/// on B / A). The right analog stick drives a second d-pad where the console has one (the Virtual Boy's).
/// </summary>
public sealed class PadMap
{
    /// <summary>The port's mask for each RetroPad id (<see cref="RetroDevice.B"/> .. <see cref="RetroDevice.R3"/>).</summary>
    public uint[] Buttons { get; } = new uint[16];
    /// <summary>Up, down, left, right of the right analog stick (0 when the console has no second d-pad).</summary>
    public uint[] RightStick { get; } = new uint[4];
    /// <summary>The core's stick Y is up-positive (the Nintendo 64's): the RetroPad's (down-positive) is negated.</summary>
    public bool UpPositive { get; private set; }
    /// <summary>Up, down, left, right of the d-pad, which the left analog stick also drives.</summary>
    public uint[] Dpad { get; } = new uint[4];
    /// <summary>The port's analog stick axes (left X, Y, right X, Y; an entry is null when the port lacks it), or null when the
    /// port has none: then the left stick drives the d-pad (<see cref="Dpad"/>).</summary>
    public InputControl?[]? Sticks { get; private set; }
    /// <summary>The port's button name of each RetroPad id ("" for none), for the input descriptors.</summary>
    public string[] Names { get; } = Enumerable.Repeat("", 16).ToArray();

    /// <summary>The RetroPad names a console's buttons are known by, by RetroPad id; null entries keep the RetroPad's own name.</summary>
    static string?[]? Renames(ConsoleSystem s, string? platformId)
    {
        // order: B, Y, Select, Start, Up, Down, Left, Right, A, X, L, R, L2, R2, L3, R3
        return s switch
        {
            ConsoleSystem.Sg1000 or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear =>
                ["1", "", "", "Pause|Start", null, null, null, null, "2", "", "", "", "", "", "", ""],
            ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X or ConsoleSystem.SegaCd =>
                ["B", "A", "Mode", "Start", null, null, null, null, "C", "Y", "X", "Z", "", "", "", ""],
            ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd =>
                ["II", "III", "Select", "Run", null, null, null, null, "I", "IV", "V", "VI", "", "", "", ""],
            ConsoleSystem.PlayStation =>
                ["Cross", "Square", "Select", "Start", null, null, null, null, "Circle", "Triangle", "L1", "R1", "L2", "R2", "L3", "R3"],
            ConsoleSystem.Saturn => // as the Mega Drive's A / B / C and X / Y / Z, the triggers L / R
                ["B", "A", "", "Start", null, null, null, null, "C", "Y", "X", "Z", "L", "R", "", ""],
            ConsoleSystem.Nintendo64 => // the C buttons are the right stick (RightStick), the stick the left one
                ["A", "B", "", "Start", null, null, null, null, "", "", "L", "R", "Z", "", "", ""],
            ConsoleSystem.VirtualBoy =>
                ["B", "", "Select", "Start", "Left Up", "Left Down", "Left Left", "Left Right", "A", "", "L", "R", "", "", "", ""],
            ConsoleSystem.PokemonMini =>
                ["B", "", "C", "Power", null, null, null, null, "A", "", "Shake", "C", "", "", "", ""],
            ConsoleSystem.GameAndWatch =>
                ["Time", "Alarm", "Game B", "Game A", null, null, null, null, "Action", "", "", "", "", "", "", ""],
            ConsoleSystem.Vic20 or ConsoleSystem.Commodore64 =>
                ["Fire", "", "Space", "Return", null, null, null, null, "Fire 2", "", "", "", "", "", "", ""],
            ConsoleSystem.Msx or ConsoleSystem.Msx2 =>
                ["Trigger A", "", "Space", "Return", null, null, null, null, "Trigger B", "", "", "", "", "", "", ""],
            _ when platformId != null => null, // plugin platforms: by role
            _ => ["B", "Y", "Select", "Start", null, null, null, null, "A", "X", "L", "R", "", "", "", ""],
        };
    }

    /// <summary>The map of one port of a core.</summary>
    public static PadMap For(IConsoleCore core, int port)
    {
        ArgumentNullException.ThrowIfNull(core);
        var map = new PadMap();
        var ports = core.Input.Ports;
        if ((uint)port >= (uint)ports.Count) return map;
        var names = ports[port].Buttons;
        uint Bit(string alternatives)
        {
            foreach (var alt in alternatives.Split('|'))
                for (int b = 0; b < names.Count; b++)
                    if (names[b].Equals(alt, StringComparison.OrdinalIgnoreCase)) return 1u << b;
            return 0;
        }
        string? platformId = Platforms.Find(core.System) is { IsBuiltIn: false } e ? e.Id : null;
        var renames = Renames(core.System, platformId);
        if (renames == null && platformId != null && Platforms.Find(core.System)!.Platform is { } platform && port < platform.Info.Input.Ports.Count)
        {
            var spec = platform.Info.Input.Ports[port].Buttons;
            for (int b = 0; b < spec.Count; b++)
            {
                int id = spec[b].Role switch
                {
                    StandardButton.Up => 4, StandardButton.Down => 5, StandardButton.Left => 6, StandardButton.Right => 7,
                    StandardButton.A => 8, StandardButton.B => 0, StandardButton.X => 9, StandardButton.Y => 1, StandardButton.L => 10,
                    StandardButton.R => 11, StandardButton.Select => 2, StandardButton.Start => 3, _ => -1,
                };
                if (id < 0 || map.Buttons[id] != 0) continue;
                map.Buttons[id] = 1u << b;
                map.Names[id] = spec[b].Name;
            }
        }
        else if (renames != null)
        {
            for (int id = 0; id < 16; id++)
            {
                string? name = renames[id] ?? RetroDevice.ButtonNames[id];
                if (name.Length == 0) continue;
                map.Buttons[id] = Bit(name);
                if (map.Buttons[id] != 0) map.Names[id] = names[System.Numerics.BitOperations.TrailingZeroCount(map.Buttons[id])];
            }
        }
        for (int d = 0; d < 4; d++) map.Dpad[d] = map.Buttons[RetroDevice.Up + d];
        if (core.System == ConsoleSystem.VirtualBoy)
            for (int d = 0; d < 4; d++) map.RightStick[d] = Bit(new[] { "Right Up", "Right Down", "Right Left", "Right Right" }[d]);
        if (core.System == ConsoleSystem.Nintendo64)
            for (int d = 0; d < 4; d++) map.RightStick[d] = Bit(new[] { "C Up", "C Down", "C Left", "C Right" }[d]);
        // analog sticks the core describes for this port ("Left stick X" ... "Right stick Y" of the port's device; the Nintendo 64's
        // one stick, "Stick X" / "Stick Y", is the left stick, its Y up-positive)
        bool n64 = core.System == ConsoleSystem.Nintendo64;
        map.UpPositive = n64;
        string[] axes = n64 ? ["Stick X", "Stick Y", "", ""] : ["Left stick X", "Left stick Y", "Right stick X", "Right stick Y"];
        var sticks = new InputControl?[4];
        for (int a = 0; a < 4; a++)
            sticks[a] = core.Input.Controls.FirstOrDefault(c => c.Kind == InputControlKind.Axis && c.Device == ports[port].Name && c.Name == axes[a]);
        if (sticks.Any(s => s != null)) map.Sticks = sticks;
        return map;
    }

    /// <summary>The port mask of a RetroPad bitmask (bit n = RetroPad id n).</summary>
    public uint Translate(uint retroPad)
    {
        uint m = 0;
        for (int id = 0; id < 16; id++)
            if ((retroPad & (1u << id)) != 0) m |= Buttons[id];
        return m;
    }
}
