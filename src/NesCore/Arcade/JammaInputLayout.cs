using NesCore.Systems;

namespace NesCore.Arcade;

/// <summary>
/// The JAMMA harness as an input frame, for arcade cores: four players, each an 8-way stick and six buttons (the CPS kick
/// harness's three punches and three kicks) and a Start, two bytes per player at bytes 0-7 (bit 0-3 Up, Down, Left, Right,
/// 4-9 buttons 1-6, 10 Start); the panel byte (<see cref="ArcadePanel"/>: four coins, Service, Test, Tilt) at byte 8; the reset /
/// power flags at byte 11 with the NES's values. Netplay: player k's pad 1 becomes player k+1, as for the consoles; the
/// host's panel counts (a joiner's coin is the host's to drop).
/// The apps bind the buttons on the Super NES rows (button 1-3 on Y, X, L; 4-6 on B, A, R: the CPS layout, punches above kicks),
/// Start on Start; a 4-way restrictor (<see cref="Restrict4Way"/>) is the player's choice per game (Settings &gt; Input, "4-way
/// joystick (arcade)": the apps restrict every player's stick before the frame is made, so movies and netplay carry what the
/// game saw).
/// <para>Cabinets with other controls (<see cref="Extra"/>) take them from fixed places in the frame's tail, the same for every
/// arcade core: per player a spinner or dial (<see cref="InputDeviceKind.Dial"/>, bytes 12-19), a trackball (bytes 20-31) and
/// three axes (bytes 32-55: an analog stick's X and Y, then a pedal or throttle).</para>
/// </summary>
public class JammaInputLayout : InputLayout
{
    public const ushort Up = 0x001, Down = 0x002, Left = 0x004, Right = 0x008, Button1 = 0x010, Button2 = 0x020, Button3 = 0x040,
        Button4 = 0x080, Button5 = 0x100, Button6 = 0x200, Start = 0x400;

    /// <summary>The frame byte of the panel.</summary>
    public const int PanelByte = 8;
    /// <summary>The frame byte of the reset / power flags.</summary>
    public const int FlagsByte = 11;

    static readonly string[] Buttons = ["Up", "Down", "Left", "Right", "Button 1", "Button 2", "Button 3", "Button 4", "Button 5", "Button 6", "Start"];

    /// <summary>A harness of <paramref name="players"/> (1-4) players with <paramref name="buttons"/> (1-6) buttons each and
    /// <paramref name="coins"/> coin slots.</summary>
    public JammaInputLayout(int players = 4, int buttons = 6, int coins = 4, bool test = true, bool tilt = true, IReadOnlyList<InputDeviceSlot>? extras = null)
        : base(MakePorts(players, buttons), FlagsByte, PortInput.FlagReset, PortInput.FlagPower, [.. ArcadePanel.Controls(PanelByte, coins, test, tilt)], null, extras) { }

    /// <summary>An arcade cabinet's control besides the stick and buttons.</summary>
    public enum ExtraControl
    {
        /// <summary>A spinner or dial (relative turns; Tempest, Arkanoid).</summary>
        Spinner,
        /// <summary>A trackball (Missile Command, Marble Madness).</summary>
        Trackball,
        /// <summary>An analog stick's X (0 left, 128 centre, 255 right).</summary>
        StickX,
        /// <summary>An analog stick's Y (0 up, 128 centre, 255 down).</summary>
        StickY,
        /// <summary>A pedal, throttle or steering wheel (0-255).</summary>
        Pedal,
    }

    /// <summary>Frame bytes of the extras' places (<see cref="Extra"/>).</summary>
    public const int SpinnerBytes = 12, TrackballBytes = 20, AxisBytes = 32;

    /// <summary>The slot of player <paramref name="player"/>'s (0-3) <paramref name="control"/>, at its fixed place.</summary>
    public static InputDeviceSlot Extra(ExtraControl control, int player)
    {
        int p = Math.Clamp(player, 0, 3);
        string who = " (player " + (p + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
        return control switch
        {
            ExtraControl.Spinner => new("Spinner" + who, InputDeviceKind.Dial, p, SpinnerBytes + p * 2),
            ExtraControl.Trackball => new("Trackball" + who, InputDeviceKind.Trackball, p, TrackballBytes + p * 3),
            ExtraControl.StickX => new("Stick X" + who, InputDeviceKind.Axis, p, AxisBytes + p * 6),
            ExtraControl.StickY => new("Stick Y" + who, InputDeviceKind.Axis, p, AxisBytes + p * 6 + 2),
            _ => new("Pedal" + who, InputDeviceKind.Axis, p, AxisBytes + p * 6 + 4),
        };
    }

    /// <summary>Every player's stick in <paramref name="frame"/> through the 4-way restrictor; <paramref name="previous"/> holds each
    /// player's restricted directions of the last frame and is updated.</summary>
    public void RestrictSticks(ref InputFrame frame, Span<int> previous)
    {
        for (int p = 0; p < Ports.Count && p < previous.Length; p++)
        {
            int bits = (int)GetButtons(frame, p);
            int r = Restrict4Way(bits, previous[p]);
            previous[p] = r & 0xF; // the directions it let through
            SetButtons(ref frame, p, (uint)r);
        }
    }

    static InputPort[] MakePorts(int players, int buttons)
    {
        players = Math.Clamp(players, 1, 4);
        // a cabinet with fewer buttons leaves the others unread; Start keeps its bit (10)
        var names = (string[])Buttons.Clone();
        for (int b = Math.Clamp(buttons, 1, 6); b < 6; b++) names[4 + b] = "-";
        var p = new InputPort[players];
        for (int i = 0; i < players; i++) p[i] = new InputPort("Player " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), names, i * 2, 2);
        return p;
    }

    /// <summary>
    /// A 4-way restrictor on an 8-way stick's bits: a diagonal keeps only the direction pressed last (the one not in
    /// <paramref name="previous"/>, the restricted bits of the last frame), as a gate that lets the stick slide along one axis at a
    /// time. Up + Down or Left + Right (a keyboard can) keep the vertical / horizontal one pressed last too.
    /// </summary>
    public static int Restrict4Way(int bits, int previous)
    {
        int dirs = bits & 0xF, rest = bits & ~0xF;
        if (dirs == 0 || (dirs & (dirs - 1)) == 0) return bits; // nothing or one direction
        int kept = dirs & previous & 0xF;
        int pick = kept != 0 && (kept & (kept - 1)) == 0 ? kept : 0;
        if (pick == 0)
        {
            // the stick is newly on a diagonal: the newest direction wins; with none newer, vertical first
            int fresh = dirs & ~previous;
            int from = fresh != 0 ? fresh : dirs;
            pick = (from & (Up | Down)) != 0 ? from & (Up | Down) & -(from & (Up | Down)) : from & -from;
        }
        else
        {
            // held on one axis and another direction joins: the newcomer takes over (the gate slides to it)
            int fresh = dirs & ~previous;
            if (fresh != 0) pick = fresh & -fresh;
        }
        return rest | pick;
    }
}
