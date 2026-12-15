namespace NesCore;

// Controller ports: $4016 (line 0) / $4017 (line 1). Device selection is a user setting (InputConfig, [NonState]);
// every device object always exists and its shift-register state is part of save states. The host feeds one PortInput per frame.
public sealed partial class Nes
{
    public readonly Arkanoid Arkanoid = new();
    public readonly Arkanoid ArkanoidFamicom = new();
    public readonly PowerPad PowerPad = new();
    public readonly FourScore FourScore;
    bool _mic;

    [NonState] InputConfig _inputConfig;
    /// <summary>The last block passed to <see cref="ApplyInput"/> (raw, before turbo expansion).</summary>
    [NonState] public PortInput LastInput;

    public InputConfig InputConfig { get => _inputConfig; set => _inputConfig = value; }

    /// <summary>Legacy helper: 0 = controllers on both ports, 1/2 = Zapper replaces the pad on that port.</summary>
    public int ZapperPort
    {
        get => _inputConfig.Port1 == PortDevice.Zapper ? 1 : _inputConfig.Port2 == PortDevice.Zapper ? 2 : 0;
        set
        {
            var c = _inputConfig;
            if (c.Port1 == PortDevice.Zapper) c.Port1 = PortDevice.Controller;
            if (c.Port2 == PortDevice.Zapper) c.Port2 = PortDevice.Controller;
            if (value == 1) c.Port1 = PortDevice.Zapper; else if (value == 2) c.Port2 = PortDevice.Zapper;
            c.FourScore = false;
            _inputConfig = c;
        }
    }

    IInputDevice PortDeviceFor(int line)
    {
        var d = line == 0 ? _inputConfig.Port1 : _inputConfig.Port2;
        return d switch
        {
            PortDevice.Zapper => Zapper,
            PortDevice.Arkanoid => Arkanoid,
            PortDevice.PowerPadA or PortDevice.PowerPadB => PowerPad,
            _ => Pads[line],
        };
    }

    /// <summary>Controller port reads ($4016/$4017, not peeks) since power-on: a frame without any is a "lag frame" (Lua emu.lagged).</summary>
    [NonState] public long PortReads;

    byte ReadPort(int line, bool peek)
    {
        if (!peek) PortReads++;
        byte v;
        if (_inputConfig.FourScore) v = FourScore.Read(line, peek);
        else
        {
            var d = PortDeviceFor(line);
            v = peek ? d.Peek() : d.Read();
        }
        switch (_inputConfig.Expansion)
        {
            case ExpansionDevice.Famicom4Player:
                { var p = Pads[2 + line]; v |= (byte)((peek ? p.Peek() : p.Read()) << 1 & 0x02); }
                break;
            case ExpansionDevice.ArkanoidFamicom:
                v |= ArkanoidFamicom.ReadExp(line, peek);
                break;
        }
        if (line == 0 && _mic) v |= 0x04;
        return (byte)(v & 0x1F);
    }

    void StrobePorts(byte value)
    {
        bool level = (value & 1) != 0;
        foreach (var p in Pads) p.Strobe(level);
        Zapper.Strobe(level);
        Arkanoid.Strobe(level);
        ArkanoidFamicom.Strobe(level);
        PowerPad.Strobe(level);
        FourScore.Strobe(level);
    }

    /// <summary>
    /// Applies one frame of host input to every device. Call once before each <see cref="RunFrame"/>.
    /// Deterministic: turbo is derived from the PPU frame counter, nothing else is read from the host.
    /// </summary>
    public void ApplyInput(in PortInput p)
    {
        LastInput = p;
        if (p.Has(PortInput.FlagPower)) PowerOn(); else if (p.Has(PortInput.FlagReset)) Reset();
        int period = p.TurboPeriod == 0 ? 4 : p.TurboPeriod;
        bool turboOn = (int)(Ppu.FrameCount % period) < (period + 1) / 2;
        for (int i = 0; i < 4; i++)
        {
            byte b = p[i];
            if (turboOn)
            {
                int t = p.Turbo >> (i * 2);
                if ((t & PortInput.TurboA) != 0) b |= Controller.A;
                if ((t & PortInput.TurboB) != 0) b |= Controller.B;
            }
            Pads[i].Buttons = b;
        }
        Zapper.Update(p);
        Arkanoid.Update(p);
        ArkanoidFamicom.Update(p);
        PowerPad.Update(p);
        _mic = p.Has(PortInput.FlagMic);
    }
}
