using GbaCore;
using GbCore;
using NesCore;
using NesCore.Display;
using NesCore.Scripting;
using NesCore.Systems;
using SnesCore;

/// <summary>
/// The input display (NesCore.InputDisplay*): each system's text line from synthetic input, devices described by the layout (the NES
/// light gun, a made-up tilt sensor), the controller drawings' geometry (buttons inside the case and apart, labels inside their
/// buttons), the arrangement in every corner, size and picture (parts apart, inside the picture, shrunk when needed) and its pixels at
/// several output sizes, the settings round trip (Android text, desktop JSON, old files) and the per-frame cost (no allocation once a
/// state was drawn). <c>frontendtest --out dir</c> also writes contact sheets of every system in both modes.
/// </summary>
static partial class FrontendTest
{
    static readonly (string Name, ConsoleSystem System, InputLayout Layout, int W, int H)[] IdSystems =
    [
        ("nes", ConsoleSystem.Nes, NesInputLayout.Instance, 256, 240),
        ("gb", ConsoleSystem.GameBoy, GbInputLayout.Instance, 160, 144),
        ("snes", ConsoleSystem.SuperNes, SnesInputLayout.Instance, 256, 224),
        ("gba", ConsoleSystem.GameBoyAdvance, GbaInputLayout.Instance, 240, 160),
        ("sms", ConsoleSystem.MasterSystem, SmsCore.SmsInputLayout.MasterSystem, 256, 192),
        ("gg", ConsoleSystem.GameGear, SmsCore.SmsInputLayout.GameGear, 160, 144),
        ("vb", ConsoleSystem.VirtualBoy, VbCore.VbInputLayout.Instance, 384, 224),
        ("pm", ConsoleSystem.PokemonMini, PmCore.PmInputLayout.Instance, 96, 64),
        ("gw", ConsoleSystem.GameAndWatch, GwCore.GwInputLayout.Instance, GwCore.Gw.FrameWidth, GwCore.Gw.FrameHeight),
        ("md", ConsoleSystem.MegaDrive, MdCore.MdInputLayout.Instance, 320, 224),
        ("pce", ConsoleSystem.PcEngine, PceCore.PceInputLayout.Instance, 256, 240),
    ];

    /// <summary>The buttons of <paramref name="names"/> the port has (the Sega pads have 1 / 2 and Pause where others have A / B).</summary>
    static uint MaskOf(InputLayout l, int port, params string[] names) =>
        Mask(l, port, names.Where(n => l.Ports[port].Buttons.Contains(n)).ToArray());

    static uint Mask(InputLayout l, int port, params string[] names)
    {
        uint m = 0;
        foreach (var n in names)
        {
            int i = -1;
            for (int k = 0; k < l.Ports[port].Buttons.Count; k++) if (l.Ports[port].Buttons[k] == n) i = k;
            if (i < 0) throw new ArgumentException("no button " + n);
            m |= 1u << i;
        }
        return m;
    }

    static InputDisplayState IdState(InputLayout l, int ports, int devices, params uint[] buttons)
    {
        var f = new InputFrame();
        for (int i = 0; i < buttons.Length; i++) l.SetButtons(ref f, i, buttons[i]);
        return new InputDisplayState(f, ports, devices);
    }

    static void InputDisplayTests(string? outDir)
    {
        IdText();
        IdDevices();
        IdShapes();
        IdArrange();
        IdPixels(outDir);
        IdSettings();
        IdCost();
        IdBindingDiagram();
    }

    /// <summary>The controller setup screens' diagram (NesCore.BindingDiagram): for each console's button list (as the setup screen
    /// lists them, turbo included) and several sizes, the boxes inside and apart, the drawing between the columns, every box and every
    /// drawn button hit-testing to its own button (nothing else), lines only for buttons on the drawing, held buttons lit.</summary>
    static void IdBindingDiagram()
    {
        string[] nes = ["Up", "Down", "Left", "Right", "A", "B", "Select", "Start", "Turbo A", "Turbo B"];
        foreach (var (sys, names) in new (ConsoleSystem, string[])[]
                 {
                     (ConsoleSystem.Nes, nes), (ConsoleSystem.GameBoy, nes),
                     (ConsoleSystem.SuperNes, ["Up", "Down", "Left", "Right", "A", "B", "X", "Y", "L", "R", "Select", "Start"]),
                     (ConsoleSystem.GameBoyAdvance, ["Up", "Down", "Left", "Right", "A", "B", "L", "R", "Select", "Start"]),
                     (ConsoleSystem.MasterSystem, ["Up", "Down", "Left", "Right", "2", "1", "Pause (second key)", "Pause", "Turbo 2", "Turbo 1"]),
                     (ConsoleSystem.GameGear, ["Up", "Down", "Left", "Right", "2", "1", "Start (second key)", "Start", "Turbo 2", "Turbo 1"]),
                     (ConsoleSystem.VirtualBoy, ["Left Up", "Left Down", "Left Left", "Left Right", "Right Up", "Right Down", "Right Left", "Right Right",
                         "A", "B", "L", "R", "Select", "Start"]),
                     (ConsoleSystem.PokemonMini, ["Up", "Down", "Left", "Right", "A", "B", "C", "Power", "Turbo A", "Turbo B", "Shake"]),
                     (ConsoleSystem.GameAndWatch, ["Up", "Down", "Left", "Right", "Action", "Time", "Game B", "Game A", "Turbo Action", "Alarm"]),
                     (ConsoleSystem.MegaDrive, ["Up", "Down", "Left", "Right", "A", "B", "C", "X", "Y", "Z", "Start", "Mode"]),
                     (ConsoleSystem.PcEngine, ["Up", "Down", "Left", "Right", "I", "II", "Select", "Run", "III", "IV", "V", "VI"]),
                 })
            foreach (var (w, h, k) in new[] { (770f, 200f, 1f), (962f, 250f, 1.25f), (1540f, 400f, 2f), (600f, 200f, 1f) })
            {
                string tag = $"binding diagram {sys} {w}x{h}";
                var d = BindingDiagram.Build(sys, names, w, h - 4 * k, 216 * k, 22 * k, 4 * k, BindingDiagram.Lead * k, 4 * k);
                var c = d.Callouts;
                Check(tag + ": a box per button", c.Count == names.Length && c.Select((x, i) => x.Button == i && x.Name == names[i]).All(x => x));
                Check(tag + ": fits", d.Height <= h && d.Width == w, $"{d.Width}x{d.Height}");
                Check(tag + ": drawing between the columns", d.PadX >= 216 * k && d.PadX + d.PadW <= w - 216 * k && d.PadY >= 0 && d.PadY + d.PadH <= d.Height,
                    $"pad {d.PadX},{d.PadY} {d.PadW}x{d.PadH} scale {d.Scale}");
                for (int i = 0; i < c.Count; i++)
                {
                    var a = c[i];
                    Check($"{tag}: {a.Name} box inside", a.X >= 0 && a.Y >= 0 && a.X + a.W <= w && a.Y + a.H <= d.Height);
                    for (int j = i + 1; j < c.Count; j++)
                    {
                        var b = c[j];
                        bool apart = a.X + a.W <= b.X || b.X + b.W <= a.X || a.Y + a.H <= b.Y || b.Y + b.H <= a.Y;
                        Check($"{tag}: boxes {a.Name} / {b.Name} apart", apart, $"{a.X},{a.Y} / {b.X},{b.Y}");
                    }
                    Check($"{tag}: {a.Name} box hits it", d.HitTest(a.X + a.W / 2, a.Y + a.H / 2) == i && d.HitTest(a.X + 1, a.Y + 1) == i && d.HitTest(a.X + a.W - 1, a.Y + a.H - 1) == i);
                    bool onPad = NesCore.Systems.RomFiles.IsSega8(sys) ? !a.Name.Contains(' ') // the second Pause / Start key and turbo: no place
                        : sys == ConsoleSystem.PokemonMini ? !a.Name.StartsWith("Turbo", StringComparison.Ordinal) // the shake has its pill
                        : sys == ConsoleSystem.GameAndWatch ? a.Name != "Turbo Action" // Alarm (the turbo B row) has its pill
                        : sys != ConsoleSystem.Nes && sys != ConsoleSystem.GameBoy || i < 8; // turbo has no place on the pad
                    Check($"{tag}: {a.Name} {(onPad ? "has" : "has no")} line", float.IsNaN(a.AnchorX) != onPad);
                    if (!onPad) continue;
                    Check($"{tag}: drawn {a.Name} hits it", d.HitTest(a.AnchorX, a.AnchorY) == i);
                    Check($"{tag}: line leaves toward the drawing", a.Right ? a.AnchorX < a.X : a.AnchorX > a.X + a.W);
                    // a drawn button's area hits nothing else (sampled)
                    for (float y = a.ButtonY + 0.5f; y < a.ButtonY + a.ButtonH; y += Math.Max(1, a.ButtonH / 6))
                        for (float x = a.ButtonX + 0.5f; x < a.ButtonX + a.ButtonW; x += Math.Max(1, a.ButtonW / 6))
                            if (a.ButtonContains(x, y)) Check($"{tag}: {a.Name} area is its own", d.HitTest(x, y) == i, $"{x},{y} -> {d.HitTest(x, y)}");
                }
                Check(tag + ": outside everything hits nothing", d.HitTest(w / 2, 0.5f) == -1 || c.Any(x => x.ButtonContains(w / 2, 0.5f)) || d.PadY < 1);
                var buf = new uint[d.PadPixelW * d.PadPixelH];
                d.RenderPad(0, buf);
                int up = buf.Count(p => (p & 0xFFFFFF) == (NesCore.Branding.Theme.Cyan & 0xFFFFFF));
                d.RenderPad(1u << 4 | 1u << 9, buf); // A and the tenth button (turbo B on the NES: not drawn)
                int lit = buf.Count(p => (p & 0xFFFFFF) == (NesCore.Branding.Theme.Cyan & 0xFFFFFF));
                Check(tag + ": held button lit on the drawing", up == 0 && lit > 10, $"{up} / {lit}");
            }
        string[] bad = [];
        Check("binding diagram: no buttons refused", Throws(() => BindingDiagram.Build(ConsoleSystem.Nes, bad, 770, 200, 216, 22, 4)));
    }

    static bool Throws(Action a) { try { a(); return false; } catch (ArgumentException) { return true; } }

    static void IdText()
    {
        var nes = NesInputLayout.Instance;
        Eq("id text: NES Up+A", InputDisplayDrawer.PadText(nes, ConsoleSystem.Nes, 0, Mask(nes, 0, "Up", "A"), "P1"), "P1 .^.. . A ... ..");
        Eq("id text: NES all", InputDisplayDrawer.PadText(nes, ConsoleSystem.Nes, 1, 0xFF, "P2"), "P2 <^v> B A Sel St");
        var sn = SnesInputLayout.Instance;
        Eq("id text: Super NES all (Y B X A L R Sel St)", InputDisplayDrawer.PadText(sn, ConsoleSystem.SuperNes, 0, 0xFFF, "P1"), "P1 <^v> Y B X A L R Sel St");
        Eq("id text: Super NES Y+L+Start", InputDisplayDrawer.PadText(sn, ConsoleSystem.SuperNes, 1, Mask(sn, 1, "Y", "L", "Start"), "P2"), "P2 .... Y . . . L . ... St");
        var gb = GbInputLayout.Instance;
        Eq("id text: Game Boy Down+B (no X / Y / L / R / turbo)", InputDisplayDrawer.PadText(gb, ConsoleSystem.GameBoy, 0, Mask(gb, 0, "Down", "B"), "P1"), "P1 ..v. B . ... ..");
        var gba = GbaInputLayout.Instance;
        Eq("id text: GBA Left+R", InputDisplayDrawer.PadText(gba, ConsoleSystem.GameBoyAdvance, 0, Mask(gba, 0, "Left", "R"), "P1"), "P1 <... . . . R ... ..");
        Eq("id text: GBA all", InputDisplayDrawer.PadText(gba, ConsoleSystem.GameBoyAdvance, 0, 0x3FF, null), "<^v> B A L R Sel St");
        Eq("id text: length matches", InputDisplayDrawer.PadTextLength(sn, ConsoleSystem.SuperNes, 0, "P1"), "P1 <^v> Y B X A L R Sel St".Length);
        // a system without a drawing (the test core): its own names, in its own order after the d-pad
        var tc = new TestCore();
        Eq("id text: generic layout", InputDisplayDrawer.PadText(tc.Input, ConsoleSystem.Test, 0, Mask(tc.Input, 0, "A", "L"), "P1"), "P1 .... . A L . ... ..");
    }

    static void IdDevices()
    {
        var nes = NesInputLayout.Instance;
        Eq("id devices: NES devices", string.Join(",", nes.Devices), "Zapper,Paddle,Power Pad,Microphone,Jissen Mahjong,Family Trainer,Oeka Kids,Punching bag,Party Tap,Pachinko,Arcade panel");
        var p = new PortInput();
        p.SetZapper(128, 96); p.Flags |= PortInput.FlagTrigger;
        var f = p.ToFrame();
        Eq("id devices: Zapper text", InputDisplayDrawer.DeviceText(nes, NesInputLayout.Zapper, f), "Zapper 128,96 Trigger");
        p.SetZapper(-1, -1); p.Flags = 0;
        Eq("id devices: Zapper off screen", InputDisplayDrawer.DeviceText(nes, NesInputLayout.Zapper, p.ToFrame()), "Zapper off .......");
        p.PowerPad = 1 | 1 << 11;
        Eq("id devices: Power Pad", InputDisplayDrawer.DeviceText(nes, NesInputLayout.PowerPad, p.ToFrame()), "Power Pad 1 . . . . . . . . .. .. 12");

        // which devices and ports a NES has follows its input setup
        var console = new Nes();
        Check("id devices: no Zapper by default", !nes.DeviceConnected(console, NesInputLayout.Zapper));
        Check("id devices: pads 1-2 by default", nes.PortConnected(console, 0) && nes.PortConnected(console, 1) && !nes.PortConnected(console, 2));
        console.InputConfig = new InputConfig { Port2 = PortDevice.Zapper };
        Check("id devices: Zapper on port 2 replaces pad 2", nes.DeviceConnected(console, NesInputLayout.Zapper) && !nes.PortConnected(console, 1));
        console.InputConfig = new InputConfig { FourScore = true };
        Check("id devices: Four Score: 4 pads", nes.PortConnected(console, 3) && !nes.DeviceConnected(console, NesInputLayout.Zapper));

        // a device described only by a layout appears without any drawing code for it (e.g. a tilt cartridge's sensor)
        var tilt = new InputLayout([new InputPort("Pad", ["A", "B", "Select", "Start", "Up", "Down", "Left", "Right"], 0, 1)], 11, 0x10, 0x20,
            [new InputControl("Tilt", "X", InputControlKind.Axis, 2, Width: 2, Signed: true, Min: -100, Max: 100),
             new InputControl("Tilt", "Y", InputControlKind.Axis, 4, Width: 2, Signed: true, Min: -100, Max: 100)]);
        var tf = new InputFrame();
        tilt.Controls[0].Write(ref tf, -40); tilt.Controls[1].Write(ref tf, 25);
        Eq("id devices: tilt read back", (tilt.Controls[0].Read(tf), tilt.Controls[1].Read(tf)), (-40, 25));
        Eq("id devices: tilt text", InputDisplayDrawer.DeviceText(tilt, "Tilt", tf), "Tilt -40,25");
        var st = new InputDisplayState(tf, 1, 1);
        var boxes = InputDisplay.Arrange(tilt, ConsoleSystem.Test, st, InputDisplayOptions.Default, 0, 0, 160, 144, out _);
        Check("id devices: tilt drawn next to the pad", boxes.Count == 2 && boxes[1].Device == "Tilt", string.Join(";", boxes));
        bool threw = false;
        try { _ = new InputLayout([], 11, 1, 2, [new InputControl("Bad", "X", InputControlKind.Axis, InputFrame.Size - 1, Width: 2)]); }
        catch (ArgumentException) { threw = true; }
        Check("id devices: a control outside the frame is refused", threw);
    }

    static bool RectsOverlap(float ax, float ay, float aw, float ah, float bx, float by, float bw, float bh, float eps = 0.01f) =>
        ax + aw > bx + eps && bx + bw > ax + eps && ay + ah > by + eps && by + bh > ay + eps;

    static bool SlotsOverlap(PadSlot a, PadSlot b)
    {
        if (a.Kind == PadSlotKind.Face && b.Kind == PadSlotKind.Face)
            return MathF.Sqrt((a.CenterX - b.CenterX) * (a.CenterX - b.CenterX) + (a.CenterY - b.CenterY) * (a.CenterY - b.CenterY)) < a.W / 2 + b.W / 2;
        if (a.Kind == PadSlotKind.Face || b.Kind == PadSlotKind.Face)
        {
            var (c, r) = a.Kind == PadSlotKind.Face ? (a, b) : (b, a);
            float qx = Math.Clamp(c.CenterX, r.X, r.X + r.W), qy = Math.Clamp(c.CenterY, r.Y, r.Y + r.H);
            return MathF.Sqrt((qx - c.CenterX) * (qx - c.CenterX) + (qy - c.CenterY) * (qy - c.CenterY)) < c.W / 2 - 0.01f;
        }
        return RectsOverlap(a.X, a.Y, a.W, a.H, b.X, b.Y, b.W, b.H);
    }

    static void IdShapes()
    {
        foreach (var sh in InputDisplayShape.All)
        {
            foreach (var s in sh.Slots)
            {
                Check($"id shape {sh.Name}: {s.Button} inside", s.X >= 0 && s.Y >= 0 && s.X + s.W <= sh.Width && s.Y + s.H <= sh.Height, $"{s}");
                if (s.Label != null && s.Kind == PadSlotKind.Face)
                    Check($"id shape {sh.Name}: {s.Button} letter inside its button", MathF.Sqrt(2.5f * 2.5f + 3.5f * 3.5f) <= s.W / 2 - 1);
                if (s.Label != null && s.Kind == PadSlotKind.Tab)
                    Check($"id shape {sh.Name}: {s.Button} letter inside its tab", s.H >= 9 && s.W >= s.Label.Length * 6 + 2);
            }
            for (int i = 0; i < sh.Slots.Count; i++)
                for (int j = i + 1; j < sh.Slots.Count; j++)
                    Check($"id shape {sh.Name}: {sh.Slots[i].Button} and {sh.Slots[j].Button} apart", !SlotsOverlap(sh.Slots[i], sh.Slots[j]));
            if (!float.IsNaN(sh.LabelX))
                foreach (var s in sh.Slots)
                    Check($"id shape {sh.Name}: player label clear of {s.Button}", !RectsOverlap(sh.LabelX, sh.LabelY, 11, 7, s.X, s.Y, s.W, s.H));
        }
        // every button of every system has a place on its drawing (nothing falls back to the extra row)
        foreach (var (name, system, layout, _, _) in IdSystems)
            foreach (var b in layout.Ports[0].Buttons)
                Check($"id shape {name}: {b} has a place", InputDisplayShape.For(system)!.Find(b) != null);
    }

    static void IdArrange()
    {
        int cases = 0;
        foreach (var (name, system, layout, pw, ph) in IdSystems)
            foreach (var (crop, label) in new[] { (0, ""), (8, " cropped") })
                foreach (var mode in Enum.GetValues<InputDisplayMode>())
                    foreach (var size in Enum.GetValues<InputDisplaySize>())
                        foreach (var corner in Enum.GetValues<InputDisplayCorner>())
                        {
                            int ports = (1 << layout.Ports.Count) - 1;
                            int devices = system == ConsoleSystem.Nes ? 0b0111 : 0; // NES: light gun, paddle and mat at once (worst case)
                            var st = IdState(layout, ports, devices);
                            var o = InputDisplayOptions.Default with { Mode = mode, Size = size, Corner = corner };
                            float rx = 0, ry = crop, rw = pw, rh = ph - 2 * crop;
                            var boxes = InputDisplay.Arrange(layout, system, st, o, rx, ry, rw, rh, out var back);
                            string what = $"id arrange {name}{label} {mode} {size} {corner}";
                            cases++;
                            Check(what + ": every part placed", boxes.Count == layout.Ports.Count + (system == ConsoleSystem.Nes ? 3 : 0), boxes.Count.ToString());
                            Check(what + ": backdrop inside the picture", back.X >= rx && back.Y >= ry && back.X + back.W <= rx + rw + 0.01f && back.Y + back.H <= ry + rh + 0.01f,
                                $"{back} in {rx},{ry} {rw}x{rh}");
                            for (int i = 0; i < boxes.Count; i++)
                            {
                                var b = boxes[i];
                                Check(what + $": part {i} inside the backdrop", b.X >= back.X && b.Y >= back.Y && b.X + b.W <= back.X + back.W + 0.01f && b.Y + b.H <= back.Y + back.H + 0.01f);
                                for (int j = i + 1; j < boxes.Count; j++)
                                    Check(what + $": parts {i} and {j} apart", !RectsOverlap(b.X, b.Y, b.W, b.H, boxes[j].X, boxes[j].Y, boxes[j].W, boxes[j].H));
                            }
                            bool right = corner is InputDisplayCorner.TopRight or InputDisplayCorner.BottomRight, bottom = corner is InputDisplayCorner.BottomLeft or InputDisplayCorner.BottomRight;
                            Check(what + ": in its corner", Math.Abs((right ? rx + rw - back.X - back.W : back.X - rx) - InputDisplay.Margin) < 0.01f
                                && Math.Abs((bottom ? ry + rh - back.Y - back.H : back.Y - ry) - InputDisplay.Margin) < 0.01f, $"{back}");
                            // (not the Pokémon Mini's 64-line picture cropped to 48: its drawing is taller than that; no frame crops it)
                            if (size == InputDisplaySize.Medium && mode == InputDisplayMode.Diagram && system != ConsoleSystem.Nes
                                && !(system == ConsoleSystem.PokemonMini && crop > 0))
                                Check(what + ": medium is drawn at 1 game pixel per unit (legible at 1x)", boxes.All(b => b.Scale == 1f), boxes[0].Scale.ToString());
                        }
        Check("id arrange: cases", cases == IdSystems.Length * 2 * 2 * 3 * 4);
        // only the players asked for, only plugged-in ports
        var nes = NesInputLayout.Instance;
        var two = InputDisplay.Arrange(nes, ConsoleSystem.Nes, IdState(nes, 0b0011, 0), InputDisplayOptions.Default, 0, 0, 256, 240, out _);
        Eq("id arrange: NES two pads plugged in", two.Count, 2);
        var p2 = InputDisplay.Arrange(nes, ConsoleSystem.Nes, IdState(nes, 0b0011, 0), InputDisplayOptions.Default with { Players = 2 }, 0, 0, 256, 240, out _);
        Check("id arrange: player 2 only", p2.Count == 1 && p2[0].Port == 1);
        var none = InputDisplay.Arrange(nes, ConsoleSystem.Nes, IdState(nes, 0, 0), InputDisplayOptions.Default, 0, 0, 256, 240, out _);
        Eq("id arrange: nothing plugged in, nothing drawn", none.Count, 0);
        // a script's position wins over the corner
        var at = InputDisplay.Arrange(nes, ConsoleSystem.Nes, IdState(nes, 1, 0), InputDisplayOptions.Default with { X = 40, Y = 50 }, 0, 0, 256, 240, out var atBack);
        Check("id arrange: script position", atBack.X == 40 && atBack.Y == 50 && at[0].X == 40 + InputDisplay.Padding);
    }

    /// <summary>Rasterizes a state over a stand-in picture at output scale <paramref name="k"/> (the picture in the middle of a
    /// view with borders), returns the composed view and the bounding box of the drawn pixels.</summary>
    static uint[] IdRender(OverlayFrame f, int pw, int ph, int k, out (int X0, int Y0, int X1, int Y1) bbox, out IntRect dest)
    {
        int border = 7;
        int vw = pw * k + 2 * border, vh = ph * k + 2 * border;
        dest = new IntRect(border, border, pw * k, ph * k);
        var view = new uint[vw * vh];
        for (int y = 0; y < vh; y++)
            for (int x = 0; x < vw; x++)
            {
                bool inPic = x >= border && y >= border && x < border + pw * k && y < border + ph * k;
                int gx = (x - border) / k, gy = (y - border) / k;
                view[y * vw + x] = !inPic ? 0xFF000000 : 0xFF000000 | (uint)((gx * 3) & 255) << 16 | (uint)((gy * 5) & 255) << 8 | (uint)(((gx ^ gy) & 8) != 0 ? 0xC0 : 0x40);
            }
        var ov = new uint[vw * vh];
        OverlayRenderer.Render(f, new OverlayView(vw, vh, border, border, pw * k, ph * k, 0, 0, pw, ph), ov);
        bbox = (int.MaxValue, int.MaxValue, -1, -1);
        for (int y = 0; y < vh; y++)
            for (int x = 0; x < vw; x++)
                if (ov[y * vw + x] >> 24 != 0)
                    bbox = (Math.Min(bbox.X0, x), Math.Min(bbox.Y0, y), Math.Max(bbox.X1, x), Math.Max(bbox.Y1, y));
        OverlayRenderer.CompositeOnto(view, ov, vw * vh);
        return view;
    }

    static void IdPixels(string? outDir)
    {
        foreach (var (name, system, layout, pw, ph) in IdSystems)
            foreach (var mode in Enum.GetValues<InputDisplayMode>())
            {
                int ports = (1 << layout.Ports.Count) - 1;
                // held: a direction, a face button, Start; the second pad holds other buttons
                var held = new uint[layout.Ports.Count];
                held[0] = MaskOf(layout, 0, "Up", "A", "1", "Start", "Pause");
                if (held.Length > 1) held[1] = MaskOf(layout, 1, "Left", "B", "2", "Select");
                if (system == ConsoleSystem.SuperNes) held[0] |= Mask(layout, 0, "Y", "L");
                if (system == ConsoleSystem.GameBoyAdvance) held[0] |= Mask(layout, 0, "R");
                if (system == ConsoleSystem.PcEngine) { held[0] |= Mask(layout, 0, "I", "Run", "VI"); held[1] |= Mask(layout, 1, "II", "Turbo I"); }
                if (system == ConsoleSystem.VirtualBoy) held[0] |= Mask(layout, 0, "Left Up", "Right Right", "L");
                if (system == ConsoleSystem.PokemonMini) held[0] |= Mask(layout, 0, "C", "Shake");
                if (system == ConsoleSystem.GameAndWatch) held[0] |= Mask(layout, 0, "Action", "Game A", "Alarm");
                var st = IdState(layout, ports, 0, held);
                if (system == ConsoleSystem.Nes)
                {
                    var p = PortInput.FromFrame(st.Frame);
                    p.SetZapper(180, 60); p.Flags |= PortInput.FlagTrigger;
                    st = st with { Frame = p.ToFrame(), Ports = 0b01, Devices = 0b0001 }; // pad 1 and the light gun on port 2
                }
                var o = InputDisplayOptions.Default with { Mode = mode };
                var frame = InputDisplay.Build(layout, system, st, o, 0, 0, pw, ph);
                var boxes = InputDisplay.Arrange(layout, system, st, o, 0, 0, pw, ph, out var back);
                foreach (int k in new[] { 1, 2, 3 })
                {
                    var view = IdRender(frame, pw, ph, k, out var bb, out var dest);
                    string what = $"id pixels {name} {mode} x{k}";
                    Check(what + ": drawn", bb.X1 >= 0);
                    Check(what + ": inside the picture", bb.X0 >= dest.X && bb.Y0 >= dest.Y && bb.X1 < dest.Right && bb.Y1 < dest.Bottom, $"{bb} in {dest}");
                    Check(what + ": where the backdrop is", Math.Abs(bb.X0 - (dest.X + back.X * k)) <= 1 && Math.Abs(bb.Y0 - (dest.Y + back.Y * k)) <= 1
                        && Math.Abs(bb.X1 + 1 - (dest.X + (back.X + back.W) * k)) <= 1 && Math.Abs(bb.Y1 + 1 - (dest.Y + (back.Y + back.H) * k)) <= 1, $"{bb} vs {back}");
                    if (outDir != null) PngWriter.Save(Path.Combine(outDir, $"inputdisplay-{name}-{mode.ToString().ToLowerInvariant()}-x{k}.png"), view, pw * k + 14, ph * k + 14);
                }
                // held buttons are drawn in the accent: the accent shows up in the drawing
                var big = IdRender(frame, pw, ph, 3, out _, out _);
                Check($"id pixels {name} {mode}: held buttons lit", big.Any(c => (c & 0xFFFFFF) == (NesCore.Branding.Theme.Cyan & 0xFFFFFF)));
                var nothing = InputDisplay.Build(layout, system, IdState(layout, ports, 0), o, 0, 0, pw, ph);
                var dark = IdRender(nothing, pw, ph, 3, out _, out _);
                Check($"id pixels {name} {mode}: nothing held, nothing lit", !dark.Any(c => (c & 0xFFFFFF) == (NesCore.Branding.Theme.Cyan & 0xFFFFFF)));
                _ = boxes;
            }
        // contrast of the drawing's own parts (WCAG 1.4.11: 3:1 for the graphics that identify a control)
        foreach (var (what, fg, bg) in new[] {
                     ("button outline on the backdrop", InputDisplayDrawer.ButtonEdge, InputDisplayDrawer.Backdrop), ("button outline on the case", InputDisplayDrawer.ButtonEdge, InputDisplayDrawer.Case),
                     ("held button on the case", InputDisplayDrawer.Held, InputDisplayDrawer.Case), ("held button on a released one", InputDisplayDrawer.Held, InputDisplayDrawer.ButtonUp),
                     ("letter on a held button", InputDisplayDrawer.HeldText, InputDisplayDrawer.Held), ("letter on a released button", InputDisplayDrawer.Name, InputDisplayDrawer.ButtonUp),
                     ("released name on the backdrop", InputDisplayDrawer.Released, InputDisplayDrawer.Backdrop), ("held name on the backdrop", InputDisplayDrawer.Held, InputDisplayDrawer.Backdrop),
                     ("Super NES A", InputDisplayShape.SnesA, InputDisplayDrawer.ButtonUp), ("Super NES B", InputDisplayShape.SnesB, InputDisplayDrawer.ButtonUp),
                     ("Super NES X", InputDisplayShape.SnesX, InputDisplayDrawer.ButtonUp), ("Super NES Y", InputDisplayShape.SnesY, InputDisplayDrawer.ButtonUp) })
        {
            double r = NesCore.Branding.Theme.Contrast(fg, bg);
            Check($"id contrast: {what} {r:0.00}:1 (at least 3:1)", r >= 3);
        }
    }

    static void IdSettings()
    {
        var o = new InputDisplayOptions { Mode = InputDisplayMode.Text, Corner = InputDisplayCorner.TopRight, Size = InputDisplaySize.Large, Opacity = 60, Players = 0b0101 };
        Eq("id settings: text round trip", InputDisplayOptions.Parse(o.Serialize()), o);
        Eq("id settings: text", o.Serialize(), "mode=text;corner=topright;size=large;opacity=60;players=5");
        Eq("id settings: empty is the default", InputDisplayOptions.Parse(null), InputDisplayOptions.Default);
        Eq("id settings: damaged values keep defaults", InputDisplayOptions.Parse("mode=sideways;corner=9;size=;opacity=5000;players=-3;future=1"),
            InputDisplayOptions.Default with { Opacity = 100 });
        Eq("id settings: opacity clamped", InputDisplayOptions.Parse("opacity=1").Opacity, 10);
        Check("id settings: script values not written", !(o with { X = 3, Y = 4, Scale = 2 }).Serialize().Contains('X', StringComparison.Ordinal));

        // desktop settings.json: written and read back; a file from before the input display options loads with the defaults
        string dir = Path.Combine(Path.GetTempPath(), "nesid_" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "settings.json");
            var s = new NesEmu.Settings { OsdInputDisplay = true, InputDisplay = o with { X = 5 } };
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(s, NesEmu.Settings.JsonOptions));
            var back = NesEmu.Settings.Load(path);
            Check("id settings: desktop round trip", back.OsdInputDisplay && back.InputDisplay == o, $"{back.InputDisplay}");
            File.WriteAllText(path, "{ \"OsdInputDisplay\": true, \"OsdFrameCounter\": true }");
            var old = NesEmu.Settings.Load(path);
            Check("id settings: old file: on, default look", old.OsdInputDisplay && old.InputDisplay == InputDisplayOptions.Default && NesEmu.Settings.LoadError == null);
            File.WriteAllText(path, "{ \"InputDisplay\": { \"Mode\": 7, \"Opacity\": 0 } }");
            var bad = NesEmu.Settings.Load(path);
            Check("id settings: bad values normalized", bad.InputDisplay.Mode == InputDisplayMode.Diagram && bad.InputDisplay.Opacity == 10, $"{bad.InputDisplay}");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }

        // a script's look wins while it runs, and goes away with it
        var d = new InputDisplay { Options = o };
        Check("id settings: off unless the user or a script turns it on", !d.IsOn(false) && d.IsOn(true));
        d.SetScript(InputDisplayOptions.Default with { Mode = InputDisplayMode.Diagram }, true);
        Check("id settings: script override", d.IsOn(false) && d.Current.Mode == InputDisplayMode.Diagram && d.Options == o);
        d.ClearScript();
        Check("id settings: script override cleared", !d.IsOn(false) && d.Current == o);
    }

    static void IdCost()
    {
        var core = new TestCore();
        var d = new InputDisplay();
        var view = new DisplayOptions().ForSource(TestCore.Width, TestCore.Height, ConsoleSystem.Test);
        var f1 = d.Frame(core, view, true);
        Check("id cost: drawn for a core without a drawing", !f1.IsEmpty);
        Check("id cost: same state, same frame object", ReferenceEquals(d.Frame(core, view, true), f1));
        Check("id cost: off: empty", d.Frame(core, view, false).IsEmpty);
        core.SetPortButtons(0, 1);
        var f2 = d.Frame(core, view, true);
        Check("id cost: new input, new drawing", !ReferenceEquals(f2, f1));
        core.SetPortButtons(0, 0);
        Check("id cost: earlier state comes from the cache", ReferenceEquals(d.Frame(core, view, true), f1));
        for (int i = 0; i < 100; i++) { core.SetPortButtons(0, (uint)(i & 1)); d.Frame(core, view, true); }
        // three measurements: another thread's work on the machine can allocate in one of them; the least is the drawing's own
        long bytes = long.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) { core.SetPortButtons(0, (uint)(i & 1)); d.Frame(core, view, true); }
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Check($"id cost: no allocation per frame once drawn (least of three runs: {bytes} bytes for 10000 frames)", bytes == 0);
        d.Options = d.Options with { Mode = InputDisplayMode.Text };
        Check("id cost: a new look redraws", !ReferenceEquals(d.Frame(core, view, true), f1));
    }
}
