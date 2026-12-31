namespace NesCore;

// Controller ports: $4016 (line 0) / $4017 (line 1). Device selection is a user setting (InputConfig, [NonState]);
// every device object always exists and its shift-register state is part of save states. The host feeds one PortInput per frame.
public sealed partial class Nes
{
    public readonly Arkanoid Arkanoid = new();
    public readonly Arkanoid ArkanoidFamicom = new();
    public readonly PowerPad PowerPad = new();
    public readonly FourScore FourScore;
    /// <summary>Family BASIC keyboard (<see cref="ExpansionDevice.FamilyBasicKeyboard"/>).</summary>
    public readonly FamilyKeyboard FamilyKeyboard = new();
    /// <summary>The Data Recorder behind the Family BASIC keyboard; the host inserts tapes and works the deck.</summary>
    public readonly FamilyTape Tape;
    /// <summary>The Jissen Mahjong controller (<see cref="ExpansionDevice.JissenMahjong"/>).</summary>
    public readonly JissenMahjong Mahjong = new();
    /// <summary>The Famicom expansion port's other devices (FamicomDevices.cs).</summary>
    public readonly FamilyTrainer FamilyTrainer = new();
    public readonly OekaKids OekaKids = new();
    public readonly KonamiHyperShot KonamiHyperShot = new();
    public readonly ExcitingBoxing ExcitingBoxing = new();
    public readonly PartyTap PartyTap = new();
    public readonly Pachinko Pachinko = new();
    /// <summary>The Datach Joint ROM System's barcode reader when a Datach game (mapper 157) is in, else null.</summary>
    public DatachBarcode? Barcode => Cart?.Mapper is Mappers.Mapper016 m ? m.Barcode : null;
    bool _mic;
    /// <summary>The microphone key is held this frame (the Famicom's player-2 microphone, also the Karaoke Studio unit's).</summary>
    public bool MicrophoneOn => _mic;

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

    byte ReadPort(int line, bool peek)
    {
        if (!peek) _portPolled = true;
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
            case ExpansionDevice.HyperShot:
                // the gun's built-in controller on $4016 D1 (its shift register is pad 3's, fed from player 1 in ApplyInput)
                if (line == 0) { var p = Pads[2]; v |= (byte)((peek ? p.Peek() : p.Read()) << 1 & 0x02); }
                break;
            case ExpansionDevice.JissenMahjong:
                if (line == 1) v |= (byte)(Mahjong.Read(peek) << 1);
                break;
            case ExpansionDevice.FamilyTrainer:
                if (line == 1) v = (byte)(v & ~0x1F | FamilyTrainer.Read()); // the mat drives D0-D4 (bit 0 with the right-most column)
                break;
            case ExpansionDevice.OekaKids:
                if (line == 1) v |= OekaKids.Read();
                break;
            case ExpansionDevice.KonamiHyperShot:
                if (line == 1) v |= KonamiHyperShot.Read();
                break;
            case ExpansionDevice.ExcitingBoxing:
                if (line == 1) v |= ExcitingBoxing.Read();
                break;
            case ExpansionDevice.PartyTap:
                if (line == 1) v = (byte)(v & ~0x1F | PartyTap.Read(peek)); // its bits 0-2 (and the 14h detection value)
                break;
            case ExpansionDevice.Pachinko:
                if (line == 0) v |= Pachinko.Read(peek);
                break;
            case ExpansionDevice.FamilyBasicKeyboard:
                // $4016 D1 = the tape (0 while the keyboard is disabled), $4017 D1-D4 = the selected matrix row and column
                if (line == 0) { if (FamilyKeyboard.Enabled && Tape.Level()) v |= 0x02; }
                else v |= FamilyKeyboard.Read();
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
        FamilyKeyboard.Write(value);
        Mahjong.Write(value);
        FamilyTrainer.Write(value); OekaKids.Write(value); KonamiHyperShot.Write(value); ExcitingBoxing.Write(value);
        PartyTap.Write(value); Pachinko.Write(value);
        if (_inputConfig.Expansion == ExpansionDevice.FamilyBasicKeyboard) Tape.Output(level);
    }

    /// <summary>
    /// Applies one frame of host input to every device. Call once before each <see cref="RunFrame"/>.
    /// Deterministic: turbo is derived from the PPU frame counter, nothing else is read from the host.
    /// </summary>
    public void ApplyInput(in PortInput input)
    {
        LastInput = input;
        if (input.Has(PortInput.FlagPower)) PowerOn(); else if (input.Has(PortInput.FlagReset)) Reset();
        Vs?.ApplyPanel(input.Tail[NesInputLayout.PanelByte - PortInput.Size]); // the coin door (frame byte 12)
        var p = input;
        if (_inputConfig.Expansion == ExpansionDevice.FamilyBasicKeyboard)
        {
            // these bytes carry key codes with the keyboard plugged in, not pads 3/4, light gun, paddle or mat
            FamilyKeyboard.Update(input);
            p.Pad3 = p.Pad4 = 0; p.ZapperX = p.ZapperY = p.Paddle = 0; p.PowerPad = 0;
            p.Flags &= unchecked((byte)~PortInput.FlagZapperAim);
        }
        else FamilyKeyboard.Update(default);
        if (_inputConfig.Expansion == ExpansionDevice.JissenMahjong)
        {
            // these bytes carry the controller's buttons, not pads 3/4 or the paddle
            Mahjong.Buttons = JissenMahjong.FromInput(p);
            p.Pad3 = p.Pad4 = 0; p.Paddle = 0;
        }
        else Mahjong.Buttons = 0;
        bool turboOn = p.TurboOn(Ppu.FrameCount);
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
        if (_inputConfig.Expansion == ExpansionDevice.HyperShot) Pads[2].Buttons = (byte)(Pads[0].Buttons & ~Controller.A);
        Zapper.Update(p);
        Arkanoid.Update(p);
        ArkanoidFamicom.Update(p);
        PowerPad.Update(p);
        UpdateFamicomDevices(p);
        _mic = p.Has(PortInput.FlagMic);
    }

    /// <summary>The expansion devices' held buttons from the frame: the mat bytes (Family Trainer, punching bag, Party Tap), the
    /// light gun bytes (the Oeka Kids pen), the pads (Hyper Shot, Pachinko) and the paddle byte (the Pachinko lever).</summary>
    void UpdateFamicomDevices(in PortInput p)
    {
        var e = _inputConfig.Expansion;
        FamilyTrainer.Buttons = e == ExpansionDevice.FamilyTrainer ? p.PowerPad & 0xFFF : 0;
        ExcitingBoxing.Hits = e == ExpansionDevice.ExcitingBoxing ? p.PowerPad & 0xFF : 0;
        PartyTap.Buttons = e == ExpansionDevice.PartyTap ? p.PowerPad & 0x3F : 0;
        bool pen = e == ExpansionDevice.OekaKids && p.Has(PortInput.FlagZapperAim);
        OekaKids.X = pen ? p.ZapperX : 0; OekaKids.Y = pen ? p.ZapperY : 0;
        OekaKids.Touch = pen && p.Has(PortInput.FlagPaddleButton); // the pen held down on the tablet
        OekaKids.Click = e == ExpansionDevice.OekaKids && p.Has(PortInput.FlagTrigger);
        KonamiHyperShot.Pad1 = e == ExpansionDevice.KonamiHyperShot ? Pads[0].Buttons : (byte)0;
        KonamiHyperShot.Pad2 = e == ExpansionDevice.KonamiHyperShot ? Pads[1].Buttons : (byte)0;
        Pachinko.Pad = e == ExpansionDevice.Pachinko ? Pads[0].Buttons : (byte)0;
        Pachinko.Lever = e == ExpansionDevice.Pachinko ? p.Paddle : 0;
    }
}
