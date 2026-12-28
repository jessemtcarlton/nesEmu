using NesCore;
using NesCore.Scripting;
using NesCore.Systems;
using SnesCore;

/// <summary>Smooth text (gui.font, gui.text options; SmoothFont, OverlayRenderer) and the published overlay staying up for
/// the whole of the next frame. With the Super Mario RPG cartridge (BEAMRACER_SMRPG or the default library path) the battle
/// helper example is played headless through the first battle: the cue on every frame of the window, its colours, the
/// game's result, and the enemies' boxes above them.</summary>
static partial class LuaTest
{
    const string SmrpgRom = @"X:\Emulators\Roms\Nintendo - Super Nintendo Entertainment System\Super Mario RPG - Legend of the Seven Stars (USA).zip";

    static OverlayCmd[] Cmds(Rig r) => r.Lua.Overlay.Cmds;

    /// <summary>Renders an overlay into a view of the picture scaled k times; returns the premultiplied pixels.</summary>
    static uint[] RenderAt(OverlayFrame f, int k, out int w, out int h)
    {
        w = Ppu.Width * k; h = Ppu.Height * k;
        var buf = new uint[w * h];
        OverlayRenderer.Render(f, new OverlayView(w, h, 0, 0, w, h, 0, 0, Ppu.Width, Ppu.Height), buf);
        return buf;
    }

    /// <summary>The bounding box of the drawn pixels (alpha &gt; 0) and how many have a partial alpha.</summary>
    static (int X1, int Y1, int X2, int Y2, int Partial, int Ink) Ink(uint[] buf, int w, int h)
    {
        int x1 = int.MaxValue, y1 = int.MaxValue, x2 = -1, y2 = -1, partial = 0, ink = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                uint a = buf[y * w + x] >> 24;
                if (a == 0) continue;
                ink++;
                if (a < 255) partial++;
                x1 = Math.Min(x1, x); y1 = Math.Min(y1, y); x2 = Math.Max(x2, x); y2 = Math.Max(y2, y);
            }
        return (x1, y1, x2, y2, partial, ink);
    }

    static void FontTests(Func<Rig> New)
    {
        // ---- the API: old calls unchanged, gui.font and per-call options make smooth text
        {
            var r = New();
            r.Start(@"
                gui.text(10, 10, 'old')
                gui.text(10, 20, 'opts', { color = 'yellow', size = 12, bold = true, align = 'center', shadow = true, back = '#00000080' })
                gui.font({ font = 'mono', size = 9, outline = 'red' })
                gui.text(10, 40, 'font')
                local w, h = gui.measure('font')
                print(string.format('m %.3f %.3f', w, h))
                gui.hud('tl', 'hud')
                gui.font('pixel')
                gui.text(10, 60, 'pixel again')
                print(string.format('p %d %d', gui.measure('ab')))
                gui.text(10, 70, 'tbl pixel', { font = 'pixel', color = 'red' })
                emu.frameadvance()
            ");
            var c = Cmds(r);
            Check(c.Length == 6, "gui.font / options: six text commands (" + c.Length + ")");
            if (c.Length == 6)
            {
                Check(c[0].Font == 0 && c[0].Text == "old" && c[0].Outline == 0xFF000000, "gui.text(x, y, s) is the 5x7 font as before");
                Check(c[1].Font == 2 && c[1].Face == SmoothFace.SansBold && c[1].Size == 12 && c[1].Align == 1 && c[1].Color == 0xFFFFFF00
                    && c[1].Shadow != 0 && c[1].Back == 0x80000000, "gui.text options: bold sans 12, centred, shadow, box colour");
                Check(c[2].Font == 2 && c[2].Face == SmoothFace.Mono && c[2].Size == 9 && c[2].Outline == 0xFFFF0000, "gui.font: mono 9 with a red outline");
                Check(c[3].Font == 2 && c[3].Space == OverlaySpace.Hud && c[3].Anchor == HudAnchor.TopLeft, "gui.hud follows gui.font");
                Check(c[4].Font == 0 && c[5].Font == 0 && c[5].Color == 0xFFFF0000, "gui.font('pixel') and {font = 'pixel'} give the 5x7 font back");
            }
            var (mw, mh) = SmoothFont.Measure(SmoothFace.Mono, "font", 9);
            Check(r.Out.Contains(string.Format(System.Globalization.CultureInfo.InvariantCulture, "m {0:F3} {1:F3}", mw, mh)), $"gui.measure with gui.font = SmoothFont.Measure ({mw:F2} x {mh:F2}): {string.Join(" | ", r.Out)}");
            Check(r.Out.Contains("p 11 7"), "gui.measure of the pixel font unchanged (2 chars = 11 x 7)");
            var bad = New();
            bad.Start("gui.font('comic sans')");
            Check(bad.Lua.LastError?.Contains("unknown font", StringComparison.Ordinal) == true, "an unknown face is an error: " + bad.Lua.LastError);
        }

        // ---- measuring: exact multiples of the size; mono digits all the same width
        {
            var (w10, h10) = SmoothFont.Measure(SmoothFace.Sans, "Timed hit x1.5", 10);
            var (w20, h20) = SmoothFont.Measure(SmoothFace.Sans, "Timed hit x1.5", 20);
            Check(Math.Abs(w20 - 2 * w10) < 0.01 && Math.Abs(h20 - 2 * h10) < 0.01 && w10 > 20, $"smooth widths scale with the size ({w10:F2} -> {w20:F2})");
            float d0 = SmoothFont.LineWidth(SmoothFace.Mono, "0000", 10), d1 = SmoothFont.LineWidth(SmoothFace.Mono, "1111", 10);
            Check(Math.Abs(d0 - d1) < 0.001, "mono digits are one width");
            float b = SmoothFont.LineWidth(SmoothFace.SansBold, "HP 10/10", 10), n = SmoothFont.LineWidth(SmoothFace.Sans, "HP 10/10", 10);
            Check(b > n, $"bold is wider ({n:F2} -> {b:F2})");
            var (_, two) = SmoothFont.Measure(SmoothFace.Sans, "a\nb", 10);
            Check(Math.Abs(two - (SmoothFont.LineStep(SmoothFace.Sans, 10) + SmoothFont.TextHeight(SmoothFace.Sans, 10))) < 0.001, "two lines: a line step plus a line");
        }

        // ---- drawing at the view's resolution: anti-aliased, the same size in picture pixels at any scale, inside its measure
        {
            var cmd = new OverlayCmd { Kind = OverlayKind.Text, Space = OverlaySpace.Nes, X1 = 20, Y1 = 30, Text = "Smooth 123", Color = 0xFFFFFFFF, Size = 12, Font = 2, Face = SmoothFace.Sans };
            var f = new OverlayFrame([cmd], 0);
            var b2 = RenderAt(f, 2, out int w2, out int h2);
            var b4 = RenderAt(f, 4, out int w4, out int h4);
            var i2 = Ink(b2, w2, h2); var i4 = Ink(b4, w4, h4);
            Check(i2.Ink > 0 && i2.Partial > i2.Ink / 10, $"smooth text is anti-aliased ({i2.Partial} of {i2.Ink} pixels partly covered)");
            float wide2 = (i2.X2 - i2.X1 + 1) / 2f, wide4 = (i4.X2 - i4.X1 + 1) / 4f;
            Check(Math.Abs(wide2 - wide4) <= 1, $"the same width in picture pixels at 2x and 4x ({wide2} / {wide4})");
            var (mw, mh) = SmoothFont.Measure(SmoothFace.Sans, "Smooth 123", 12);
            Check(i4.X1 / 4f >= 20 - 0.5 && i4.X2 / 4f <= 20 + mw + 0.5 && i4.Y1 / 4f >= 30 - 0.5 && i4.Y2 / 4f <= 30 + mh + 0.5 && wide4 > mw * 0.8,
                $"the ink lies inside the measured box ({i4.X1 / 4f:F1}..{i4.X2 / 4f:F1} in 20..{20 + mw:F1})");
            var again = RenderAt(f, 4, out _, out _);
            Check(again.AsSpan().SequenceEqual(b4), "the same pixels every time (glyph cache)");
            // centred and right-aligned text: the ink's centre / right edge on X1
            var centred = new OverlayFrame([cmd with { Align = 1, X1 = 128 }], 0);
            var c4 = Ink(RenderAt(centred, 4, out int cw, out int ch), cw, ch);
            Check(Math.Abs((c4.X1 + c4.X2) / 8f - 128) <= 2, $"align = center puts the text's middle on x ({(c4.X1 + c4.X2) / 8f:F1})");
            var right = new OverlayFrame([cmd with { Align = 2, X1 = 200 }], 0);
            var r4 = Ink(RenderAt(right, 4, out int rw, out int rh), rw, rh);
            Check(Math.Abs(r4.X2 / 4f - 200) <= 2, $"align = right ends the text at x ({r4.X2 / 4f:F1})");
            // outline and shadow put ink around / below the glyphs; the box covers the measured area
            var ring = Ink(RenderAt(new OverlayFrame([cmd with { Outline = 0xFF000000 }], 0), 4, out int ow, out int oh), ow, oh);
            Check(ring.Ink > i4.Ink && ring.X1 < i4.X1 && ring.X2 > i4.X2, "an outline adds a ring around the glyphs");
            var sh = Ink(RenderAt(new OverlayFrame([cmd with { Shadow = 0xFF000000 }], 0), 4, out int sw, out int shh), sw, shh);
            Check(sh.Y2 > i4.Y2 && sh.X2 > i4.X2, "a shadow is drawn below and to the right");
            var bx = Ink(RenderAt(new OverlayFrame([cmd with { Back = 0xFF202020 }], 0), 4, out int bw, out int bh), bw, bh);
            Check(bx.X1 / 4f <= 20 && bx.X2 / 4f >= 20 + mw - 1 && bx.Y1 / 4f <= 30 && bx.Y2 / 4f >= 30 + mh - 1, "the box covers the measured text");
            // screen space: the size is output pixels, whatever the scale
            var scr = new OverlayFrame([cmd with { Space = OverlaySpace.Screen, X1 = 10, Y1 = 10, Size = 20 }], 0);
            var s2 = Ink(RenderAt(scr, 2, out int s2w, out int s2h), s2w, s2h);
            var s4 = Ink(RenderAt(scr, 4, out int s4w, out int s4h), s4w, s4h);
            Check(Math.Abs((s2.X2 - s2.X1) - (s4.X2 - s4.X1)) <= 1, "in screen space the size is output pixels");
        }

        // ---- the overlay a frame published stays up while the next frame runs (no empty overlay between frames)
        {
            var r = New();
            r.Start("while true do gui.text(10, 10, 'steady', { color = 'lime' }) emu.frameadvance() end");
            r.Run(3);
            var shown = r.Lua.Overlay;
            r.Lua.BeforeFrame(default);
            Check(ReferenceEquals(shown, r.Lua.Overlay) && !shown.IsEmpty, "BeforeFrame keeps the last overlay up (the front end shows it during the frame)");
            r.Nes.RunFrame();
            r.Lua.AfterFrame();
            Check(!r.Lua.Overlay.IsEmpty && r.Lua.Overlay.Cmds[0].Text == "steady", "the next frame's overlay replaces it in one step");
        }
    }

    // ------------------------------------------------------------------ Super Mario RPG on the cartridge

    static void SmrpgTests()
    {
        string rom = Environment.GetEnvironmentVariable("BEAMRACER_SMRPG") ?? SmrpgRom;
        string script = FindUp(Path.Combine("docs", "site", "lua", "examples", "smrpg-battle.lua")) ?? "";
        if (!File.Exists(rom) || !File.Exists(script)) { Console.WriteLine("SKIP  smrpg-battle.lua on the cartridge: ROM or script not found"); return; }
        var core = EnhanceTest.Open(rom, out string why);
        if (core is not Snes) { Console.WriteLine("SKIP  smrpg-battle.lua: not loaded: " + why); return; }
        // two scripts as luarun runs them: a driver that plays (joypad.set) and the example that draws
        const string Driver = @"
            local function hold(b, n) for i = 1, n do joypad.set(1, b) emu.frameadvance() end end
            for f = 1, 4500 do
              local b = {}
              if f < 4300 then if f % 40 < 3 then b.A = true end if f % 400 == 200 then b.Start = true end end
              joypad.set(1, b) emu.frameadvance()
            end
            hold({ Up = true }, 160) hold({ Right = true }, 300) hold({}, 500)
            print('battle')
            hold({ A = true }, 3) hold({}, 30) hold({ A = true }, 3)
            print('target')
            hold({}, 42) hold({ A = true }, 1) hold({}, 200)";
        LuaHost Host(out List<string> log)
        {
            var h = new LuaHost(new Nes(), new Env { CoreValue = core });
            var l = new List<string>();
            h.ConsoleLine += l.Add;
            log = l;
            return h;
        }
        var driver = Host(out var dlog);
        var lua = Host(out var log);
        var drain = new float[65536];
        int frame = 0;
        var cues = new List<(int Frame, string Text, uint Color)>();
        void Step()
        {
            var inp = lua.BeforeFrame(driver.BeforeFrame(default));
            core.ApplyInput(inp.ToFrame());
            core.RunFrame();
            while (core.ReadSamples(drain) > 0) { }
            driver.AfterFrame();
            lua.AfterFrame();
            frame++;
            foreach (var c in lua.Overlay.Cmds)
                if (c.Kind == OverlayKind.Text && c.Text is { } t && (t.StartsWith("PRESS", StringComparison.Ordinal) || t.StartsWith("PERFECT", StringComparison.Ordinal) || t.StartsWith("GOOD", StringComparison.Ordinal) || t.StartsWith("MISS", StringComparison.Ordinal)))
                    cues.Add((frame, t, c.Color));
        }
        driver.Start(Driver, "driver.lua");
        if (!lua.Start(File.ReadAllText(script), "smrpg-battle.lua")) { Check(false, "smrpg: script starts: " + lua.LastError); return; }
        while (!dlog.Contains("battle") && frame < 7000 && driver.Running) Step();
        var wr = core.FindMemory("wram")!;
        bool battle = wr.Peek(0x000F) == 0xC2;
        Check(battle, "smrpg: the drivers reach the first battle");
        if (!battle) return;
        // the enemies' boxes: one per Terrapin, above its feet, on screen, not overlapping
        var boxes = lua.Overlay.Cmds.Where(c => c.Kind == OverlayKind.Rect && c.Color == 0xB0000000).ToArray();
        // the enemy slots in use (bit 7 of the slot's first byte clear; the driver's path meets two or three Terrapins)
        var slots = Enumerable.Range(0, 8).Where(i => (wr.Peek(0xFC00 + i * 0x80) & 0x80) == 0).ToArray();
        var feet = slots.Select(i => (X: (int)wr.Peek(0xFC00 + i * 0x80 + 0x3B), Y: (int)wr.Peek(0xFC00 + i * 0x80 + 0x3C))).ToArray();
        Check(slots.Length >= 2 && boxes.Length == slots.Length, $"smrpg: a stats box for each Terrapin ({boxes.Length} boxes, {slots.Length} enemies)");
        // above the enemy (the box's bottom between its feet and 48 pixels higher, a Terrapin's sprites being 32 high) and over it
        bool above = feet.All(p => boxes.Any(b => b.Y2 <= p.Y && b.Y2 >= p.Y - 48 && b.X1 <= p.X + 7 && b.X2 >= p.X + 7));
        Check(above, "smrpg: each box is just above its enemy (boxes " + string.Join(" ", boxes.Select(b => $"{b.X1:F0},{b.Y1:F0}-{b.X2:F0},{b.Y2:F0}")) +
            ", feet " + string.Join(" ", feet.Select(p => $"{p.X},{p.Y}")) + ")");
        bool onScreen = boxes.All(b => b.X1 >= 0 && b.X2 <= 256 && b.Y1 >= 0 && b.Y2 <= 224);
        bool apart = boxes.SelectMany((b, i) => boxes.Skip(i + 1).Select(c => b.X1 < c.X2 && c.X1 < b.X2 && b.Y1 < c.Y2 && c.Y1 < b.Y2)).All(o => !o);
        Check(onScreen && apart, "smrpg: the boxes are on screen and do not overlap");
        Check(lua.Overlay.Cmds.Any(c => c.Font == 2 && c.Text == "HP 10/10"), "smrpg: the boxes use the smooth font (HP 10/10)");
        // the driver attacks the first Terrapin and presses A 43 frames after confirming the target: 11 frames into the window,
        // in its perfect part (frames 8-14 after the reset; see the sweep in docs/site/lua/examples.md)
        while (!dlog.Contains("target") && driver.Running) Step();
        int start = frame;
        for (int t = 0; t < 150; t++) Step();
        var press = cues.Where(c => c.Text == "PRESS A").ToList();
        int first = press.Count > 0 ? press.Min(c => c.Frame) : 0, last = press.Count > 0 ? press.Max(c => c.Frame) : -1;
        Check(press.Count >= 20 && press.Count == last - first + 1, $"smrpg: PRESS A on every frame of the window, no gaps ({press.Count} frames, {first - start}..{last - start})");
        Check(press.Any(c => c.Color == 0xFF40FF60) && press.Any(c => c.Color == 0xFFFFE040), "smrpg: the cue is green in the perfect part and yellow in the rest");
        // the punch's measured window: a press 8 to 14 frames after the reset is perfect; the cue shows what a press in the next
        // frame gives, so frames 7 to 13 of the cue are green
        var green = press.Where(c => c.Color == 0xFF40FF60).Select(c => c.Frame - first).ToArray();
        Check(green.Length == 7 && green.Min() == 7 && green.Max() == 13, "smrpg: green exactly in the perfect frames (cue frames " + string.Join(",", green) + ")");
        Check(cues.Any(c => c.Text == "PERFECT x2" && c.Color == 0xFF40FF60), "smrpg: the game's result: PERFECT x2 in green");
        Check(wr.Peek(0x00B0) == 0x01, "smrpg: the game counted the press as perfect ($00B0 = 01)");
        lua.Stop(); driver.Stop();
    }
}
