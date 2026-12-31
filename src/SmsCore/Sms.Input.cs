
namespace SmsCore;

// Controller ports A and B (I/O ports DCh / DDh), the Pause button (NMI) and the Light Phaser (SMS Power "Controller port",
// "Light Phaser", "Region detection").
public sealed partial class Sms
{
    public const byte ButtonUp = 0x01, ButtonDown = 0x02, ButtonLeft = 0x04, ButtonRight = 0x08, Button1 = 0x10, Button2 = 0x20;
    /// <summary>Pad 1 only: Pause on the Master System and SG-1000 (NMI), Start on the Game Gear.</summary>
    public const byte ButtonStart = 0x40;

    /// <summary>Buttons held per port, the bits above.</summary>
    readonly byte[] _pad = new byte[2];
    bool _pausePrev;
    bool _polled;

    /// <summary>Light Phaser on port A: plugged in, aim in picture pixels (valid when <see cref="_phaserAim"/>), trigger.</summary>
    bool _phaserOn, _phaserAim, _phaserTrigger;
    int _phaserX, _phaserY;
    /// <summary>The line the phaser last saw light on (the H counter latches once per line, on the dark-to-light edge).</summary>
    int _phaserLatchedLine = -1;

    /// <summary>The last frame never read a controller (lag frame).</summary>
    public bool LagFrame => !_polled;

    /// <summary>Sets the buttons of port 0 or 1. Pause / Start (port 0 bit 6) raises the NMI when it goes down on the Master
    /// System and SG-1000.</summary>
    public void SetButtons(int port, byte buttons)
    {
        if ((uint)port > 1) return;
        _pad[port] = buttons;
        if (port != 0) return;
        bool pause = (buttons & ButtonStart) != 0;
        if (pause && !_pausePrev && Model != SmsModel.GameGear) Cpu.NmiPending = true;
        _pausePrev = pause;
    }

    public byte GetButtons(int port) => (uint)port < 2 ? _pad[port] : (byte)0;

    /// <summary>A Light Phaser is plugged into port A (the last frame's input said so).</summary>
    public bool PhaserConnected => _phaserOn;

    /// <summary>Port A gets a Light Phaser instead of a pad: aimed at (<paramref name="x"/>, <paramref name="y"/>) in picture
    /// pixels when <paramref name="aimed"/>, with the trigger (TL) held or not.</summary>
    public void SetPhaser(bool connected, bool aimed, int x, int y, bool trigger)
    {
        _phaserOn = connected;
        _phaserAim = aimed;
        _phaserX = Math.Clamp(x, 0, 255);
        _phaserY = Math.Clamp(y, 0, 255);
        _phaserTrigger = trigger;
    }

    /// <summary>Port DCh: pad 1 Up, Down, Left, Right, TL (button 1), TR (button 2), pad 2 Up, Down; active low.</summary>
    byte ReadPortA()
    {
        _polled = true;
        int a = PortLines(0), b = PortLines(1);
        int v = a & 0x3F | (b & 0x03) << 6;
        // a TR line set as an output reads back what the I/O chip drives on it
        if (Model != SmsModel.Sg1000 && (_ioControl & 0x01) == 0) v = (v & ~0x20) | ((_ioControl & 0x10) << 1);
        return (byte)v;
    }

    /// <summary>Port DDh: pad 2 Left, Right, TL, TR; reset button (bit 4, not fitted: 1); bit 5 1; TH of ports A and B (bits 6,
    /// 7). An output TH reads back the driven level on export consoles and as unconnected (1) on Japanese ones.</summary>
    byte ReadPortB()
    {
        _polled = true;
        int v = PortLines(1) >> 2 & 0x0F;
        v |= 0x30;
        bool thA = true, thB = true;
        if (_phaserOn && PhaserSeesLight()) thA = false;
        if (Model != SmsModel.Sg1000)
        {
            if ((_ioControl & 0x02) == 0) thA = Japanese || (_ioControl & 0x20) != 0;
            if ((_ioControl & 0x08) == 0) thB = Japanese || (_ioControl & 0x80) != 0;
            if ((_ioControl & 0x04) == 0) v = (v & ~0x08) | ((_ioControl & 0x40) >> 3);
        }
        if (thA) v |= 0x40;
        if (thB) v |= 0x80;
        return (byte)v;
    }

    /// <summary>The levels of a port's Up, Down, Left, Right, TL and TR lines (bits 0-5, 1 = high): a pad's buttons pull them
    /// low; the Light Phaser has only its trigger on TL; a Paddle Control drives its knob's nibble and TR (Sms.Paddle.cs).</summary>
    int PortLines(int port)
    {
        if (port == 0 && _phaserOn) return ~(_phaserTrigger ? Button1 : 0) & 0x3F;
        if (_portDevice[port] == PortPaddle) return PaddleLines(port);
        return ~_pad[port] & 0x3F;
    }

    /// <summary>The phaser's sensor sees a circle of about 8 pixels around its aim; it reads light when the beam is inside that
    /// circle on a bright part of the picture. The H counter latches when the sensor first sees light on a line.</summary>
    bool PhaserSeesLight()
    {
        if (!_phaserAim) return false;
        int line = Vdp.Line;
        if (line >= Vdp.PictureLines) return false;
        int dy = line - _phaserY;
        const int Radius = 8;
        if (dy < -Radius || dy > Radius) return false;
        int half = (int)Math.Sqrt(Radius * Radius - dy * dy);
        int left = _phaserX - half, right = _phaserX + half;
        int c = (int)Math.Min(Cpu.Cycles - _lineStartAt, CyclesPerLine - 1);
        int beam = -18 + c * 3 / 2;
        if (beam < Math.Max(0, left) || beam > Math.Min(255, right)) return false;
        uint px = Vdp.Screen[line * 256 + Math.Clamp(_phaserX, 0, 255)];
        int luma = (int)((px >> 16 & 0xFF) * 3 + (px >> 8 & 0xFF) * 6 + (px & 0xFF)) / 10;
        if (luma < 96) return false;
        if (_phaserLatchedLine != line)
        {
            _phaserLatchedLine = line;
            _hCounterLatch = (byte)(Math.Max(0, left) >> 1);
        }
        return true;
    }
}
