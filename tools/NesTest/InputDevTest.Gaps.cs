using NesCore;
using NesCore.Systems;
using MdCore;
using Ps1Core;
using SnesCore;
using PceCore;

// inputdevtest, part 3: what the input and save-state work left open: pad 2's right stick on the PlayStation (the frame's bytes
// 51-52, through the apps' sampler and tail, movies and netplay), the neGcon's I, II and L depths in netplay, and the players a
// console's plugged devices take (the apps size their player list by it).
static partial class InputDevTest
{
    static void Gaps()
    {
        Pad2RightStick();
        Ps1Netplay();
        PlayersPlugged();
    }

    static void Pad2RightStick()
    {
        // the frame's sticks are signed (0 the centre); the wire's 0-255 with 80h the centre, right X, Y first
        var f = new InputFrame();
        f[Ps1InputLayout.Pad2RightStickByte] = unchecked((byte)(sbyte)40);
        f[Ps1InputLayout.Pad2RightStickByte + 1] = unchecked((byte)(sbyte)-60);
        f[Playstation.StickByte + 4] = 10; // pad 2's left X
        var ps = Ps1With(f);
        var st = ps.Machine.Sio.Sticks;
        Check(st[4] == 0x80 + 40 && st[5] == 0x80 - 60 && st[6] == 0x80 + 10 && st[7] == 0x80, $"ps1 pad 2: the right stick from bytes 51-52 ({st[4]:X2} {st[5]:X2}), the left from 9-10 ({st[6]:X2} {st[7]:X2})");
        var old = Ps1With(new InputFrame()); // a frame of an earlier build: zero there, the stick at rest
        Check(old.Machine.Sio.Sticks[4] == 0x80 && old.Machine.Sio.Sticks[5] == 0x80, "ps1 pad 2: an earlier frame's zero bytes hold the right stick at the centre");
        Check(Ps1InputLayout.Instance.Controls.Any(c => c.Device == "Pad 2" && c.Name == "Right stick X" && c.Offset == 51)
              && Ps1InputLayout.Instance.Controls.Any(c => c.Device == "Pad 2" && c.Name == "Right stick Y" && c.Offset == 52),
            "ps1 pad 2: the layout names its right stick (scripts, the input display, libretro)");
        // nothing else of the layout uses bytes 51-52, and they are clear of the media command (62-63)
        var used = new List<int>();
        foreach (var p in Ps1InputLayout.Instance.Ports) for (int i = 0; i < p.Width; i++) used.Add(p.Offset + i);
        foreach (var d in Ps1InputLayout.Instance.Slots) for (int i = 0; i < d.Bytes; i++) used.Add(d.Offset + i);
        foreach (var c in Ps1InputLayout.Instance.Controls) if (c.Offset != 51 && c.Offset != 52) used.Add(c.Offset);
        foreach (var g in Ps1InputLayout.Instance.Plugs) used.Add(g.Offset);
        Check(!used.Contains(51) && !used.Contains(52) && Ps1InputLayout.Pad2RightStickByte + 1 < InputFrame.MediaOffset, "ps1 pad 2: bytes 51-52 belong to no other slot and stop before the media bytes");

        // the apps' sampler: Pad4 holds pad 2's four stick bytes; the hosts' tail keeps them past the keys and the media command
        var s = new InputSampler { Ps1Pads = true, Pad4 = unchecked(5 | 6 << 8 | (byte)(sbyte)-7 << 16 | (byte)(sbyte)8 << 24) };
        var q = Ps1PadFrame.Frame(s.Sample());
        var media = new InputFrame();
        media[InputFrame.MediaOffset] = 3; media[InputFrame.MediaOffset + 1] = 4;
        q.Tail = InputTail.WithKeysAndMedia(q.Tail, PortInput.FromFrame(media).Tail, null);
        var qf = q.ToFrame();
        Check(qf[9] == 5 && qf[10] == 6 && (sbyte)qf[51] == -7 && (sbyte)qf[52] == 8 && qf[InputFrame.MediaOffset] == 3 && qf[InputFrame.MediaOffset + 1] == 4,
            $"ps1 pad 2: sampled into bytes 9-10 and 51-52, the media command beside them ({qf[9]} {qf[10]} {(sbyte)qf[51]} {(sbyte)qf[52]} {qf[62]} {qf[63]})");

        // a movie carries it
        var m = new Movie { System = ConsoleSystem.PlayStation };
        for (int i = 0; i < 10; i++) { var g = new InputFrame(); g[51] = (byte)(i * 20); g[52] = (byte)(255 - i); m.Frames.Add(PortInput.FromFrame(g)); }
        var back = Movie.FromBytes(m.ToBytes());
        bool same = back.Frames.Count == 10;
        for (int i = 0; same && i < 10; i++) same = back.Frames[i].ToFrame() == m.Frames[i].ToFrame();
        Check(same, "ps1 pad 2: a movie of the right stick round-trips");
    }

    static void Ps1Netplay()
    {
        var layout = Ps1InputLayout.Instance;
        var live = new InputFrame[2];
        for (int p = 0; p < 2; p++)
        {
            var f = new InputFrame();
            layout.Plugs[0].Write(ref f, Sio.PlugNeGcon);
            layout.Plugs[1].Write(ref f, Sio.PlugNeGcon);
            layout.SetButtons(ref f, 0, 1u << 4 + p); // Cross / Circle
            f[Playstation.AnalogByte] = 1;
            for (int a = 0; a < 4; a++) f[Ps1InputLayout.StickOffset(0, a)] = (byte)(10 * (p + 1) + a);
            Ps1InputLayout.TwistSlots[0].WriteMotion(ref f, 100 + p, 0, 0);
            for (int i = 0; i < 3; i++) f[Ps1InputLayout.NeGconButtonsByte(0) + i] = (byte)(0x40 * (p + 1) + i);
            live[p] = layout.ForPlayer(p, f);
        }
        var mg = layout.Merge(live);
        bool sticks = true;
        for (int a = 0; a < 4; a++) sticks &= mg[Ps1InputLayout.StickOffset(0, a)] == 10 + a && mg[Ps1InputLayout.StickOffset(1, a)] == 20 + a;
        Check(sticks && mg[Playstation.AnalogByte] == 3 && layout.GetButtons(mg, 1) == 1u << 5,
            $"ps1 netplay: player 2's pad, Analog button and both sticks are pad 2's (analog {mg[Playstation.AnalogByte]})");
        int b1 = Ps1InputLayout.NeGconButtonsByte(0), b2 = Ps1InputLayout.NeGconButtonsByte(1);
        Check(Ps1InputLayout.TwistSlots[1].Value(mg) == 101 && mg[b1] == 0x40 && mg[b1 + 2] == 0x42 && mg[b2] == 0x80 && mg[b2 + 1] == 0x81 && mg[b2 + 2] == 0x82,
            $"ps1 netplay: player 2's neGcon twist and I, II, L depths reach port 2's neGcon ({mg[b2]:X2} {mg[b2 + 1]:X2} {mg[b2 + 2]:X2})");
        var alone = layout.Merge(live.AsSpan(0, 1));
        Check(alone == live[0], "ps1 netplay: the host alone keeps its whole frame");
    }

    static void PlayersPlugged()
    {
        int Count(InputLayout layout, params int[] plugs)
        {
            var d = new DeviceSampler();
            for (int i = 0; i < plugs.Length; i++) d.SetPlug(i, plugs[i]);
            return d.PlayersPlugged(layout);
        }
        var ps = Ps1InputLayout.Instance;
        Check(new DeviceSampler().PlayersPlugged(ps) == 2 && Count(ps, Sio.PlugPad, Sio.PlugPad) == 2 && Count(ps, Sio.PlugMultitap, Sio.PlugPad) == 5
              && Count(ps, Sio.PlugPad, Sio.PlugMultitap) == 5 && Count(ps, Sio.PlugMultitap, Sio.PlugMultitap) == 8 && Count(ps, Sio.PlugPad, Sio.PlugMouse) == 1
              && Count(ps, Sio.PlugNeGcon, Sio.PlugJoystick) == 2,
            "players plugged, PlayStation: two pads 2, a multitap 5, two 8, a mouse in port 2 1, a neGcon and a joystick 2");
        var sn = SnesInputLayout.Instance;
        Check(Count(sn, Snes.Port1Pad, Snes.Port2Pad) == 2 && Count(sn, Snes.Port1Pad, Snes.Port2Multitap) == 5 && Count(sn, Snes.Port1Mouse, Snes.Port2Pad) == 2
              && Count(sn, Snes.Port1Pad, Snes.Port2SuperScope) == 1, "players plugged, Super NES: two pads 2, the Multiplayer 5 5, a Super Scope 1");
        var md = MdInputLayout.Instance;
        Check(Count(md, Md.Port1Pad, Md.Port2Pad) == 2 && Count(md, Md.Port1TeamPlayer, Md.Port2Pad) == 5 && Count(md, Md.Port1TeamPlayer, Md.Port2TeamPlayer) == 8
              && Count(md, Md.Port1Pad, Md.Port2TeamPlayer) == 5 && Count(md, Md.Port1EaFourWay, Md.Port2Pad) == 4,
            "players plugged, Mega Drive: two pads 2, a Team Player 5, two 8, the 4-Way Play 4");
        Check(Count(new Pce().Input) == new Pce().Input.Ports.Count, "players plugged: a layout without its own rule (the PC Engine) keeps its ports");
    }
}
