using NesCore;
using NesCore.Systems;

namespace SmsCore;

// The Paddle Control (HPD-200; SMS Power "Paddle"): an 8-bit knob position (0 fully anticlockwise, 255 fully clockwise) sent a
// nibble at a time on the Up, Down, Left and Right lines (bits 0-3, the line levels are the nibble's bits), its button wired as
// button 1 (TL). TR says which nibble is on the lines: 0 the low four bits, 1 the high four. The Japanese paddle's own clock
// toggles TR at a 50% duty (the page gives no frequency: here every 160 CPU cycles, about 11 kHz, unverified). On an export
// console the games drive TH as an output and wait for the paddle to answer: there TR follows TH and TH picks the nibble (TH 0
// the low nibble, as TR 0 is; the polarity is unverified), at once (the delay the page mentions is not modelled). The Sports
// Pad is not built: no public document gives its protocol (docs/cleanroom).
public sealed partial class Sms
{
    /// <summary>A port's choices (the frame's plugs, <see cref="SmsInputLayout.PlugList"/>).</summary>
    public const int PortPad = 0, PortPaddle = 1;

    /// <summary>CPU cycles between the Japanese paddle's TR toggles (unverified).</summary>
    public const int PaddleHalfPeriod = 160;

    [NonState] string? _fileName;

    /// <summary>Games made for the Paddle Control, by title (the list is from memory of the boxes, unverified).</summary>
    static readonly string[] PaddleGames = ["Alex Kidd BMX Trial", "Galactic Protector", "Megumi Rescue", "Woody Pop"];

    /// <summary>A paddle game asks for the Paddle Control in port A.</summary>
    public IReadOnlyList<int>? SuggestedPlugs()
    {
        if (Model == SmsModel.GameGear || _fileName == null) return null;
        string n = Path.GetFileName(_fileName);
        foreach (var g in PaddleGames) if (n.Contains(g, StringComparison.OrdinalIgnoreCase)) return [PortPaddle, -1];
        return null;
    }

    /// <summary>What ports A and B hold this frame.</summary>
    [NonState] readonly int[] _portDevice = new int[2];
    /// <summary>The paddles' positions and buttons this frame.</summary>
    [NonState] readonly byte[] _paddle = [128, 128];
    [NonState] readonly bool[] _paddleButton = new bool[2];

    /// <summary>What port <paramref name="port"/> holds (<see cref="PortPad"/> or <see cref="PortPaddle"/>).</summary>
    public int PortDevice(int port) => (uint)port < 2 ? _portDevice[port] : PortPad;

    void ApplyPorts(in InputFrame frame)
    {
        var layout = SmsInputLayout.MasterSystem;
        for (int p = 0; p < 2; p++)
        {
            _portDevice[p] = Model == SmsModel.GameGear ? PortPad : layout.Plugs[p].Read(frame);
            if (_portDevice[p] != PortPaddle) continue;
            var slot = SmsInputLayout.PaddleSlots[p];
            _paddle[p] = (byte)slot.Value(frame);
            _paddleButton[p] = (slot.Buttons(frame) & InputDeviceSlot.MouseLeft) != 0;
        }
    }

    /// <summary>The paddle answers TH (an export console drives it as an output).</summary>
    bool PaddleExportMode(int port) => Model != SmsModel.Sg1000 && !Japanese && (_ioControl >> (1 + port * 2) & 1) == 0;

    /// <summary>The paddle's TR level now.</summary>
    bool PaddleTr(int port) => PaddleExportMode(port)
        ? (_ioControl >> (5 + port * 2) & 1) != 0
        : (Cpu.Cycles / PaddleHalfPeriod & 1) != 0;

    /// <summary>A paddle's line levels (bits 0-3 the nibble TR selects, 4 TL = the button, active low, 5 TR).</summary>
    int PaddleLines(int port) => PaddleLines(_paddle[port], _paddleButton[port], PaddleTr(port));

    /// <summary>The lines of a paddle at <paramref name="position"/> with TR at <paramref name="tr"/>.</summary>
    public static int PaddleLines(int position, bool button, bool tr)
    {
        int nibble = tr ? position >> 4 & 0xF : position & 0xF;
        return nibble | (button ? 0 : 0x10) | (tr ? 0x20 : 0);
    }
}
