using AtariCore;
using CommodoreCore;
using NesCore;
using NesCore.Arcade;
using NesCore.Systems;
using Ps1Core;
using SmsCore;

// inputdevtest, part 2: the devices with unusual reads, each hand-worked from its public document: the Paddle Control (SMS Power
// "Paddle"), the Atari computers' paddles and Trak-Ball (the OS manual, the Atari interface pinout), the C64's paddles and Koala
// Pad (the Programmer's Reference Guide), the neGcon and the analog joystick (psx-spx), the Famicom expansion devices (the NESdev
// wiki), the arcade extras and the 4-way restrictor, and the sampler's axes, analog sticks and key speeds.
static partial class InputDevTest
{
    static void Wacky()
    {
        NeGcon();
        C64Paddles();
        Atari8Ports();
        SmsPaddle();
        Famicom();
        ArcadeExtras();
        Axes();
        WackyFrames();
        Wacky2(); // InputDevTest.Wacky2.cs
    }

    static void NeGcon()
    {
        // twist 30h, II at 80h, I from the pad's Cross (fully in), Start and Circle (A) held: FF 23 5A, F7 DF, 30 FF 80 00
        var players = new ushort[8];
        players[0] = 0x4000 | 0x0008 | 0x2000;
        var m = Ps1Port(Sio.PlugNeGcon, f =>
        {
            Ps1InputLayout.TwistSlots[0].WriteMotion(ref f[0], 0x30, 0, 0);
            f[0][Ps1InputLayout.NeGconButtonsByte(0) + 1] = 0x80;
        }, players);
        m.Sio.Buttons[0] = players[0];
        var r = Ps1Access(m, 0x01, 0x42, 0, 0, 0, 0, 0, 0, 0);
        Check(r.SequenceEqual(new byte[] { 0xFF, 0x23, 0x5A, 0xF7, 0xDF, 0x30, 0xFF, 0x80, 0x00 }), $"ps1 negcon: ID 23h, Start and A, the twist, I in, II half, L out ({Hex(r)})");

        // the analog joystick: L1 on bit 9, R2 on bit 15, Cross where the pad has it; the sticks at the centre
        var j = Ps1Port(Sio.PlugJoystick, null);
        j.Sio.Buttons[0] = (ushort)(1 << 10 | 1 << 9 | 1 << 14);
        var jr = Ps1Access(j, 0x01, 0x42, 0, 0, 0, 0, 0, 0, 0);
        Check(jr.SequenceEqual(new byte[] { 0xFF, 0x53, 0x5A, 0xFF, 0x3D, 0x80, 0x80, 0x80, 0x80 }), $"ps1 analog joystick: ID 53h, the buttons rearranged ({Hex(jr)})");
        Check(Sio.JoystickBits(1 << 15) == 1 << 10 && Sio.JoystickBits(1 << 12) == 1 << 11 && Sio.JoystickBits(1 << 11) == 1 << 12,
            "ps1 analog joystick: Square to bit 10, Triangle to 11, R1 to 12");
    }

    static void C64Paddles()
    {
        var c = new C64();
        var f = new InputFrame();
        C64.MousePlugs[0].Write(ref f, C64.PortPaddles);
        C64.MousePlugs[1].Write(ref f, C64.PortKoala);
        C64.PaddleSlots[0].WriteMotion(ref f, 0, 0, 0);
        C64.PaddleSlots[1].WriteMotion(ref f, 200, 0, InputDeviceSlot.MouseLeft);
        C64.KoalaSlots[1].WriteGun(ref f, 0x8000, 0x4000, InputDeviceSlot.GunOnScreen | InputDeviceSlot.GunA);
        ((IConsoleCore)c).ApplyInput(f);
        var bus = (Mos6502Core.IMos6502Bus)c;
        bus.Write(0xDC02, 0xFF); bus.Write(0xDC00, 0x40); // port 1's POT lines
        int x = bus.Read(0xD419), y = bus.Read(0xD41A);
        bus.Write(0xDC00, 0x80); // port 2's
        int kx = bus.Read(0xD419), ky = bus.Read(0xD41A);
        bus.Write(0xDC02, 0x00); bus.Write(0xDC03, 0x00);
        int port1 = bus.Read(0xDC01), port2 = bus.Read(0xDC00);
        Check(x == 255 && y == 55, $"c64 paddles: anticlockwise reads 255, 200 reads 55 (${x:X2} ${y:X2})");
        Check((port1 & 0x08) == 0 && (port1 & 0x04) != 0, $"c64 paddles: paddle Y's button on port 1's right line (${port1:X2})");
        Check(kx == 0x80 && ky == 0x40 && (port2 & 0x08) == 0, $"c64 koala pad: the pen's X and Y on POT X / Y, the right button on the right line (${kx:X2} ${ky:X2} ${port2:X2})");
    }

    static void Atari8Ports()
    {
        Check(Atari8.PaddlePot(0) == 228 && Atari8.PaddlePot(255) == 1 && Atari8.PaddlePot(128) == 228 - 128 * 227 / 255, "atari 8-bit paddle: 228 anticlockwise down to 1 clockwise");
        var a = new Atari8(Atari8Model.Atari800);
        var f = new InputFrame();
        Atari8.PortPlugs[0].Write(ref f, Atari8.PortPaddles);
        Atari8.PortPlugs[3].Write(ref f, Atari8.PortPaddles);
        Atari8.PaddleSlot(1).WriteMotion(ref f, 255, 0, InputDeviceSlot.MouseLeft);
        Atari8.PaddleSlot(7).WriteMotion(ref f, 64, 0, 0);
        ((IConsoleCore)a).ApplyInput(f);
        Check(a.Pokey.Pot[0] == 228 && a.Pokey.Pot[1] == 1 && a.Pokey.Pot[7] == Atari8.PaddlePot(64), $"atari 800 paddles: POT0 {a.Pokey.Pot[0]}, POT1 {a.Pokey.Pot[1]}, POT7 {a.Pokey.Pot[7]} (port 4)");
        Check(a.Stick[0] == 8, $"atari paddles: paddle 1's trigger on the right line (stick bits {a.Stick[0]})");

        // the Trak-Ball in trackball mode: rolled right 10 and up 4 in a frame
        var t = new Atari8(Atari8Model.Xl);
        var g = new InputFrame();
        Atari8.PortPlugs[1].Write(ref g, Atari8.PortTrackball);
        Atari8.TrackballSlot(1).WriteMotion(ref g, 10, -4, 0);
        ((IConsoleCore)t).ApplyInput(g);
        Check(t.Stick[1] == 4, $"trak-ball: at the frame's start X rolls right (Up high), Y up (Left low), no motion yet ({t.Stick[1]})");
        int mid = AtariTrackball.NativeBits(AtariTrackball.Progress(0, 10, 131, 262), true, AtariTrackball.Progress(0, -4, 131, 262), false);
        Check(AtariTrackball.Progress(0, 10, 131, 262) == 5 && mid == 6, $"trak-ball: half way through the frame X has toggled 5 times (Down low), Y twice ({mid})");
        Check(AtariTrackball.Progress(7, 10, 262, 262) == 17 && AtariTrackball.JoystickBits(-3, 0) == 4 && AtariTrackball.JoystickBits(0, 2) == 2,
            "trak-ball: a frame's counts all arrive by its end; joystick mode pushes the way it rolls");
        var g2 = new InputFrame();
        Atari8.PortPlugs[1].Write(ref g2, Atari8.PortTrackball);
        ((IConsoleCore)t).ApplyInput(g2);
        Check(t.BallX[1] == 10 && t.BallY[1] == -4 && t.BallRight[1] && !t.BallDown[1], "trak-ball: the next frame starts from the counts rolled, the direction kept");
        var xl = new Atari8(Atari8Model.Xl);
        ((IConsoleCore)xl).ApplyInput(f);
        Check(xl.PortDevice(3) == Atari8.PortJoystick && xl.PortDevice(0) == Atari8.PortPaddles, "atari xl: two ports (port 4's paddles are not there)");
    }

    static Sms SmsWith(string name, int value, bool button)
    {
        var sms = new Sms();
        sms.Load(new byte[0x8000], SmsModel.MasterSystem, name);
        var f = new InputFrame();
        SmsInputLayout.PlugList[0].Write(ref f, Sms.PortPaddle);
        SmsInputLayout.PaddleSlots[0].WriteMotion(ref f, value, 0, button ? InputDeviceSlot.MouseLeft : (byte)0);
        ((IConsoleCore)sms).ApplyInput(f);
        return sms;
    }

    static void SmsPaddle()
    {
        // Japanese: the paddle's own clock on TR; TR 0 gives the low nibble, TR 1 the high one; the button on TL (low)
        var j = SmsWith("paddle (Japan).sms", 0xA7, true);
        j.Cpu.Cycles = 0;
        int lo = j.In(0xDC);
        j.Cpu.Cycles = Sms.PaddleHalfPeriod;
        int hi = j.In(0xDC);
        Check(lo == 0xC7 && hi == 0xEA, $"sms paddle (Japan): TR 0 low nibble 7, TR 1 high nibble A, the button low (${lo:X2} ${hi:X2})");
        // export: the game drives TH-A as an output and the paddle answers on TR with the nibble TH selects
        var e = SmsWith("paddle (USA).sms", 0xA7, false);
        e.Out(0x3F, 0xDD);
        int elo = e.In(0xDC);
        e.Out(0x3F, 0xFD);
        int ehi = e.In(0xDC);
        Check(elo == 0xD7 && ehi == 0xFA, $"sms paddle (export): TH 0 low nibble with TR 0, TH 1 high nibble with TR 1 (${elo:X2} ${ehi:X2})");
        var g = new Sms();
        g.Load(new byte[0x8000], SmsModel.MasterSystem, "Galactic Protector (Japan).sms");
        Check(g.SuggestedPlugs() is [Sms.PortPaddle, -1] && j.SuggestedPlugs() == null, "sms: a paddle game asks for the Paddle Control in port A");
    }

    static void Famicom()
    {
        Check(FamilyTrainer.Columns(1 | 1 << 6, 0b011) == 0x0F && FamilyTrainer.Columns(1 | 1 << 6, 0b101) == 0x1D && FamilyTrainer.Columns(1 | 1 << 6, 7) == 0x1F,
            "family trainer: button 1 in the top row on bit 4, button 7 in the middle row on bit 1, a skipped row reads nothing");

        var ok = new OekaKids { X = 128, Y = 120, Touch = true };
        ok.Write(0); ok.Write(1);
        int got = 0;
        bool hand = true;
        for (int i = 0; i < 18; i++)
        {
            ok.Write(3); hand &= (ok.Read() & 4) == 0;
            ok.Write(1); hand &= (ok.Read() & 4) != 0;
            got = got << 1 | (ok.Read() >> 3 & 1);
        }
        int want = OekaKids.Report(128, 120, true, false);
        Check(want == (120 << 10 | 128 << 2 | 2) && got == (~want & 0x3FFFF) && hand,
            $"oeka kids: 18 bits MSB first, inverted: X 120 of 0-239, Y 128 of 0-255, touching (${got:X5}); the handshake answers each edge");

        var hs = new KonamiHyperShot { Pad1 = Controller.B, Pad2 = Controller.A };
        hs.Write(0); int both = hs.Read();
        hs.Write(2); int two = hs.Read();
        Check(both == 0x12 && two == 0x10, $"konami hyper shot: player 1 Run on bit 1, player 2 Jump on bit 4; a disabled player reads 0 (${both:X2} ${two:X2})");

        var bag = new ExcitingBoxing { Hits = 1 | 1 << 7 };
        bag.Write(0); int b0 = bag.Read();
        bag.Write(2); int b1 = bag.Read();
        Check(b0 == 0x1C && b1 == 0x0E, $"exciting boxing: Left Hook on bit 1 with A 0, Straight on bit 4 with A 1 (${b0:X2} ${b1:X2})");

        var tap = new PartyTap { Buttons = 1 | 1 << 4 };
        tap.Write(1); tap.Write(0);
        int t1 = tap.Read(false), t2 = tap.Read(false), t3 = tap.Read(false);
        Check(t1 == 1 && t2 == 2 && t3 == 0x14, $"party tap: buttons 1-3, then 4-6, then the 14h detection value ({t1} {t2} ${t3:X2})");

        Check(Pachinko.Report(Controller.A, 255) == 0x3901, $"pachinko: the pad's bits, a 1, the lever's 63h inverted MSB first (${Pachinko.Report(Controller.A, 255):X4})");
        Check(InputConfig.FromHeader(0x0D)?.Expansion == ExpansionDevice.FamilyTrainer && InputConfig.FromHeader(0x17)?.Expansion == ExpansionDevice.OekaKids
            && InputConfig.FromHeader(0x12)?.Expansion == ExpansionDevice.KonamiHyperShot && InputConfig.FromHeader(0x16)?.Expansion == ExpansionDevice.PartyTap,
            "nes 2.0: the header's expansion device numbers pick the Famicom devices");
    }

    static void ArcadeExtras()
    {
        var extras = new[]
        {
            JammaInputLayout.Extra(JammaInputLayout.ExtraControl.Spinner, 0), JammaInputLayout.Extra(JammaInputLayout.ExtraControl.Trackball, 1),
            JammaInputLayout.Extra(JammaInputLayout.ExtraControl.StickX, 0), JammaInputLayout.Extra(JammaInputLayout.ExtraControl.StickY, 0),
            JammaInputLayout.Extra(JammaInputLayout.ExtraControl.Pedal, 0), JammaInputLayout.Extra(JammaInputLayout.ExtraControl.Pedal, 3),
        };
        JammaInputLayout? j = null;
        try { j = new JammaInputLayout(extras: extras); }
        catch (ArgumentException) { }
        Check(j != null && extras[5].Offset + extras[5].Bytes <= InputFrame.MediaOffset, "arcade: the extras' places fit the frame before the media command");
        if (j == null) return;
        var s = new DeviceSampler();
        s.SetAxis(0, 0, 10); s.SetAxis(0, 1, 20); s.SetAxis(0, 2, 30);
        s.TurnDial(0, 100); s.TurnDial(0, 100);
        s.MoveMouse(1, 4, -2);
        var f = new InputFrame();
        s.Fill(ref f, j);
        Check(extras[2].Value(f) == 10 && extras[3].Value(f) == 20 && extras[4].Value(f) == 30, "arcade: a player's stick X, stick Y and pedal are its three axes");
        Check(extras[0].Motion(f).Dx == 127 && extras[1].Motion(f) == (4, -2), $"arcade: the spinner's 200 counts send 127 now ({extras[0].Motion(f).Dx}); player 2's trackball");
        var f2 = new InputFrame();
        s.Fill(ref f2, j);
        Check(extras[0].Motion(f2).Dx == 73, $"arcade: and the other 73 the next frame ({extras[0].Motion(f2).Dx})");
        var r = new InputFrame();
        j.SetButtons(ref r, 0, JammaInputLayout.Up | JammaInputLayout.Right | JammaInputLayout.Button1);
        Span<int> prev = [JammaInputLayout.Up, 0, 0, 0];
        j.RestrictSticks(ref r, prev);
        Check(j.GetButtons(r, 0) == (JammaInputLayout.Right | JammaInputLayout.Button1) && prev[0] == JammaInputLayout.Right, "arcade: the 4-way restrictor on the frame's sticks");
    }

    static void Axes()
    {
        var layout = Ps1InputLayout.Instance;
        var s = new DeviceSampler();
        s.SetPlug(0, Sio.PlugNeGcon);
        s.SetAnalog(0, 32767, 0, 0);
        var f = new InputFrame();
        s.Fill(ref f, layout);
        int pushed = Ps1InputLayout.TwistSlots[0].Value(f);
        s.SetAnalog(0, 100, 0, 0);
        var f2 = new InputFrame();
        s.Fill(ref f2, layout);
        Check(pushed == 255 && Ps1InputLayout.TwistSlots[0].Value(f2) == 128, $"sampler: a stick pushed right twists fully ({pushed}); let go, back to the centre");
        s.AxisSpeed = 10;
        s.SetPad(0, DevicePad.Right);
        var f3 = new InputFrame();
        s.Fill(ref f3, layout);
        Check(Ps1InputLayout.TwistSlots[0].Value(f3) == 138, $"sampler: a held key turns at the set speed ({Ps1InputLayout.TwistSlots[0].Value(f3)})");
        s.SetPad(0, DevicePad.None);
        s.NudgeAxis(0, 0, -200);
        var f4 = new InputFrame();
        s.Fill(ref f4, layout);
        Check(Ps1InputLayout.TwistSlots[0].Value(f4) == 0, "sampler: a nudge stops at the end of the axis");
        // an unplugged trackball does not pile up a stick's movement
        var c = new DeviceSampler();
        c.SetAnalog(0, 32767, 0, 0);
        var g = new InputFrame();
        c.Fill(ref g, new C64().Input);
        c.SetPlug(0, C64.PortMouse);
        var g2 = new InputFrame();
        c.Fill(ref g2, new C64().Input);
        Check(C64.MouseSlots[0].Motion(g2) == (0, 0), "sampler: movement with no device to take it is dropped");
    }

    static void WackyFrames()
    {
        // a movie of the new devices round-trips; netplay puts a joiner's paddle in that player's slot
        var m = new Movie { System = ConsoleSystem.Commodore64 };
        for (int i = 0; i < 20; i++)
        {
            var f = new InputFrame();
            C64.MousePlugs[0].Write(ref f, C64.PortPaddles);
            C64.PaddleSlots[0].WriteMotion(ref f, i * 10, 0, (byte)(i & 1));
            C64.KoalaSlots[1].WriteGun(ref f, i * 3000, 1000, InputDeviceSlot.GunOnScreen);
            m.Frames.Add(PortInput.FromFrame(f));
        }
        var back = Movie.FromBytes(m.ToBytes());
        bool same = back.Frames.Count == 20;
        for (int i = 0; same && i < 20; i++) same = back.Frames[i].ToFrame() == m.Frames[i].ToFrame();
        Check(same, "movie: paddles and the Koala Pad in the frame round-trip");

        var layout = new C64().Input;
        var live = new InputFrame[2];
        for (int p = 0; p < 2; p++)
        {
            var f = new InputFrame();
            C64.MousePlugs[0].Write(ref f, C64.PortPaddles);
            C64.PaddleSlots[0].WriteMotion(ref f, 50 + p * 100, 0, 0);
            live[p] = layout.ForPlayer(p, f);
        }
        var merged = layout.Merge(live);
        Check(C64.PaddleSlots[0].Value(merged) == 50 && C64.PaddleSlots[1].Value(merged) == 150, "netplay: player 2's own paddle turns port 1's paddle Y");
    }
}
