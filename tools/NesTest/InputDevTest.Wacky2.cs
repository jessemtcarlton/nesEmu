using System.Reflection;
using AtariCore;
using CommodoreCore;
using NesCore;
using NesCore.Scripting;
using NesCore.Systems;
using NesEmu;

// inputdevtest, part 3: the plugin platforms' devices (SDK 1.1: the 2600's paddles, driving controllers and Trak-Balls, the
// 5200's Trak-Ball), scripts driving the devices (input.set, input.plug), players 5-8 in the controller setup, the libretro
// device types, and old frames (no plug byte) keeping the devices they had.
static partial class InputDevTest
{
    static void Wacky2()
    {
        Atari2600Devices();
        Atari5200Ball();
        PluginLayout();
        LuaDriving();
        PlayersFiveToEight();
        LibretroKinds();
    }

    static void Apply2600(Atari2600 a, byte[] frame)
    {
        a.SetInput(frame);
        typeof(Atari2600).GetMethod("ApplyInput", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(a, null);
    }

    static void Atari2600Devices()
    {
        var a = new Atari2600();
        // paddles in the left port (choice 2), paddle 1 at 255 (clockwise), paddle 2 at 0 with its button
        var f = new byte[Atari2600.FrameBytes];
        f[Atari2600.PlugByte] = (byte)Atari2600.PlugOf(Controller2600.Paddles);
        f[Atari2600.PaddleSlotBytes] = 255;
        f[Atari2600.PaddleSlotBytes + 2] = 0; f[Atari2600.PaddleSlotBytes + 3] = 1;
        Apply2600(a, f);
        int lines0 = a.Tia.PaddleCharge[0] / Tia.LineClocks, lines1 = a.Tia.PaddleCharge[1] / Tia.LineClocks;
        Check(a.LeftNow == Controller2600.Paddles && lines0 == 1 && lines1 == 201 && (a.Riot.InputA & 0xC0) == 0x80,
            $"2600 paddles: clockwise charges in 1 line, anticlockwise in 201; paddle 2's button on bit 6 (lines {lines0} {lines1}, SWCHA ${a.Riot.InputA:X2})");

        // the driving controller in the right port: a turn of +3 steps once a frame (Gray 00, 01, 11, 10)
        var d = new byte[Atari2600.FrameBytes];
        d[Atari2600.PlugByte] = (byte)(Atari2600.PlugOf(Controller2600.Driving) << 4);
        d[Atari2600.DrivingSlotBytes + 2] = 3;
        var codes = new List<int>();
        for (int i = 0; i < 4; i++)
        {
            Apply2600(a, d);
            codes.Add(a.Riot.InputA & 3);
            d[Atari2600.DrivingSlotBytes + 2] = 0; // the turn came once; the controller works through it
        }
        Check(codes.SequenceEqual([1, 3, 2, 2]), $"2600 driving controller: three steps clockwise, one a frame, then still ({string.Join(",", codes)})");

        // the Trak-Ball in joystick mode: a roll left and down reads Left and Down held
        var t = new byte[Atari2600.FrameBytes];
        t[Atari2600.PlugByte] = (byte)Atari2600.PlugOf(Controller2600.TrackballJoystick);
        t[Atari2600.TrackballSlotBytes] = unchecked((byte)-5); t[Atari2600.TrackballSlotBytes + 1] = 2; t[Atari2600.TrackballSlotBytes + 2] = 1;
        Apply2600(a, t);
        Check((a.Riot.InputA >> 4) == (0x0F & ~(4 | 2)) && a.Tia.Fire0, $"2600 trak-ball (joystick mode): left and down, the button on fire (SWCHA ${a.Riot.InputA:X2})");

        // trackball mode: at the frame's start the direction lines say right / down, the motion lines are still
        var b = new Atari2600();
        t[Atari2600.PlugByte] = (byte)Atari2600.PlugOf(Controller2600.Trackball);
        t[Atari2600.TrackballSlotBytes] = 4; t[Atari2600.TrackballSlotBytes + 1] = unchecked((byte)-1);
        Apply2600(b, t);
        int start = b.Riot.InputA >> 4;
        Check(start == 0x0B && b.BallRight[0] && !b.BallDown[0], $"2600 trak-ball: the frame starts with X right (up high), Y up (left low), no motion yet (${start:X})");

        // an old frame (12 bytes, no plug byte) keeps the controller the settings chose at load
        a.Left = Controller2600.Joystick;
        Apply2600(a, new byte[12]);
        Check(a.LeftNow == Controller2600.Joystick && a.RightNow == a.Right, "2600: a 12-byte frame (an old movie) plays with the controllers chosen at load");
        a.Left = Controller2600.Paddles;
        Check(a.SuggestedPlugs() is [var l, -1] && l == Atari2600.PlugOf(Controller2600.Paddles), "2600: a paddle game asks for paddles in the left port");
    }

    static void Atari5200Ball()
    {
        Check(Atari5200.BallPot(0) == Atari5200.StickCentre && Atari5200.BallPot(-100) == Atari5200.StickLow && Atari5200.BallPot(3) == Atari5200.StickCentre + 36,
            $"5200 trak-ball: no roll is the centre, a fast roll the edge, 3 counts {Atari5200.BallPot(3)}");
        var a = new Atari5200();
        var f = new byte[Atari5200.TailEnd];
        f[Atari5200.PlugByte] = Atari5200.PortTrackball << 4; // controller 2
        f[Atari5200.BallBytes + 3] = unchecked((byte)-2); f[Atari5200.BallBytes + 4] = 1; f[Atari5200.BallBytes + 5] = 1;
        a.SetInput(f);
        Check(a.StickX[1] == Atari5200.BallPot(-2) && a.StickY[1] == Atari5200.BallPot(1) && (a.Buttons[1] & 16) != 0 && a.StickX[0] == Atari5200.StickCentre,
            $"5200 trak-ball: controller 2 rolls the pots, its left button is the bottom button ({a.StickX[1]} {a.StickY[1]})");
    }

    static void PluginLayout()
    {
        CoreTest.AtariEntry(Atari2600Platform.Id);
        var layout = Platforms.Find(Atari2600Platform.Id)?.Layout;
        Check(layout != null && layout.Plugs.Count == 2 && layout.Slots.Count == 8 && layout.Plugs[0].Choices.Count == Atari2600Platform.PortChoices.Length,
            $"sdk 1.1: the 2600's plugs and devices come through ({layout?.Plugs.Count} plugs, {layout?.Slots.Count} devices)");
        if (layout == null) return;
        var f = new InputFrame();
        layout.Plugs[0].Write(ref f, Atari2600.PlugOf(Controller2600.Paddles));
        bool paddleLive = layout.Slots[0].Live(layout, f), wheelLive = layout.Slots.First(s => s.Kind == InputDeviceKind.Dial).Live(layout, f);
        Check(paddleLive && !wheelLive, "sdk 1.1: the left port's paddles are live with paddles plugged in, its wheel is not");
        var spec = new BeamRacer.Sdk.InputLayoutSpec([new BeamRacer.Sdk.PortSpec("Pad", 0, 1, [new BeamRacer.Sdk.ButtonSpec("A")])])
        {
            Bytes = 20, Devices = [new BeamRacer.Sdk.DeviceSpec("Bad", BeamRacer.Sdk.DeviceKind.Mouse, 0, 18)],
        };
        Check(!BeamRacer.Sdk.SdkVersion.IsCompatible(new Version(1, 2)) && BeamRacer.Sdk.SdkVersion.IsCompatible(new Version(1, 0)) && spec.Devices[0].Bytes == 3,
            "sdk 1.1: plugins built for 1.0 still load; 1.2 is newer");
    }

    sealed class DevEnv : LuaEnvironment
    {
        public IConsoleCore? C;
        public override IConsoleCore? Core => C;
    }

    static void LuaDriving()
    {
        var core = new C64();
        var lua = new LuaHost(new Nes(), new DevEnv { C = core });
        var output = new List<string>();
        lua.ConsoleLine += output.Add;
        lua.Start(@"
            input.plug('Port 1', 'Paddles')
            input.set('Paddle X (port 1)', { Position = 77, Button = true })
            local ok = pcall(input.set, 'No such device', {})
            assert(not ok, 'unknown device')
            ok = pcall(input.plug, 'Port 1', 'Steering wheel')
            assert(not ok, 'unknown choice')
            print('dev-ok')
            emu.frameadvance()
            while true do emu.frameadvance() end", "dev");
        var first = lua.BeforeFrame(default).ToFrame();
        lua.AfterFrame();
        var second = lua.BeforeFrame(default).ToFrame();
        lua.AfterFrame();
        Check(lua.LastError == null && output.Contains("dev-ok"), "lua: input.set and input.plug run, unknown names refused: " + (lua.LastError ?? string.Join(" ", output)));
        Check(C64.MousePlugs[0].Read(first) == C64.PortPaddles && C64.PaddleSlots[0].Value(first) == 77 && (C64.PaddleSlots[0].Buttons(first) & 1) != 0,
            $"lua: the script plugs in paddles and sets paddle X to 77 with its button ({C64.PaddleSlots[0].Value(first)})");
        Check(C64.MousePlugs[0].Read(second) == 0 && C64.PaddleSlots[0].Value(second) == 0, "lua: input.set holds for one frame");
        lua.Stop();
    }

    static void PlayersFiveToEight()
    {
        var m = InputMap.Defaults();
        Check(InputMap.Players == 8 && m.Player.Length == 8 && BindTarget.HotkeyTable == BindTarget.Pad1 + 8 && new BindTarget(BindTarget.Pad1 + 7, 0, 0).IsPad,
            "controller setup: eight players, the hotkeys after their tables");
        m.Player[6].Pad[(int)NesButton.A, 0] = Bind.Pad(PadElem.ExtraBase + 2);
        m.Player[6].Controller = "xinput:3";
        var back = InputMap.FromSettings(m.ToSettings());
        Check(back.Player[6].Controller == "xinput:3" && back.Player[6].Pad[(int)NesButton.A, 0] == Bind.Pad(PadElem.ExtraBase + 2), "controller setup: player 7's controller and buttons are saved");
        var four = m.ToSettings();
        four.Players.RemoveRange(4, four.Players.Count - 4);
        var old = InputMap.FromSettings(four);
        Check(old.Player[5].Controller == InputMap.AnyController && old.Player[5].Keyboard == 0, "controller setup: a four-player settings file gives players 5-8 their defaults");
        var pads = Enumerable.Range(0, 6).Select(i => new PadInfo("xinput:" + i, "xinput", "Pad " + i)).ToList();
        var assign = PadAssigner.Assign(pads, InputMap.Defaults());
        Check(assign.Length == 8 && assign[4].SequenceEqual([4]) && assign[5].SequenceEqual([5]), $"controller setup: the fifth and sixth pads drive players 5 and 6 ({string.Join(" ", assign.Select(a => a.Length))})");
    }

    static void LibretroKinds()
    {
        Check(BeamRacer.Libretro.RetroCore.KindDevice(InputDeviceKind.Dial) == BeamRacer.Libretro.Abi.RetroDevice.Mouse
            && BeamRacer.Libretro.RetroCore.KindDevice(InputDeviceKind.Axis) == BeamRacer.Libretro.Abi.RetroDevice.Analog
            && BeamRacer.Libretro.RetroCore.KindDevice(InputDeviceKind.Trackball) == BeamRacer.Libretro.Abi.RetroDevice.Mouse,
            "libretro: a dial and a trackball are mice, a paddle an analog stick");
        var c64 = new C64().Input;
        uint dev = BeamRacer.Libretro.RetroCore.DeviceOf(c64, 0, C64.PortPaddles);
        Check((dev & 0xFF) == BeamRacer.Libretro.Abi.RetroDevice.Analog && dev >> 8 == C64.PortPaddles + 1, $"libretro: the C64's paddles are an analog subclass ({dev:X})");
    }
}
