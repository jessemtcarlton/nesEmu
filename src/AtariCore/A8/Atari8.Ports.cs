using NesCore;
using NesCore.Systems;

namespace AtariCore;

// What the joystick ports hold besides a joystick (the frame's plugs): a pair of paddles or a Trak-Ball (CX-80). Paddles (the
// Atari 400/800 Operating System manual and De Re Atari, "game controllers"): paddle 2n and 2n+1 on port n+1's POT lines, which
// POKEY reads as 1 (fully clockwise) to 228 (fully anticlockwise); their triggers on the port's left (the first paddle) and right
// (the second) lines. The 800 has four ports (eight paddles), the XL / XE two (four paddles; ports 3 and 4 read nothing). The
// Trak-Ball in its joystick and trackball modes: AtariTrackball.
public sealed partial class Atari8
{
    /// <summary>A port's choices.</summary>
    public const int PortJoystick = 0, PortPaddles = 1, PortTrackballJoystick = 2, PortTrackball = 3;

    static readonly string[] PortChoices = ["Joystick", "Paddles", "Trak-Ball (joystick mode)", "Trak-Ball"];

    /// <summary>The frame bytes of the plugs (ports 1 and 2 in byte 21, 3 and 4 in byte 22), after the keyboard's nine bytes.</summary>
    public const int PlugByte = 21;

    /// <summary>The four ports' choices.</summary>
    public static readonly InputPlug[] PortPlugs =
    [
        new("Port 1", PortChoices, PlugByte, 0), new("Port 2", PortChoices, PlugByte, 4),
        new("Port 3", PortChoices, PlugByte + 1, 0), new("Port 4", PortChoices, PlugByte + 1, 4),
    ];

    /// <summary>The eight paddles (player n+1 turns paddle n; bytes 23-38) and the four Trak-Balls (port n's is player n+1's;
    /// bytes 39-50).</summary>
    public static readonly InputDeviceSlot[] DeviceSlots = MakeSlots();

    static InputDeviceSlot[] MakeSlots()
    {
        var list = new List<InputDeviceSlot>();
        for (int i = 0; i < 8; i++)
            list.Add(new($"Paddle {i + 1}", InputDeviceKind.Axis, i, 23 + i * 2, i / 2, 1 << PortPaddles));
        for (int p = 0; p < 4; p++)
            list.Add(new($"Trak-Ball (port {p + 1})", InputDeviceKind.Trackball, p, 39 + p * 3, p, 1 << PortTrackballJoystick | 1 << PortTrackball));
        return [.. list];
    }

    /// <summary>A paddle slot of the frame (0-7).</summary>
    public static InputDeviceSlot PaddleSlot(int paddle) => DeviceSlots[paddle];
    /// <summary>A port's Trak-Ball slot (0-3).</summary>
    public static InputDeviceSlot TrackballSlot(int port) => DeviceSlots[8 + port];

    /// <summary>What each port holds this frame.</summary>
    [NonState] readonly int[] _ports = new int[4];
    /// <summary>The paddles' positions (frame values) and buttons.</summary>
    [NonState] readonly byte[] _paddle = new byte[8];
    [NonState] readonly bool[] _paddleButton = new bool[8];
    [NonState] readonly bool[] _ballButton = new bool[4];
    /// <summary>The Trak-Balls: the counts rolled before this frame, the movement of this frame, the directions they roll.</summary>
    public readonly int[] BallX = new int[4], BallY = new int[4], BallDx = new int[4], BallDy = new int[4];
    public readonly bool[] BallRight = [true, true, true, true], BallDown = [true, true, true, true];

    /// <summary>A paddle's POKEY count from its frame position (0 anticlockwise .. 255 clockwise): 228 down to 1.</summary>
    public static byte PaddlePot(int position) => (byte)(228 - Math.Clamp(position, 0, 255) * 227 / 255);

    /// <summary>What port <paramref name="port"/> holds (<see cref="PortJoystick"/> ...).</summary>
    public int PortDevice(int port) => (uint)port < 4 ? _ports[port] : PortJoystick;

    int Ports => XlLike ? 2 : 4;

    void ApplyPorts(in InputFrame frame)
    {
        for (int p = 0; p < 4; p++)
        {
            _ports[p] = p < Ports ? PortPlugs[p].Read(frame) : PortJoystick;
            // the last frame's movement is rolled; this frame's starts
            BallX[p] += BallDx[p]; BallY[p] += BallDy[p];
            BallDx[p] = BallDy[p] = 0;
            switch (_ports[p])
            {
                case PortPaddles:
                    for (int k = 0; k < 2; k++)
                    {
                        var s = PaddleSlot(p * 2 + k);
                        _paddle[p * 2 + k] = (byte)s.Value(frame);
                        _paddleButton[p * 2 + k] = (s.Buttons(frame) & InputDeviceSlot.MouseLeft) != 0;
                    }
                    break;
                case PortTrackball or PortTrackballJoystick:
                {
                    var s = TrackballSlot(p);
                    var (dx, dy) = s.Motion(frame);
                    BallDx[p] = dx; BallDy[p] = dy;
                    if (dx != 0) BallRight[p] = dx > 0;
                    if (dy != 0) BallDown[p] = dy > 0;
                    _ballButton[p] = (s.Buttons(frame) & InputDeviceSlot.MouseLeft) != 0;
                    break;
                }
            }
        }
    }

    /// <summary>The ports' lines from their devices (after the joysticks').</summary>
    void DerivePorts()
    {
        for (int p = 0; p < 4; p++)
        {
            switch (_ports[p])
            {
                case PortPaddles:
                    for (int k = 0; k < 2; k++) Pokey.Pot[p * 2 + k] = PaddlePot(_paddle[p * 2 + k]);
                    Stick[p] = (byte)((_paddleButton[p * 2] ? 4 : 0) | (_paddleButton[p * 2 + 1] ? 8 : 0));
                    if (p < 2) Gtia.Trigger[p] = false;
                    break;
                case PortTrackballJoystick:
                    Stick[p] = (byte)AtariTrackball.JoystickBits(BallDx[p], BallDy[p]);
                    if (p < 2) Gtia.Trigger[p] = _ballButton[p];
                    break;
                case PortTrackball:
                    TrackballLines(p);
                    if (p < 2) Gtia.Trigger[p] = _ballButton[p];
                    break;
            }
        }
    }

    void TrackballLines(int p) => Stick[p] = (byte)AtariTrackball.NativeBits(
        AtariTrackball.Progress(BallX[p], BallDx[p], Line, Lines), BallRight[p],
        AtariTrackball.Progress(BallY[p], BallDy[p], Line, Lines), BallDown[p]);

    /// <summary>Each line: a Trak-Ball in trackball mode moves its lines on.</summary>
    void TrackballLine()
    {
        for (int p = 0; p < 4; p++) if (_ports[p] == PortTrackball) TrackballLines(p);
    }
}
