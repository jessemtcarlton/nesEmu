using System.Text;
using NesCore;
using NesCore.Arcade;
using NesCore.Systems;
using SnesCore;
using MdCore;
using Ps1Core;
using PceCore;
using CommodoreCore;

/// <summary>
/// "inputdevtest": the shared device kinds (light gun, mouse, axis, dial; <see cref="InputDeviceSlot"/>), the port plugs, the
/// host's <see cref="DeviceSampler"/>, the 64-byte frame through movies (and the 32-byte frames of earlier movies) and netplay,
/// the arcade panel and the JAMMA layout (the NES Vs. System's coins), and each console's devices read through its own bus,
/// hand-worked from the public documents (fullsnes for the Super NES).
/// `inputdevtest --game ROM [--frames N] [--out DIR] [--plugs a,b] [--still]` runs a game headless with its devices driven by a script
/// (the plugs the game asks for, or the given choices; a gun sweeping the picture and firing, a mouse circling and clicking,
/// Start and the trigger pulsed) and saves the picture every 300 frames, to see the device working in a real game.
/// </summary>
static partial class InputDevTest
{
    static int _fail;

    static void Check(bool ok, string name)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}");
        if (!ok) _fail++;
    }

    public static int Run(string[] args)
    {
        if (args.Length > 2 && args[1] == "--game") return Game(args);
        _fail = 0;
        Shared();
        Sampler();
        Movies();
        NetplayFrames();
        Arcade();
        SuperNes();
        MegaDrive();
        PlayStation();
        PcEngine();
        Commodore();
        Gaps(); // InputDevTest.Gaps.cs: pad 2's right stick, the PlayStation in netplay, the players the plugs take
        Wacky(); // InputDevTest.Wacky.cs: paddles, trackballs, the neGcon, the Famicom expansion devices, the arcade extras
        Console.WriteLine(_fail == 0 ? "inputdevtest: all passed" : $"inputdevtest: {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ a real game, driven

    static int Game(string[] a)
    {
        int frames = 1800;
        string outDir = Path.Combine(Path.GetTempPath(), "inputdev");
        int[]? plugs = null;
        bool still = false;
        for (int i = 3; i < a.Length; i++)
        {
            if (a[i] == "--still") still = true; // the devices held still (the buttons still pulse): compare with a moving run
            if (a[i] == "--frames") frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--out") outDir = a[++i];
            else if (a[i] == "--plugs") plugs = [.. a[++i].Split(',').Select(v => int.Parse(v, System.Globalization.CultureInfo.InvariantCulture))];
        }
        Directory.CreateDirectory(outDir);
        CoreTest.AtariEntry(AtariCore.Atari2600Platform.Id); // the plugin platforms, registered as the apps do
        if (RomFiles.Detect(a[2]) == ConsoleSystem.Nes) return NesGame(a[2], frames, outDir, still);
        var core = EnhanceTest.Open(a[2], out string why);
        if (core == null) { Console.WriteLine("not loaded: " + why); return 1; }
        var layout = core.Input;
        var suggested = core is IDevicePlugCore dp ? dp.SuggestedPlugs() : null;
        var choice = new int[layout.Plugs.Count];
        for (int i = 0; i < choice.Length; i++)
            choice[i] = plugs != null && i < plugs.Length ? plugs[i] : suggested != null && i < suggested.Count && suggested[i] >= 0 ? suggested[i] : 0;
        for (int i = 0; i < choice.Length; i++) Console.WriteLine($"{layout.Plugs[i].Port}: {layout.Plugs[i].Choices[choice[i]]}");
        int changes = 0;
        uint lastHash = 0;
        for (int f = 0; f < frames; f++)
        {
            var frame = new InputFrame();
            for (int i = 0; i < choice.Length; i++) layout.Plugs[i].Write(ref frame, choice[i]);
            // Start (or the 2600's Game Reset) a few times in the first seconds only, so a game once started is not restarted
            bool pulse = f % 60 < 4, start = f < 400 && f % 120 >= 60 && f % 120 < 64;
            if (start) layout.SetButtons(ref frame, 0, StartMask(layout));
            foreach (var slot in layout.Slots)
            {
                if (!slot.Live(layout, frame)) continue;
                double t = still ? 0 : f / 90.0;
                switch (slot.Kind)
                {
                    case InputDeviceKind.LightGun:
                    {
                        // across the middle band of the picture, a shot every second
                        int x = (int)(32768 + 22000 * Math.Sin(t)), y = (int)(32768 + 14000 * Math.Sin(t * 0.7));
                        slot.WriteGun(ref frame, x, y, (byte)(InputDeviceSlot.GunOnScreen | (pulse ? InputDeviceSlot.GunTrigger : 0) | (start ? InputDeviceSlot.GunStart : 0)));
                        break;
                    }
                    case InputDeviceKind.Mouse or InputDeviceKind.Trackball:
                        slot.WriteMotion(ref frame, still ? 0 : (int)Math.Round(3 * Math.Cos(t)), still ? 0 : (int)Math.Round(3 * Math.Sin(t)), pulse ? InputDeviceSlot.MouseLeft : (byte)0);
                        break;
                    case InputDeviceKind.Axis:
                        // a paddle swept from end to end and back every 9 seconds or so
                        slot.WriteMotion(ref frame, (int)Math.Round(128 + 120 * Math.Sin(t)), 0, pulse ? InputDeviceSlot.MouseLeft : (byte)0);
                        break;
                    case InputDeviceKind.Dial:
                        slot.WriteMotion(ref frame, still ? 0 : (int)Math.Round(4 * Math.Cos(t)), 0, pulse ? InputDeviceSlot.MouseLeft : (byte)0);
                        break;
                }
            }
            core.ApplyInput(frame);
            core.RunFrame();
            uint h = 2166136261;
            var fb = core.FrameBuffer;
            for (int k = 0; k < fb.Length; k += 7) h = (h ^ fb[k]) * 16777619;
            if (h != lastHash) changes++;
            lastHash = h;
            if ((f + 1) % 300 == 0)
            {
                int w = core.FrameWidth, hh = core.FrameHeight;
                var px = new uint[w * hh];
                for (int k = 0; k < px.Length; k++) px[k] = 0xFF000000 | fb[k];
                CompatTest.Png.Save(px, Path.Combine(outDir, $"f{f + 1:D5}.png"), w, hh);
            }
        }
        Console.WriteLine($"{frames} frames, the picture changed on {changes}; pictures in {outDir}");
        return 0;
    }

    /// <summary>An NES game with the devices its header or the game database names (the Famicom expansion devices): the mat's
    /// buttons pressed one after another, the pen or gun swept over the picture, the paddle or lever swept.</summary>
    static int NesGame(string path, int frames, string outDir, bool still)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, path));
        var cfg = InputDb.Suggest(nes.Cart!) ?? default;
        nes.InputConfig = cfg;
        Console.WriteLine($"ports {cfg.Port1} / {cfg.Port2}, expansion {cfg.Expansion}");
        int changes = 0;
        uint lastHash = 0;
        for (int f = 0; f < frames; f++)
        {
            double t = still ? 0 : f / 90.0;
            bool pulse = f % 60 < 4, start = f % 120 >= 60 && f % 120 < 64;
            var p = new PortInput
            {
                Pad1 = (byte)((start ? Controller.Start : 0) | (pulse ? Controller.A : 0)),
                PowerPad = (ushort)(still ? 0 : 1 << (f / 15 % 12)),
                ZapperX = (byte)(128 + 100 * Math.Sin(t)), ZapperY = (byte)(120 + 80 * Math.Sin(t * 0.7)),
                Paddle = (byte)(128 + 120 * Math.Sin(t)),
                Flags = (byte)(PortInput.FlagZapperAim | (pulse ? PortInput.FlagTrigger : 0) | (f % 30 < 20 ? PortInput.FlagPaddleButton : 0)),
            };
            nes.ApplyInput(p);
            nes.RunFrame();
            uint h = 2166136261;
            var fb = ((IConsoleCore)nes).FrameBuffer;
            for (int k = 0; k < fb.Length; k += 7) h = (h ^ fb[k]) * 16777619;
            if (h != lastHash) changes++;
            lastHash = h;
            if ((f + 1) % 300 == 0)
            {
                var px = new uint[fb.Length];
                for (int k = 0; k < px.Length; k++) px[k] = 0xFF000000 | fb[k];
                CompatTest.Png.Save(px, Path.Combine(outDir, $"f{f + 1:D5}.png"), ((IConsoleCore)nes).FrameWidth, ((IConsoleCore)nes).FrameHeight);
            }
        }
        Console.WriteLine($"{frames} frames, the picture changed on {changes}; pictures in {outDir}");
        return 0;
    }

    static uint StartMask(InputLayout layout)
    {
        var b = layout.Ports[0].Buttons;
        for (int i = 0; i < b.Count; i++) if (b[i] is "Start" or "Run" or "Reset") return 1u << i; // Reset: the 2600's Game Reset switch starts a game
        return 0;
    }

    // ------------------------------------------------------------------ the shared kinds

    static void Shared()
    {
        var gun = new InputDeviceSlot("Gun", InputDeviceKind.LightGun, 0, 20);
        var f = new InputFrame();
        gun.WriteGun(ref f, 0x1234, 0xFEDC, InputDeviceSlot.GunTrigger | InputDeviceSlot.GunOnScreen);
        Check(f[20] == 0x34 && f[21] == 0x12 && f[22] == 0xDC && f[23] == 0xFE && f[24] == 3, "gun: X and Y little-endian fractions, then the buttons");
        var (x, y, on) = gun.AimIn(f, 256, 224);
        Check(x == 0x1234 * 256 >> 16 && y == 0xFEDC * 224 >> 16 && on, $"gun: the aim in a 256x224 picture is ({x}, {y})");
        var mouse = new InputDeviceSlot("Mouse", InputDeviceKind.Mouse, 0, 30);
        mouse.WriteMotion(ref f, -5, 7, InputDeviceSlot.MouseLeft);
        var (dx, dy) = mouse.Motion(f);
        Check(dx == -5 && dy == 7 && mouse.Buttons(f) == 1 && InputDeviceSlot.SizeOf(InputDeviceKind.Mouse) == 3, "mouse: signed deltas and buttons in 3 bytes");
        var plug = new InputPlug("Port 2", ["Pad", "Mouse", "Gun"], 10, 4);
        var g = new InputFrame();
        plug.Write(ref g, 2);
        Check(g[10] == 0x20 && plug.Read(g) == 2, "plug: the choice in its nibble");
        g[10] = 0x90;
        Check(plug.Read(g) == 0, "plug: a choice out of range reads as the first");
        var layout = SnesInputLayout.Instance;
        var h = new InputFrame();
        layout.Plugs[1].Write(ref h, Snes.Port2SuperScope);
        Check(SnesInputLayout.GunSlots[0].Live(layout, h) && !SnesInputLayout.GunSlots[1].Live(layout, h) && !SnesInputLayout.MouseSlots[1].Live(layout, h),
            "slot: live only with its port's choice (the Super Scope takes gun 1, not gun 2 or the mouse)");
        Check(layout.Controls.Any(c => c.Name.Contains("Trigger", StringComparison.Ordinal)), "layout: the devices' controls are in the input display's list");
    }

    // ------------------------------------------------------------------ the host's sampler

    static void Sampler()
    {
        var layout = SnesInputLayout.Instance;
        var s = new DeviceSampler();
        s.SetPlug(1, Snes.Port2SuperScope);
        s.AimAtPixel(0, 128, 100, 256, 224);
        s.SetPointerButtons(0, DeviceSampler.PointerLeft);
        var f = new InputFrame();
        s.Fill(ref f, layout);
        var (x, y, on) = SnesInputLayout.GunSlots[0].AimIn(f, 256, 224);
        byte b = SnesInputLayout.GunSlots[0].Buttons(f);
        Check(layout.Plugs[1].Read(f) == Snes.Port2SuperScope && x == 128 && y == 100 && on && (b & InputDeviceSlot.GunTrigger) != 0,
            $"sampler: the pointer's pixel and button reach the gun's slot ({x}, {y}, buttons {b:X2})");
        s.SetPointerButtons(0, DeviceSampler.PointerRight);
        f = new InputFrame();
        s.Fill(ref f, layout);
        b = SnesInputLayout.GunSlots[0].Buttons(f);
        Check((b & InputDeviceSlot.GunTrigger) != 0 && (b & InputDeviceSlot.GunOnScreen) == 0, "sampler: the right button shoots off the screen (a reload)");
        s.SetPointerButtons(0, 0);
        s.SetPad(0, DevicePad.Right);
        s.Aim(0, -1, -1);
        f = new InputFrame();
        s.Fill(ref f, layout);
        var aim = SnesInputLayout.GunSlots[0].Aim(f);
        Check(aim.X == 32768 + DeviceSampler.PadAimStep && aim.Y == 32768, $"sampler: the pad's d-pad moves the aim from the centre ({aim.X}, {aim.Y})");
        s.SetPad(0, DevicePad.None);

        s.SetPlug(1, Snes.Port2Mouse);
        s.MoveMouse(1, 200, -3);
        f = new InputFrame();
        s.Fill(ref f, layout);
        var (dx, dy) = SnesInputLayout.MouseSlots[1].Motion(f);
        f = new InputFrame();
        s.Fill(ref f, layout);
        var (dx2, _) = SnesInputLayout.MouseSlots[1].Motion(f);
        Check(dx == 127 && dy == -3 && dx2 == 73, $"sampler: mouse movement past a byte carries to the next frame ({dx}, {dy}, then {dx2})");
        f = new InputFrame();
        s.Fill(ref f, layout);
        Check(SnesInputLayout.MouseSlots[1].Motion(f) == (0, 0), "sampler: the movement is taken once");
        s.SetPlug(1, Snes.Port2Pad);
        s.MoveMouse(1, 9, 9);
        f = new InputFrame();
        s.Fill(ref f, layout);
        Check(SnesInputLayout.MouseSlots[1].Motion(f) == (0, 0) && f[15] == 0, "sampler: a slot that is not plugged stays zero");
        s.SetPlug(1, Snes.Port2Multitap);
        s.SetPort(4, 0x0ABC);
        f = new InputFrame();
        s.Fill(ref f, layout);
        Check(layout.GetButtons(f, 4) == 0x0ABC && layout.GetButtons(f, 2) == 0, "sampler: player 5's pad reaches pad 5 of the frame (players 3-4 not set stay zero)");
    }

    // ------------------------------------------------------------------ movies

    static void Movies()
    {
        var m = new Movie { System = ConsoleSystem.SuperNes };
        for (int i = 0; i < 40; i++)
        {
            var f = new InputFrame();
            f[0] = (byte)i;
            SnesInputLayout.Instance.Plugs[1].Write(ref f, Snes.Port2TwoJustifiers);
            SnesInputLayout.GunSlots[1].WriteGun(ref f, i * 1000, 30000, InputDeviceSlot.GunOnScreen);
            f[InputFrame.MediaOffset] = (byte)(i == 7 ? 3 : 0);
            m.Frames.Add(PortInput.FromFrame(f));
        }
        var back = Movie.FromBytes(m.ToBytes());
        bool same = back.Frames.Count == 40;
        for (int i = 0; same && i < 40; i++) same = back.Frames[i].ToFrame() == m.Frames[i].ToFrame();
        Check(same, "movie: 64-byte frames (plugs, the second Justifier, the media byte) round-trip");

        // an earlier movie: tail format 1, 20 bytes a frame, the media command in its last two
        var old = new Movie { System = ConsoleSystem.Msx };
        for (int i = 0; i < 10; i++)
        {
            var p = new PortInput { Pad1 = (byte)i };
            old.Frames.Add(p);
        }
        byte[] bytes = old.ToBytes();
        // no tail yet (empty tails are not written): build format 1 by hand and append it as the file's last extension
        const int t = InputFrame.EarlierSize - InputFrame.PadBytes;
        var raw = new byte[10 * t];
        for (int i = 0; i < 10; i++) { raw[0 * 10 + i] = (byte)(0x40 + i); raw[17 * 10 + i] = 0x11; raw[18 * 10 + i] = (byte)(i == 4 ? 2 : 0); raw[19 * 10 + i] = (byte)i; }
        byte[] withOld = AppendTail(bytes, 1, raw);
        var loaded = Movie.FromBytes(withOld);
        var fr = loaded.Frames[4].ToFrame();
        Check(fr[12] == 0x44 && fr[12 + 17] == 0x11 && fr[InputFrame.MediaOffset] == 2 && fr[InputFrame.MediaOffset + 1] == 4 && fr[12 + 18] == 0 && fr[12 + 19] == 0,
            "movie: an earlier movie's 20-byte tail loads, its media command moved to the new frame's end");
    }

    /// <summary>The movie with one more extension block, "tail", of <paramref name="format"/>: the file's extension count is the u16
    /// after the payload, so it is rebuilt from the movie's own blocks.</summary>
    static byte[] AppendTail(byte[] movie, byte format, byte[] raw)
    {
        var comp = new MemoryStream();
        using (var z = new System.IO.Compression.BrotliStream(comp, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(raw);
        var block = new byte[5 + comp.Length];
        block[0] = format;
        BitConverter.TryWriteBytes(block.AsSpan(1), raw.Length);
        comp.ToArray().CopyTo(block, 5);
        // find the extension count: parse the header the way Movie.FromBytes does
        using var r = new BinaryReader(new MemoryStream(movie), Encoding.UTF8);
        r.ReadBytes(4); r.ReadUInt16(); r.ReadUInt32(); r.ReadByte();
        byte start = r.ReadByte();
        r.ReadBytes(16); r.ReadBytes(4); r.ReadInt32(); r.ReadUInt32(); r.ReadString(); r.ReadString();
        if (start == 1) r.ReadBytes(r.ReadInt32());
        r.ReadByte(); r.ReadInt32();
        int stored = r.ReadInt32();
        r.BaseStream.Position += stored;
        int countAt = (int)r.BaseStream.Position;
        int count = r.ReadUInt16();
        var o = new MemoryStream();
        o.Write(movie, 0, countAt);
        var w = new BinaryWriter(o, Encoding.UTF8);
        w.Write((ushort)(count + 1));
        w.Write(movie, countAt + 2, movie.Length - countAt - 2);
        w.Write("tail"); w.Write(block.Length); w.Write(block);
        w.Flush();
        return o.ToArray();
    }

    // ------------------------------------------------------------------ netplay

    static void NetplayFrames()
    {
        var layout = SnesInputLayout.Instance;
        // two Justifiers: player 1 the blue one, player 2 the pink one, each sent as the player's own gun
        var live = new InputFrame[2];
        for (int p = 0; p < 2; p++)
        {
            var f = new InputFrame();
            layout.Plugs[1].Write(ref f, Snes.Port2TwoJustifiers);
            layout.SetButtons(ref f, 0, (uint)(0x100 << p));
            SnesInputLayout.GunSlots[0].WriteGun(ref f, 1000 + p, 2000 + p, (byte)(InputDeviceSlot.GunOnScreen | (p == 1 ? InputDeviceSlot.GunTrigger : 0)));
            live[p] = layout.ForPlayer(p, f);
        }
        var merged = layout.Merge(live);
        var a0 = SnesInputLayout.GunSlots[0].Aim(merged);
        var a1 = SnesInputLayout.GunSlots[1].Aim(merged);
        Check(a0.X == 1000 && a1.X == 1001 && a1.Y == 2001 && (SnesInputLayout.GunSlots[1].Buttons(merged) & InputDeviceSlot.GunTrigger) != 0,
            $"netplay: each player's own gun lands in that player's slot ({a0.X}, {a1.X})");
        Check(layout.GetButtons(merged, 0) == 0x100 && layout.GetButtons(merged, 1) == 0x200, "netplay: and each pad in its port");

        // five players on the Multiplayer 5: player k's pad (sent as its own pad 1) lands in pad k+1
        var five = new InputFrame[5];
        for (int p = 0; p < 5; p++)
        {
            var f = new InputFrame();
            layout.SetButtons(ref f, 0, (uint)(1 << p));
            five[p] = layout.ForPlayer(p, f);
        }
        var m5 = layout.Merge(five);
        bool order = true;
        for (int p = 0; p < 5; p++) order &= layout.GetButtons(m5, p) == 1u << p;
        Check(order, "netplay: five players' pads in player order");
        Check(NetplaySession.MaxPlayers >= 8 && NetplaySession.ProtocolVersion >= 31, "netplay: eight players and the 64-byte frame's protocol");
    }

    // ------------------------------------------------------------------ arcade

    static void Arcade()
    {
        var sw = new ArcadePanel.Switches();
        sw.InsertCoin(1);
        int frames = 0;
        while ((sw.Sample() & ArcadePanel.Coin2) != 0) frames++;
        Check(frames == 8, $"panel: a coin pulse lasts 8 frames ({frames})");
        sw.Hold(ArcadePanel.Service | ArcadePanel.Coin1);
        Check(sw.Sample() == (ArcadePanel.Service | ArcadePanel.Coin1), "panel: held switches");
        sw.Clear();

        // the 4-way restrictor: a direction joining the held one takes over; a diagonal from nothing takes the vertical
        int prev = JammaInputLayout.Up;
        int r = JammaInputLayout.Restrict4Way(JammaInputLayout.Up | JammaInputLayout.Right, prev);
        int r2 = JammaInputLayout.Restrict4Way(JammaInputLayout.Down | JammaInputLayout.Left, 0);
        Check(r == JammaInputLayout.Right && r2 == JammaInputLayout.Down && JammaInputLayout.Restrict4Way(JammaInputLayout.Right | JammaInputLayout.Button3, prev) == (JammaInputLayout.Right | JammaInputLayout.Button3),
            $"jamma: 4-way restrictor ({r:X}, {r2:X})");
        var j = new JammaInputLayout();
        Check(j.Ports.Count == 4 && j.Ports[0].Buttons.Count >= 11 && j.Controls.Any(c => c.Name.Contains("Coin 4", StringComparison.Ordinal)),
            "jamma: four players of stick, six buttons and Start; four coins");

        // the Vs. System reads its coins from the frame's panel byte
        var rom = new byte[16 + 0x8000 + 0x2000];
        rom[0] = (byte)'N'; rom[1] = (byte)'E'; rom[2] = (byte)'S'; rom[3] = 0x1A; rom[4] = 2; rom[5] = 1; rom[7] = 0x01;
        rom[16] = 0x4C; rom[17] = 0x00; rom[18] = 0x80;
        for (int v = 0x7FFA; v <= 0x7FFF; v += 2) { rom[16 + v] = 0x00; rom[16 + v + 1] = 0x80; }
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, rom));
        Check(nes.Vs != null, "vs: a Vs. System header makes the cabinet");
        if (nes.Vs == null) return;
        var p0 = new PortInput();
        p0.Tail[NesInputLayout.PanelByte - PortInput.Size] = ArcadePanel.Coin2 | ArcadePanel.Service;
        nes.ApplyInput(p0);
        int bits = nes.CpuRead(0x4016);
        nes.ApplyInput(new PortInput());
        int none = nes.CpuRead(0x4016);
        Check((bits & 0x44) == 0x44 && (bits & 0x20) == 0 && (none & 0x64) == 0, $"vs: coin 2 and service from the frame reach $4016 bits 6 and 2 (${bits:X2}, then ${none:X2})");
    }

    // ------------------------------------------------------------------ Super NES (fullsnes "SNES Controllers")

    static Snes SnesConsole()
    {
        var snes = new Snes();
        snes.Load(SnesMsuTest.MakeRom());
        return snes;
    }

    static void Apply(Snes s, int plug1, int plug2, Action<InputFrame[]>? fill = null)
    {
        var f = new InputFrame[1];
        SnesInputLayout.Instance.Plugs[0].Write(ref f[0], plug1);
        SnesInputLayout.Instance.Plugs[1].Write(ref f[0], plug2);
        fill?.Invoke(f);
        ((IConsoleCore)s).ApplyInput(f[0]);
    }

    static void Strobe(Snes s) { s.Write(0x4016, 1); s.Write(0x4016, 0); }

    /// <summary><paramref name="n"/> bits of a data line, the first read in the top bit.</summary>
    static uint Read(Snes s, uint addr, int bit, int n)
    {
        uint r = 0;
        for (int i = 0; i < n; i++) r = r << 1 | (uint)(s.Read(addr) >> bit & 1);
        return r;
    }

    static void SuperNes()
    {
        var s = SnesConsole();
        // pad: B Y Select Start Up Down Left Right A X L R, then the ID 0000, then ones
        Apply(s, Snes.Port1Pad, Snes.Port2Pad, f => SnesInputLayout.Instance.SetButtons(ref f[0], 0, 0b1000_0000_0101));
        Strobe(s);
        Check(Read(s, 0x4016, 0, 16) == 0b1010_0000_0001_0000 && Read(s, 0x4016, 0, 4) == 0xF, "snes pad: B, Start, R first-to-last, the ID 0000, then ones");

        // mouse in port 2: right 5, up 3, left button, slow
        Apply(s, Snes.Port1Pad, Snes.Port2Mouse, f => SnesInputLayout.MouseSlots[1].WriteMotion(ref f[0], 5, -3, InputDeviceSlot.MouseLeft));
        Strobe(s);
        uint m = Read(s, 0x4017, 0, 32);
        // 8 zeros, R=0, L=1, speed 00, 0001, up=1 + 0000011, left=0 + 0000101
        Check(m == 0x0041_8305, $"snes mouse: buttons, speed 0, ID 0001, then up 3 and right 5 (${m:X8})");
        Strobe(s);
        uint again = Read(s, 0x4017, 0, 32);
        Check(again == 0x0041_8000, $"snes mouse: the movement is reported once, the direction bits keep the last (${again:X8})");
        // the sensitivity steps with a clock while the strobe is high
        s.Write(0x4016, 1); s.Read(0x4017); s.Write(0x4016, 0);
        Strobe(s);
        uint sp = Read(s, 0x4017, 0, 16);
        s.Write(0x4016, 1); s.Read(0x4017); s.Read(0x4017); s.Write(0x4016, 0);
        Strobe(s);
        uint sp0 = Read(s, 0x4017, 0, 16);
        Check(sp == 0x0051 && sp0 == 0x0041, $"snes mouse: a clock with the strobe high steps the speed 0, 1, 2, 0 (${sp:X4}, then ${sp0:X4})");

        // the Multiplayer 5 in port 2: IOBit high, pads 2 / 3 on lines 1 / 2; low, pads 4 / 5
        Apply(s, Snes.Port1Pad, Snes.Port2Multitap, f =>
        {
            for (int p = 1; p < 5; p++) SnesInputLayout.Instance.SetButtons(ref f[0], p, (uint)(1 << (p - 1)));
        });
        s.Write(0x4016, 1);
        bool detect = (s.Read(0x4017) & 2) != 0;
        s.Write(0x4016, 0);
        s.Write(0x4201, 0x80);
        var (p2, p3) = ReadBoth(s, 0x4017, 12);
        s.Write(0x4201, 0x00);
        var (p4, p5) = ReadBoth(s, 0x4017, 12);
        s.Write(0x4201, 0xFF);
        Check(detect && p2 == 0x800 && p3 == 0x400 && p4 == 0x200 && p5 == 0x100, $"snes multitap: line 2 reads 1 with the strobe high; pads 2-5 in order (${p2:X3} ${p3:X3} ${p4:X3} ${p5:X3})");

        // the Justifier: 12 zeros, 1110, 55h, then gun 1's trigger and 'gun 1 latched last'
        Apply(s, Snes.Port1Pad, Snes.Port2Justifier, f => SnesInputLayout.GunSlots[0].WriteGun(ref f[0], 0, 0, InputDeviceSlot.GunTrigger));
        Strobe(s);
        uint j = Read(s, 0x4017, 0, 32);
        Check(j == 0x000E_5588, $"snes justifier: ID 1110 and 55h, trigger 1 and the gun flag (${j:X8})");

        // the Super Scope against a bright and a dark picture: white backdrop, display on, IOBit high
        foreach (bool bright in new[] { true, false })
        {
            var g = SnesConsole();
            g.Write(0x2121, 0); g.Write(0x2122, bright ? (byte)0xFF : (byte)0); g.Write(0x2122, bright ? (byte)0x7F : (byte)0);
            g.Write(0x2100, 0x0F);
            g.Write(0x4201, 0x80);
            g.RunFrame();
            var sampler = new DeviceSampler();
            sampler.SetPlug(1, Snes.Port2SuperScope);
            sampler.AimAtPixel(0, 100, 80, 256, 224);
            sampler.SetPad(0, DevicePad.Fire);
            var f = new InputFrame();
            sampler.Fill(ref f, SnesInputLayout.Instance);
            ((IConsoleCore)g).ApplyInput(f);
            Strobe(g);
            uint report = Read(g, 0x4017, 0, 16);
            g.Read(0x213F); // clear the latch flag
            g.RunFrame();
            bool latched = (g.Read(0x213F) & 0x40) != 0;
            int h = g.Read(0x213C) | (g.Read(0x213C) & 1) << 8, v = g.Read(0x213D) | (g.Read(0x213D) & 1) << 8;
            if (bright)
            {
                Check(report == 0x82FF, $"snes super scope: Fire with Offscreen before any latch, then the ID ones (${report:X4})");
                Check(latched && h == 140 && v == 81, $"snes super scope: a bright target latches X+40, Y+1 ({h}, {v})");
            }
            else Check(!latched, "snes super scope: a dark picture does not latch");
        }

        // the game picks the device: a title in fullsnes's Super Scope list
        var title = SnesMsuTest.MakeRom();
        Encoding.ASCII.GetBytes("SUPER SCOPE 6        ").CopyTo(title, 0x7FC0);
        var sc = new Snes();
        sc.Load(title);
        Check(sc.SuggestedPlugs() is [-1, Snes.Port2SuperScope], "snes: Super Scope 6 asks for the Super Scope in port 2");
        Check(SnesConsole().SuggestedPlugs() == null, "snes: an ordinary game asks for nothing");

        // a state mid-stream keeps the position
        var st = SnesConsole();
        Apply(st, Snes.Port1Pad, Snes.Port2Mouse, f => SnesInputLayout.MouseSlots[1].WriteMotion(ref f[0], 5, -3, InputDeviceSlot.MouseLeft));
        Strobe(st);
        Read(st, 0x4017, 0, 10);
        byte[] state = st.SaveState();
        uint rest = Read(st, 0x4017, 0, 22);
        st.LoadState(state);
        Check(Read(st, 0x4017, 0, 22) == rest, "snes: a state keeps a device's stream position");
    }

    /// <summary>Data lines 1 and 2 of <paramref name="count"/> clocks of a port, first bit as the MSB (each read clocks both).</summary>
    static (uint Line1, uint Line2) ReadBoth(Snes s, uint address, int count)
    {
        uint a = 0, b = 0;
        for (int i = 0; i < count; i++)
        {
            int v = s.Read(address);
            a = a << 1 | (uint)(v & 1);
            b = b << 1 | (uint)(v >> 1 & 1);
        }
        return (a, b);
    }

    // ------------------------------------------------------------------ Mega Drive (Plutiedev, Eke-Eke)

    static Md MdConsole(int plug1, int plug2, Action<InputFrame[]>? fill = null)
    {
        var md = new Md { DiscardOutput = true };
        md.Load(MdTest.TinyRom(), "input.md");
        var f = new InputFrame[1];
        MdInputLayout.Instance.Plugs[0].Write(ref f[0], plug1);
        MdInputLayout.Instance.Plugs[1].Write(ref f[0], plug2);
        fill?.Invoke(f);
        ((IConsoleCore)md).ApplyInput(f[0]);
        return md;
    }

    /// <summary>The handshake's nibbles: TH low with TR high, then each TR change; TL (bit 4) must follow TR.</summary>
    static (int[] Nibbles, bool TlFollows) Handshake(Md md, uint data, uint ctrl, int count)
    {
        md.Write8(ctrl, 0x60); md.Write8(data, 0x60);
        var n = new int[count];
        bool tl = true;
        for (int i = 0; i < count; i++)
        {
            byte w = i == 0 ? (byte)0x20 : (i & 1) != 0 ? (byte)0x00 : (byte)0x20;
            md.Write8(data, w);
            byte r = md.Read8(data);
            n[i] = r & 0xF;
            tl &= ((r >> 4) & 1) == ((w >> 5) & 1);
        }
        md.Write8(data, 0x60);
        return (n, tl);
    }

    static void MegaDrive()
    {
        // the Mega Mouse in port 2: right 5, up 3, left button: 1011 1111 1111, signs 0000, buttons 0001, X 05, Y 03
        var md = MdConsole(Md.Port1Pad, Md.Port2Mouse, f => MdInputLayout.MouseSlots[1].WriteMotion(ref f[0], 5, -3, InputDeviceSlot.MouseLeft));
        md.Write8(0xA1000B, 0x60); md.Write8(0xA10005, 0x60);
        int idle = md.Read8(0xA10005) & 0xF;
        var (mouse, tl) = Handshake(md, 0xA10005, 0xA1000B, 9);
        Check(idle == 0 && tl && mouse.SequenceEqual([0xB, 0xF, 0xF, 0, 1, 0, 5, 0, 3]), $"md mouse: idle 0000, then {string.Join(" ", mouse.Select(v => v.ToString("X")))}; TL follows TR");
        var md2 = MdConsole(Md.Port1Pad, Md.Port2Mouse, f => MdInputLayout.MouseSlots[1].WriteMotion(ref f[0], -2, 4, 0));
        var (neg, _) = Handshake(md2, 0xA10005, 0xA1000B, 9);
        Check(neg[3] == 0b0011 && neg[5] == 0xF && neg[6] == 0xE && neg[7] == 0xF && neg[8] == 0xC, $"md mouse: left 2, down 4 set both signs, the bytes two's complement ({string.Join(" ", neg.Select(v => v.ToString("X")))})");
        var md3 = MdConsole(Md.Port1Pad, Md.Port2Mouse, f => MdInputLayout.MouseSlots[1].WriteMotion(ref f[0], -2, -4, 0));
        var (left, _) = Handshake(md3, 0xA10005, 0xA1000B, 9);
        Check(left[3] == 0b0001 && left[5] == 0xF && left[6] == 0xE && left[7] == 0 && left[8] == 4, $"md mouse: left 2, up 4 set the X sign alone ({string.Join(" ", left.Select(v => v.ToString("X")))})");

        // the Team Player in port 1: 0011 with TH high; header 1111 0000 0000 and four six-button kinds; then each pad's nibbles
        var tp = MdConsole(Md.Port1TeamPlayer, Md.Port2Pad, f =>
        {
            var l = MdInputLayout.Instance;
            l.SetButtons(ref f[0], 0, Md.ButtonUp); l.SetButtons(ref f[0], 1, Md.ButtonA); l.SetButtons(ref f[0], 2, Md.ButtonStart); l.SetButtons(ref f[0], 3, Md.ButtonMode);
        });
        tp.Write8(0xA10009, 0x60); tp.Write8(0xA10003, 0x60);
        int id = tp.Read8(0xA10003) & 0xF;
        var (tap, tl2) = Handshake(tp, 0xA10003, 0xA10009, 19);
        int[] want = [0xF, 0, 0, 1, 1, 1, 1, 0xE, 0xF, 0xF, 0xF, 0xB, 0xF, 0xF, 0x7, 0xF, 0xF, 0xF, 0x7];
        Check(id == 3 && tl2 && tap.SequenceEqual(want), $"md team player: players 1-4 in socket order ({string.Join(" ", tap.Select(v => v.ToString("X")))})");

        // the EA 4-Way Play: port 2 picks the pad port 1 reads; 7Ch reads the adapter's 00 in bits 1-0
        var ea = MdConsole(Md.Port1EaFourWay, Md.Port2Pad, f => MdInputLayout.Instance.SetButtons(ref f[0], 2, Md.ButtonRight));
        ea.Write8(0xA10009, 0x40); ea.Write8(0xA1000B, 0x7F); ea.Write8(0xA10003, 0x40);
        ea.Write8(0xA10005, 0x7C);
        int eaId = ea.Read8(0xA10003) & 3;
        ea.Write8(0xA10005, 0x2C);
        int p3 = ea.Read8(0xA10003) & 0xF;
        ea.Write8(0xA10005, 0x0C);
        int p1 = ea.Read8(0xA10003) & 0xF;
        Check(eaId == 0 && p3 == 0x7 && p1 == 0xF, $"md 4-way play: the ID, then player 3's Right on its own select (${p3:X}, player 1 ${p1:X})");

        // the Menacer: bits 3-0 Start C A B active high; a white picture latches the HV counter (register 0's M3, port 2's HL)
        foreach (bool bright in new[] { true, false })
        {
            var g = MdConsole(Md.Port1Pad, Md.Port2Menacer, f =>
                MdInputLayout.GunSlots[0].WriteGun(ref f[0], (int)((160L * 65536 + 32768) / 320), (int)((100L * 65536 + 32768) / 224),
                    InputDeviceSlot.GunOnScreen | InputDeviceSlot.GunTrigger));
            g.Write16(0xC00004, 0x8002); // register 0: M3 (HV counter stop on the external input)
            g.Write16(0xC00004, 0x8144); // display on
            g.Write16(0xC00004, 0x8C81); // H40
            g.Write16(0xC00004, 0x8700); // backdrop: palette 0 colour 0
            g.Write16(0xC00004, 0xC000); g.Write16(0xC00004, 0x0000);
            g.Write16(0xC00000, bright ? (ushort)0x0EEE : (ushort)0);
            g.Write8(0xA1000B, 0x80 | 0x30); // HL on, TR / TL outputs
            int buttons = g.Read8(0xA10005) & 0xF;
            g.RunFrame();
            ushort hv = g.Vdp.LatchedHv;
            if (bright)
            {
                Check(buttons == 0x2, $"md menacer: the trigger reads on bit 1 (A), active high (${buttons:X})");
                Check(g.Vdp.HvLatched && g.Vdp.ExternalPending && hv >> 8 == 100 && Math.Abs((hv & 0xFF) - 80) <= 1,
                    $"md menacer: a white picture raises the external input and latches line 100, H 80 (HV ${hv:X4})");
            }
            else Check(!g.Vdp.HvLatched && !g.Vdp.ExternalPending, "md menacer: a black picture does not");
        }

        // the game picks: "4" in the header's I/O field asks for the Team Player
        var rom = MdTest.TinyRom();
        rom[0x190] = (byte)'J'; rom[0x191] = (byte)'4';
        var hdr = new Md { DiscardOutput = true };
        hdr.Load(rom, "tap.md");
        Check(hdr.SuggestedPlugs() is [Md.Port1TeamPlayer, -1], "md: the I/O field's 4 asks for the Team Player in port 1");
    }

    // ------------------------------------------------------------------ PlayStation (psx-spx)

    static Psx Ps1Port(int plug, Action<InputFrame[]>? fill, ushort[]? players = null)
    {
        var m = Ps1Test.Machine(0x1000FFFF, 0);
        var f = new InputFrame[1];
        Ps1InputLayout.Instance.Plugs[0].Write(ref f[0], plug);
        fill?.Invoke(f);
        m.Sio.ApplyDevices(f[0], players ?? new ushort[8]);
        m.Write16(0x1F80104E, 0x88);
        m.Write16(0x1F801048, 0x0D);
        return m;
    }

    static byte[] Ps1Access(Psx m, params byte[] tx)
    {
        m.Write16(0x1F80104A, 0x1003);
        var r = new byte[tx.Length];
        for (int i = 0; i < tx.Length; i++) r[i] = Ps1Test.SioByte(m, tx[i]);
        m.Write16(0x1F80104A, 0);
        return r;
    }

    static string Hex(byte[] b) => string.Join(" ", b.Select(v => v.ToString("X2")));

    /// <summary>A PlayStation core on a stand-in ROM (the reset vector loops), with <paramref name="frame"/> applied: the apps' frame
    /// reaches the core the way a running game's does (frontendtest and androidinputtest drive the apps' input code into it).</summary>
    internal static Playstation Ps1With(in InputFrame frame)
    {
        var ps = new Playstation();
        Ps1Test.Boot(ps.Machine, 0x1000FFFF, 0);
        ps.ApplyInput(frame);
        ps.Machine.Write16(0x1F80104E, 0x88);
        ps.Machine.Write16(0x1F801048, 0x0D);
        return ps;
    }

    /// <summary>The keys (the wire's halfword, 0 = pressed) that socket <paramref name="socket"/> of the multitap in port
    /// <paramref name="port"/> answers in the long reply (psx-spx "Multitap", method 1).</summary>
    internal static ushort Ps1SocketKeys(Psx m, int port, int socket)
    {
        ushort cs = (ushort)(0x1003 | (port == 1 ? 0x2000 : 0)); // TX enable, /CS, DSR interrupt; bit 13 the port
        byte[] Access(byte[] tx)
        {
            m.Write16(0x1F80104A, cs);
            var r = new byte[tx.Length];
            for (int i = 0; i < tx.Length; i++) r[i] = Ps1Test.SioByte(m, tx[i]);
            m.Write16(0x1F80104A, 0);
            return r;
        }
        Access([0x01, 0x42, 0x01, 0, 0]); // asks for the long reply
        var lng = Access([0x01, 0x42, 0, .. new byte[32]]);
        return (ushort)(lng[5 + socket * 8] | lng[6 + socket * 8] << 8);
    }

    static void PlayStation()
    {
        // the mouse: ID 12h 5Ah, buttons (left at bit 11 of the halfword, 0 = pressed), X and Y motion
        var m = Ps1Port(Sio.PlugMouse, f => Ps1InputLayout.MouseSlots[0].WriteMotion(ref f[0], 5, -3, InputDeviceSlot.MouseLeft));
        var r = Ps1Access(m, 0x01, 0x42, 0, 0, 0, 0, 0);
        Check(r.SequenceEqual(new byte[] { 0xFF, 0x12, 0x5A, 0xFF, 0xF4, 0x05, 0xFD }), $"ps1 mouse: {Hex(r)}");

        // the GunCon on a white display: ID 63h, the trigger on bit 13, X in 8 MHz clocks of the display range, Y in lines
        foreach (bool bright in new[] { true, false })
        {
            var g = Ps1Port(Sio.PlugGunCon, f => Ps1InputLayout.GunSlots[0].WriteGun(ref f[0], 32768, 32768, InputDeviceSlot.GunOnScreen | InputDeviceSlot.GunTrigger));
            Array.Fill(g.Gpu.Vram, bright ? (ushort)0x7FFF : (ushort)0);
            var gr = Ps1Access(g, 0x01, 0x42, 0, 0, 0, 0, 0, 0, 0);
            int x = gr[5] | gr[6] << 8, y = gr[7] | gr[8] << 8;
            int wantX = (int)((0x200 + 2560 / 2) * 8000000L / 53693175);
            if (bright) Check(gr[1] == 0x63 && gr[2] == 0x5A && gr[3] == 0xFF && gr[4] == 0xDF && x == wantX && y == 0x10 + 120, $"ps1 guncon: {Hex(gr)} (X {x}, Y {y})");
            else Check(x == 1 && y == 0x0A, $"ps1 guncon: a dark display reads 'no light' (X {x}, Y {y})");
        }

        // the multitap in port 1: a request in the third byte, then the long reply of the four sockets in player order
        var players = new ushort[8];
        for (int k = 0; k < 4; k++) players[k] = (ushort)(1 << (12 + k));
        var t = Ps1Port(Sio.PlugMultitap, null, players);
        var first = Ps1Access(t, 0x01, 0x42, 0x01, 0, 0);
        var lng = Ps1Access(t, [0x01, 0x42, 0, .. new byte[32]]);
        bool order = lng[1] == 0x80 && lng[2] == 0x5A;
        for (int k = 0; k < 4; k++)
        {
            ushort keys = (ushort)(~players[k] | 0x06);
            order &= lng[3 + k * 8] == 0x41 && lng[4 + k * 8] == 0x5A && lng[5 + k * 8] == (byte)keys && lng[6 + k * 8] == (byte)(keys >> 8);
        }
        Check(first[1] == 0x41 && order, $"ps1 multitap: socket A short, then 80h 5Ah and sockets A-D ({Hex(lng[..11])} ...)");
        Check(t.Sio.PlayerOf(0, 3) == 3 && t.Sio.PlayerOf(1, 0) == 4, "ps1 multitap: port 1's sockets are players 1-4, port 2 player 5");
    }

    // ------------------------------------------------------------------ PC Engine (pce-devel PCE_Controller_Info)

    static void PcEngine()
    {
        var pce = new Pce();
        var f = new InputFrame();
        PceInputLayout.PortPlug.Write(ref f, Pce.PortMouse);
        PceInputLayout.Mouse.WriteMotion(ref f, -0x12, 0x05, InputDeviceSlot.MouseLeft);
        ((IConsoleCore)pce).ApplyInput(f);
        var nib = new List<int>();
        for (int scan = 0; scan < 4; scan++)
        {
            pce.Write(0x1FF000, 1); pce.Write(0x1FF000, 3); pce.Write(0x1FF000, 1); // CLR pulse with SEL high: the next scan
            nib.Add(pce.Read(0x1FF000) & 0xF);
            pce.Write(0x1FF000, 0);
            nib.Add(pce.Read(0x1FF000) & 0xF);
        }
        // left 12h reads as +12h (left positive), down 5 as -5 (FBh): X 1, 2 then Y F, B; SEL low the buttons, I pressed (1110)
        Check(nib.SequenceEqual([0x1, 0xE, 0x2, 0xE, 0xF, 0xE, 0xB, 0xE]), $"pce mouse: {string.Join(" ", nib.Select(v => v.ToString("X")))}");
    }

    // ------------------------------------------------------------------ Commodore 64 (the 1351's manual)

    static void Commodore()
    {
        var c = new C64();
        bool built;
        try { built = c.Input.Slots.Count == 8 && c.Input.Keyboard != null; }
        catch (ArgumentException) { built = false; }
        Check(built, "c64: the layout holds the keyboard, both mice, four paddles and two Koala Pads without overlapping");
        var f = new InputFrame();
        C64.MousePlugs[0].Write(ref f, C64.PortMouse);
        C64.MouseSlots[0].WriteMotion(ref f, 70, -5, InputDeviceSlot.MouseRight);
        ((IConsoleCore)c).ApplyInput(f);
        var bus = (Mos6502Core.IMos6502Bus)c;
        bus.Write(0xDC02, 0xFF); bus.Write(0xDC00, 0x40); // port A selects port 1's POT lines
        int x = bus.Read(0xD419), y = bus.Read(0xD41A);
        bus.Write(0xDC00, 0x80);
        int x2 = bus.Read(0xD419);
        bus.Write(0xDC02, 0x00);
        int up = bus.Read(0xDC01) & 1;
        Check(x == (70 & 0x3F) << 1 && y == (5 & 0x3F) << 1 && x2 == 0xFF && up == 0,
            $"c64 1351: POT X / POT Y = position mod 64 times 2 on port 1 (${x:X2} ${y:X2}), none on port 2 (${x2:X2}); the right button pulls up");
    }
}
