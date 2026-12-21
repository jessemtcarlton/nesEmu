using NesCore;
using NesCore.Display;
using NesCore.Systems;
using NesCore.Vr;
using SmsCore;
using VbCore;

// vrtest [--part stereo|cardboard|qr|xr|layout] [--vb <rom|zip>] [--shots dir]
//   Stereo 3-D and VR: the stereo interface (Virtual Boy eyes, the Famicom 3D System's eye from $4016 bit 1, the Master System's
//   3-D glasses from $FFF8 writes, the shared composer), the Cardboard viewer profile (protocol buffer, QR URL), the lens
//   distortion maths and the CPU preview, the QR code reader (pictures made by an independent encoder, tools/NesTest/fixtures/
//   cardboard), Reed-Solomon, the OpenXR session state machine against a scripted fake runtime, and the VR screen layout.
static class VrTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    static readonly string Fixtures = Path.Combine("tools", "NesTest", "fixtures", "cardboard");

    public static int Run(string[] a)
    {
        string? part = null, vb = null, shots = null;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--part": part = a[++i]; break;
                case "--vb": vb = a[++i]; break;
                case "--shots": shots = a[++i]; break;
            }
        }
        _fail = 0;
        if (shots != null) Directory.CreateDirectory(shots);
        if (part is null or "stereo") { Composer(); NesGlasses(); SmsGlasses(); VirtualBoy(vb, shots); }
        if (part is null or "cardboard") { Profile(); Distortion(shots); }
        if (part is null or "qr") { Rs(); Qr(); }
        if (part is null or "xr") Xr();
        if (part is null or "layout") { Layout(); Feed(); }
        Console.WriteLine(_fail == 0 ? "vrtest: all passed" : $"vrtest: {_fail} failure(s)");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ stereo

    static void Composer()
    {
        uint[] l = [0xFF800000, 0xFF400000], r = [0xFF200000, 0xFF100000];
        var pic = new uint[4];
        StereoComposer.Compose(l, r, 2, 1, StereoView.Anaglyph, true, pic);
        Check(pic[0] == 0xFF802020 && pic[1] == 0xFF401010, "composer: red-monochrome anaglyph = left red in red, right red in green and blue (the Virtual Boy's)");
        StereoComposer.Compose(l, r, 2, 1, StereoView.SideBySide, true, pic);
        Check(pic.SequenceEqual(new uint[] { l[0], l[1], r[0], r[1] }), "composer: side by side = left then right");
        StereoComposer.Compose(l, r, 2, 1, StereoView.CrossEye, true, pic);
        Check(pic.SequenceEqual(new uint[] { r[0], r[1], l[0], l[1] }), "composer: cross-eye = right then left");
        uint[] cl = [0xFFFFFFFF], cr = [0xFF336699];
        var one = new uint[1];
        StereoComposer.Compose(cl, cr, 1, 1, StereoView.Anaglyph, false, one);
        Check(one[0] == 0xFFFF6699, "composer: colour anaglyph = left luma in red, right green and blue kept");
        StereoComposer.Compose(cl, cr, 1, 1, StereoView.LeftEye, false, one);
        Check(one[0] == 0xFFFFFFFF && StereoComposer.Width(StereoView.SideBySide, 256) == 512 && StereoComposer.Width(StereoView.Anaglyph, 256) == 256,
            "composer: left eye alone; widths");
    }

    /// <summary>A mapper-0 NES program that alternates $4016 bit 1 every vblank (unless RAM $10 is set) and paints the backdrop
    /// red ($16) for the left eye, blue ($12) for the right, so each frame shows which eye it was drawn for.</summary>
    static Nes NesGlassesRom()
    {
        byte[] code =
        [
            0x78, 0xA2, 0x00,                   // SEI; LDX #0
            0x2C, 0x02, 0x20, 0x10, 0xFB,       // w1: BIT $2002; BPL w1 (the PPU warms up: two vblanks)
            0x2C, 0x02, 0x20, 0x10, 0xFB,       // w2: BIT $2002; BPL w2
            0xA9, 0x80, 0x8D, 0x00, 0x20,       // LDA #$80; STA $2000 (NMI on: polling $2002 misses some vblanks)
            0x4C, 0x12, 0x80,                   // forever: JMP forever
            // NMI ($8015)
            0x2C, 0x02, 0x20,                   // BIT $2002 (resets the $2006 latch)
            0xA5, 0x10, 0xD0, 0x04,             // LDA $10; BNE keep
            0x8A, 0x49, 0x02, 0xAA,             // TXA; EOR #2; TAX
            0x8E, 0x16, 0x40,                   // keep: STX $4016 (bit 1: 0 = left eye, 1 = right eye)
            0xA9, 0x3F, 0x8D, 0x06, 0x20, 0xA9, 0x00, 0x8D, 0x06, 0x20, // $2006 = $3F00
            0x8A, 0x29, 0x02, 0xF0, 0x04,       // TXA; AND #2; BEQ left
            0xA9, 0x12, 0xD0, 0x02,             // LDA #$12 (blue); BNE set
            0xA9, 0x16,                         // left: LDA #$16 (red)
            0x8D, 0x07, 0x20,                   // set: STA $2007
            0xA9, 0x00, 0x8D, 0x06, 0x20, 0x8D, 0x06, 0x20, // $2006 = $0000 (the backdrop shows, not $3F01)
            0x40,                               // RTI
        ];
        var rom = new byte[16 + 0x8000 + 0x2000];
        rom[0] = (byte)'N'; rom[1] = (byte)'E'; rom[2] = (byte)'S'; rom[3] = 0x1A; rom[4] = 2; rom[5] = 1;
        code.CopyTo(rom, 16);
        for (int v = 0x7FFA; v <= 0x7FFF; v += 2) { rom[16 + v] = 0x00; rom[16 + v + 1] = 0x80; }
        rom[16 + 0x7FFA] = 0x15; // NMI at $8015
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, rom));
        return nes;
    }

    static bool Reddish(uint c) => (c >> 16 & 0xFF) > (c & 0xFF) + 40;
    static bool Bluish(uint c) => (c & 0xFF) > (c >> 16 & 0xFF) + 40;

    static void NesGlasses()
    {
        var nes = NesGlassesRom();
        IStereoCore s = nes;
        for (int i = 0; i < 20; i++) nes.RunFrame();
        int alternations = 0, consistent = 0, frames = 40;
        var last = StereoEye.None;
        for (int i = 0; i < frames; i++)
        {
            nes.RunFrame();
            var eye = s.LastFrameEye;
            uint px = nes.Ppu.FrameBuffer[120 * 256 + 128];
            if ((eye == StereoEye.Left && Reddish(px)) || (eye == StereoEye.Right && Bluish(px))) consistent++;
            if (eye != last && last != StereoEye.None) alternations++;
            last = eye;
        }
        Check(s.StereoActive && consistent == frames && alternations >= frames - 4,
            $"NES 3D System: active, every frame's eye matches its picture ({consistent}/{frames}), eyes alternate ({alternations})");
        Check(Reddish(s.EyePicture(StereoEye.Left)[100 * 256 + 50]) && Bluish(s.EyePicture(StereoEye.Right)[100 * 256 + 50])
            && s.EyeWidth == 256 && s.EyeHeight == 240,
            "NES 3D System: the left eye's picture is the red frame, the right eye's the blue one (bit 1 = 0: left)");
        var pic = new uint[512 * 240];
        int w = StereoComposer.Compose(s, StereoView.SideBySide, pic);
        Check(w == 512 && Reddish(pic[10 * 512 + 10]) && Bluish(pic[10 * 512 + 300]), "NES 3D System: side by side shows red left, blue right");
        StereoComposer.Compose(s, StereoView.Anaglyph, pic);
        uint an = pic[50 * 256 + 50];
        Check((an >> 16 & 0xFF) > 20 && (an & 0xFF) > 20, $"NES 3D System: the anaglyph mixes both eyes ({an:X8})");
        // the game stops alternating (its 2-D mode): the glasses count as unused half a second later
        nes.Ram[0x10] = 1;
        for (int i = 0; i < ShutterGlasses.ActiveFrames + 2; i++) nes.RunFrame();
        Check(!s.StereoActive && s.LastFrameEye == StereoEye.None, "NES 3D System: off after the game stops alternating");
        nes.Ram[0x10] = 0;
        for (int i = 0; i < 3; i++) nes.RunFrame();
        Check(s.StereoActive, "NES 3D System: on again when it alternates again");
        // the Family BASIC keyboard drives the same bit as its column select: never taken for glasses
        var kb = NesGlassesRom();
        kb.InputConfig = new InputConfig { Expansion = ExpansionDevice.FamilyBasicKeyboard };
        for (int i = 0; i < 30; i++) kb.RunFrame();
        Check(!((IStereoCore)kb).StereoActive, "NES 3D System: not with the Family BASIC keyboard plugged in");
        // an ordinary game: a power cycle forgets the glasses; a ROM that never toggles never turns them on
        nes.PowerOn();
        nes.Ram[0x10] = 1;
        for (int i = 0; i < 40; i++) { nes.RunFrame(); nes.Ram[0x10] = 1; }
        Check(!s.StereoActive, "NES 3D System: a game that never alternates bit 1 is not 3-D");
        // states do not carry the eye pictures (presentation), and a loaded state keeps working
        var nes2 = NesGlassesRom();
        for (int i = 0; i < 30; i++) nes2.RunFrame();
        using var ms = new MemoryStream();
        ((IConsoleCore)nes2).SaveStateRaw(ms);
        ((IConsoleCore)nes2).LoadStateRaw(ms.ToArray());
        for (int i = 0; i < 3; i++) nes2.RunFrame();
        Check(((IStereoCore)nes2).StereoActive, "NES 3D System: still 3-D after a raw state round trip");
    }

    /// <summary>A Master System program (mode 4, display off: the backdrop fills the screen) that writes $FFF8 every vblank,
    /// alternating bit 0 unless RAM $C000 is set, with a red backdrop for the left eye (bit 0 = 1) and a blue one for the right.</summary>
    static Sms SmsGlassesRom()
    {
        byte[] code =
        [
            0xF3, 0x31, 0xF0, 0xDF,                         // di; ld sp,$DFF0
            0x3E, 0x04, 0xD3, 0xBF, 0x3E, 0x80, 0xD3, 0xBF, // register 0 = 4 (mode 4)
            0x3E, 0x00, 0xD3, 0xBF, 0x3E, 0x81, 0xD3, 0xBF, // register 1 = 0 (display off: the backdrop fills the screen)
            0x3E, 0x11, 0xD3, 0xBF, 0x3E, 0xC0, 0xD3, 0xBF, // CRAM address 11h (sprite palette 1)
            0x3E, 0x03, 0xD3, 0xBE, 0x3E, 0x30, 0xD3, 0xBE, // colour 1 = red (03h), colour 2 = blue (30h)
            0x0E, 0x00,                                     // ld c,0
            0xDB, 0xBF, 0xE6, 0x80, 0x28, 0xFA,             // loop: in a,($BF); and $80; jr z,loop
            0x3A, 0x00, 0xC0, 0xB7, 0x20, 0x04,             // ld a,($C000); or a; jr nz,keep
            0x79, 0xEE, 0x01, 0x4F,                         // ld a,c; xor 1; ld c,a
            0x79, 0x32, 0xF8, 0xFF,                         // keep: ld a,c; ld ($FFF8),a
            0xE6, 0x01, 0x3E, 0x02, 0x28, 0x02, 0x3E, 0x01, // and 1; ld a,2 (blue); jr z,+2; ld a,1 (red)
            0xD3, 0xBF, 0x3E, 0x87, 0xD3, 0xBF,             // out ($BF),a; ld a,$87; out ($BF),a  (register 7: backdrop)
            0x18, 0xDC,                                     // jr loop
        ];
        var rom = new byte[0x8000];
        code.CopyTo(rom, 0);
        var sms = new Sms { SampleRate = 48000 };
        sms.Load(rom, SmsModel.MasterSystem, "glasses.sms");
        return sms;
    }

    static void SmsGlasses()
    {
        var sms = SmsGlassesRom();
        IStereoCore s = sms;
        for (int i = 0; i < 20; i++) sms.RunFrame();
        int consistent = 0, alternations = 0, frames = 40;
        var last = StereoEye.None;
        for (int i = 0; i < frames; i++)
        {
            sms.RunFrame();
            var eye = s.LastFrameEye;
            uint px = sms.FrameBuffer[96 * sms.FrameWidth + 128];
            if ((eye == StereoEye.Left && Reddish(px)) || (eye == StereoEye.Right && Bluish(px))) consistent++;
            if (eye != last && last != StereoEye.None) alternations++;
            last = eye;
        }
        Check(s.StereoActive && consistent == frames && alternations >= frames - 4,
            $"Master System 3-D glasses: active, every frame's eye matches its picture ({consistent}/{frames}), eyes alternate ({alternations})");
        Check(Reddish(s.EyePicture(StereoEye.Left)[50 * 256 + 50]) && Bluish(s.EyePicture(StereoEye.Right)[50 * 256 + 50]) && s.EyeHeight == 192,
            "Master System 3-D glasses: bit 0 = 1 is the left eye's frame, 0 the right eye's");
        sms.Write(0xC000, 1);
        for (int i = 0; i < ShutterGlasses.ActiveFrames + 2; i++) sms.RunFrame();
        Check(!s.StereoActive, "Master System 3-D glasses: off after the game stops alternating");
        var gg = new Sms { SampleRate = 48000 };
        var rom = new byte[0x8000];
        Array.Copy(SmsGlassesRom().Cart!.Rom, rom, 0x8000);
        gg.Load(rom, SmsModel.GameGear, "glasses.gg");
        for (int i = 0; i < 30; i++) gg.RunFrame();
        Check(!((IStereoCore)gg).StereoActive, "Master System 3-D glasses: never on the Game Gear");
    }

    static void VirtualBoy(string? path, string? shots)
    {
        path ??= Directory.Exists(@"X:\Emulators\Roms\Nintendo - Virtual Boy")
            ? Directory.GetFiles(@"X:\Emulators\Roms\Nintendo - Virtual Boy", "*.zip").Order(StringComparer.Ordinal).FirstOrDefault(p => p.Contains("Galactic", StringComparison.Ordinal))
            : null;
        if (path == null || !File.Exists(path)) { Console.WriteLine("SKIP  Virtual Boy eyes: no game (--vb <rom|zip>)"); return; }
        var vb = new Vb { SampleRate = 48000, DisplayMode = StereoView.Anaglyph };
        vb.Load(VbTest.ReadRom(path));
        IStereoCore s = vb;
        int differ = 0, frame = 0;
        for (; frame < 1500 && differ == 0; frame++)
        {
            vb.Buttons = VbTest.ScriptedInput(frame);
            vb.RunFrame();
            if (frame % 50 != 49) continue;
            var l = s.EyePicture(StereoEye.Left);
            var r = s.EyePicture(StereoEye.Right);
            differ = 0;
            for (int i = 0; i < l.Length; i++) if (l[i] != r[i]) differ++;
        }
        Check(s.StereoActive && s.LastFrameEye == StereoEye.Both && s.EyesAreRedMonochrome && s.EyeWidth == 384 && s.EyeHeight == 224,
            "Virtual Boy: both eyes every frame, 384x224, red monochrome");
        Check(differ > 0, $"Virtual Boy: the eyes differ ({differ} pixels at frame {frame}: the game's depth)");
        var pic = new uint[768 * 224];
        StereoComposer.Compose(s, StereoView.Anaglyph, pic);
        bool same = pic.AsSpan(0, 384 * 224).SequenceEqual(vb.FrameBuffer.AsSpan(0, 384 * 224));
        Check(same, "Virtual Boy: the core's anaglyph frame is the shared composer's");
        vb.DisplayMode = StereoView.SideBySide;
        vb.Vip.Compose(vb.FrameBuffer, StereoView.SideBySide);
        bool halves = true;
        for (int y = 0; y < 224 && halves; y++)
            halves = vb.FrameBuffer.AsSpan(y * 768, 384).SequenceEqual(s.EyePicture(StereoEye.Left).Slice(y * 384, 384))
                && vb.FrameBuffer.AsSpan(y * 768 + 384, 384).SequenceEqual(s.EyePicture(StereoEye.Right).Slice(y * 384, 384));
        Check(halves && vb.FrameWidth == 768, "Virtual Boy: side by side = the left eye's picture, then the right eye's");
        if (shots != null)
        {
            PngWriter.Save(Path.Combine(shots, "vb_sbs.png"), vb.FrameBuffer.AsSpan(0, 768 * 224), 768, 224);
            var cb = new CardboardDistortion(CardboardParams.Default, 1280, 640, 1280 / 0.135, 640 / 0.068);
            var screen = new uint[1280 * 640];
            cb.Render(s.EyePicture(StereoEye.Left), s.EyePicture(StereoEye.Right), 384, 224, 384 / 224.0, 0xFF101010, screen);
            PngWriter.Save(Path.Combine(shots, "vb_cardboard.png"), screen, 1280, 640);
        }
    }

    // ------------------------------------------------------------------ Cardboard

    static void Profile()
    {
        var lines = File.ReadAllLines(Path.Combine(Fixtures, "sample_params.txt"));
        byte[] bytes = Convert.FromHexString(lines[0]);
        var p = CardboardParams.Decode(bytes);
        Check(p.Vendor == "BeamRacer test" && p.Model == "Sample viewer" && Near(p.ScreenToLens, 0.042) && Near(p.InterLens, 0.063)
            && Near(p.TrayToLens, 0.035) && p.FovLeft == 50 && p.FovRight == 50 && p.FovBottom == 50 && p.FovTop == 50
            && Near(p.K1, 0.3) && Near(p.K2, 0.2) && p.Alignment == CardboardAlignment.Center && p.PrimaryButton == 2,
            "profile: a DeviceParams written by hand from the public field list decodes to its values");
        Check(CardboardParams.Decode(p.Encode()) == p, "profile: encode then decode gives the same profile");
        Check(CardboardParams.FromUrl(lines[1], out var fromUrl) == CardboardUrlKind.Params && fromUrl == p,
            "profile: the viewer URL's p parameter (base64url, no padding) is the profile");
        Check(CardboardParams.FromUrl(p.ToUrl(), out var again) == CardboardUrlKind.Params && again == p, "profile: ToUrl round trip");
        Check(CardboardParams.FromUrl("http://google.com/cardboard", out var v1) == CardboardUrlKind.CardboardV1 && v1 == CardboardParams.CardboardV1
            && CardboardParams.FromUrl("goo.gl/aBcDeF", out var none) == CardboardUrlKind.NeedsFetch && none == null
            && CardboardParams.FromUrl("hello world", out _) == CardboardUrlKind.NotCardboard
            && CardboardParams.FromUrl("mailto:x@y", out _) == CardboardUrlKind.NotCardboard
            && CardboardParams.FromUrl("", out _) == CardboardUrlKind.NotCardboard,
            "profile: the original viewer's URL, a short link (fetch only on request), not a URL");
        Check(CardboardParams.Decode([]) == CardboardParams.Default with { Vendor = "", Model = "" }, "profile: an empty profile is the defaults");
        // damaged profiles are refused with InvalidDataException, never anything else
        byte[][] bad =
        [
            [0x1D, 0x00, 0x00],                         // truncated float
            [0x0A, 0x7F, 0x41],                         // length past the end
            [0x0B],                                     // wire type 3
            [0x1D, 0x00, 0x00, 0x80, 0xBF],             // negative distance
            [0x2A, 0x04, 0, 0, 0x48, 0x42],             // field of view with one value
            [0x58, 0x09],                               // alignment 9
            [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF], // a key that never ends
        ];
        int refused = bad.Count(b => Throws(() => CardboardParams.Decode(b)));
        Check(refused == bad.Length, $"profile: damaged profiles refused ({refused}/{bad.Length})");
        var rnd = new Random(1234);
        int other = 0;
        for (int i = 0; i < 20000; i++)
        {
            var m = (byte[])bytes.Clone();
            for (int k = rnd.Next(1, 4); k > 0; k--) m[rnd.Next(m.Length)] = (byte)rnd.Next(256);
            if (rnd.Next(4) == 0) m = m.AsSpan(0, rnd.Next(m.Length)).ToArray();
            try { CardboardParams.Decode(m); }
            catch (InvalidDataException) { }
            catch (Exception) { other++; }
        }
        Check(other == 0, $"profile: 20000 mutated profiles: only InvalidDataException ({other} other)");
        Check(Throws(() => CardboardParams.FromUrl("https://google.com/cardboard/cfg?p=!!!", out _)), "profile: bad base64 refused");
    }

    static bool Throws(Action a)
    {
        try { a(); return false; }
        catch (InvalidDataException) { return true; }
    }

    static bool Near(double a, double b, double eps = 1e-5) => Math.Abs(a - b) <= eps;

    static void Distortion(string? shots)
    {
        Check(CardboardDistortion.Factor(0.441, 0.156, 0) == 1 && Near(CardboardDistortion.Factor(0.441, 0.156, 0.5), 1 + 0.441 * 0.25 + 0.156 * 0.0625),
            "distortion: factor 1 + K1 r^2 + K2 r^4");
        // a 1280x640 screen of 0.135 x 0.068 m (a 6" phone), the generic viewer
        var v = CardboardParams.Default;
        var d = new CardboardDistortion(v, 1280, 640, 1280 / 0.135, 640 / 0.068);
        var (lx, ly) = d.LensCentre(false);
        var (rx, ry) = d.LensCentre(true);
        Check(Near(rx - lx, v.InterLens * 1280 / 0.135, 1e-6) && Near(ly, 640 - v.TrayToLens * 640 / 0.068, 1e-6) && Near(lx + rx, 1280, 1e-6),
            "distortion: lens centres inter-lens apart about the middle, tray-to-lens above the bottom");
        var c = new CardboardDistortion(v with { Alignment = CardboardAlignment.Center }, 1280, 640, 1280 / 0.135, 640 / 0.068);
        var t = new CardboardDistortion(v with { Alignment = CardboardAlignment.Top }, 1280, 640, 1280 / 0.135, 640 / 0.068);
        Check(c.LensCentre(false).Y == 320 && Near(t.LensCentre(false).Y, v.TrayToLens * 640 / 0.068), "distortion: centre and top alignment");
        var at = d.SeenAt(false, lx, ly);
        Check(at.Visible && Near(at.X, 0) && Near(at.Y, 0), "distortion: the lens centre is seen straight ahead");
        // a point r (tan-angle) to the right of the left lens's centre is seen at r (1 + K1 r^2 + K2 r^4)
        double r = 0.3, px = lx + r * v.ScreenToLens * 1280 / 0.135;
        var seen = d.SeenAt(false, px, ly);
        Check(Near(seen.X, r * CardboardDistortion.Factor(v.K1, v.K2, r), 1e-9) && Near(seen.Y, 0, 1e-12), "distortion: a screen point is seen further out by the factor");
        var mirror = d.SeenAt(true, 1280 - px, ly);
        Check(Near(mirror.X, -seen.X, 1e-9), "distortion: the right eye is the left eye's mirror image");
        Check(!d.SeenAt(false, 700, 320).Visible && !d.SeenAt(true, 600, 320).Visible, "distortion: each eye sees only its half");
        // the pre-warp is a barrel: the picture's top edge comes nearer the lens centre's row away from the lens centre's column
        double EdgeRow(double col)
        {
            for (double y = ly; y > 0; y -= 0.25)
            {
                var s = d.SeenAt(false, col, y);
                if (d.PictureAt(s.X, s.Y, 4.0 / 3).V < 0) return y;
            }
            return 0;
        }
        double mid = EdgeRow(lx), side = EdgeRow(lx - 150);
        Check(mid < side, $"distortion: the picture's top edge curves (row {mid:F1} above the lens, {side:F1} 150 px aside)");
        // the CPU render: the picture's centre at each lens centre, black outside the lenses
        uint[] pic = new uint[16 * 12];
        for (int i = 0; i < pic.Length; i++) pic[i] = i % 16 < 8 ? 0xFFFF0000u : 0xFF0000FFu;
        uint[] right = new uint[16 * 12];
        Array.Fill(right, 0xFF00FF00u);
        var screen = new uint[1280 * 640];
        d.Render(pic, right, 16, 12, 4.0 / 3, 0xFF202020, screen);
        uint leftCentreL = screen[(int)ly * 1280 + (int)lx - 3], leftCentreR = screen[(int)ly * 1280 + (int)lx + 3], rightCentre = screen[(int)ry * 1280 + (int)rx];
        Check(leftCentreL == 0xFFFF0000 && leftCentreR == 0xFF0000FF && rightCentre == 0xFF00FF00 && screen[0] == 0xFF000000 && screen[1279] == 0xFF000000,
            "distortion: render: each eye's own picture centred on its lens, black past the lens");
        int bg = screen.Count(x => x == 0xFF202020);
        Check(bg > 0, "distortion: render: the background around the virtual screen");
        var u = d.Uniforms(true, 4.0 / 3);
        Check(u.Length == 20 && Near(u[0], rx, 1e-3) && Near(u[10], d.ScreenHalfHeight, 1e-6) && u[16] == 640 && u[17] == 1280, "distortion: the shader's uniforms for the right eye");
        if (shots != null) PngWriter.Save(Path.Combine(shots, "cardboard_test.png"), screen, 1280, 640);
    }

    // ------------------------------------------------------------------ QR codes

    static void Rs()
    {
        var rnd = new Random(7);
        int ok = 0, refused = 0, trials = 300;
        for (int i = 0; i < trials; i++)
        {
            int dataLen = rnd.Next(9, 120), ec = rnd.Next(4, 30) & ~1;
            var data = new byte[dataLen];
            rnd.NextBytes(data);
            var block = data.Concat(ReedSolomon.Encode(data, ec)).ToArray();
            var damaged = (byte[])block.Clone();
            int errors = rnd.Next(0, ec / 2 + 1);
            foreach (int pos in Enumerable.Range(0, damaged.Length).OrderBy(_ => rnd.Next()).Take(errors)) damaged[pos] ^= (byte)rnd.Next(1, 256);
            if (ReedSolomon.Correct(damaged, ec) && damaged.SequenceEqual(block)) ok++;
            var worse = (byte[])block.Clone();
            foreach (int pos in Enumerable.Range(0, worse.Length).OrderBy(_ => rnd.Next()).Take(ec / 2 + 2)) worse[pos] ^= (byte)rnd.Next(1, 256);
            if (!ReedSolomon.Correct(worse, ec) || !worse.SequenceEqual(block)) refused++;
        }
        Check(ok == trials, $"Reed-Solomon: up to n/2 wrong codewords corrected ({ok}/{trials})");
        Check(refused == trials, $"Reed-Solomon: too many errors never 'corrected' to the original ({refused}/{trials})");
        // the standard's own example: "01234567" version 1-M's 16 data codewords and their 10 EC codewords (ISO 18004 Annex I)
        byte[] d = [0x10, 0x20, 0x0C, 0x56, 0x61, 0x80, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11];
        byte[] want = [0xA5, 0x24, 0xD4, 0xC1, 0xED, 0x36, 0xC7, 0x87, 0x2C, 0x55];
        Check(ReedSolomon.Encode(d, 10).SequenceEqual(want), "Reed-Solomon: the QR standard's worked example (01234567, 1-M)");
    }

    static void Qr()
    {
        var lines = File.ReadAllLines(Path.Combine(Fixtures, "sample_params.txt"));
        string url = lines[1];
        (string File, string Text)[] cases =
        [
            ("qr_cfg_m.png", url), ("qr_cfg_l.png", url), ("qr_short_l.png", "https://goo.gl/aBcDeF"),
            ("qr_hello_q.png", "HELLO WORLD"), ("qr_digits_h.png", "01234567890123"),
            ("qr_cfg_camera1.png", url), ("qr_short_camera2.png", "https://goo.gl/aBcDeF"),
        ];
        foreach (var (file, text) in cases)
        {
            var (luma, w, h) = Grey(Path.Combine(Fixtures, file));
            string? got = QrDecoder.Decode(luma, w, h);
            Check(got == text, $"QR: {file} reads \"{Short(got)}\"");
            // turned a quarter, a half and three quarters, and mirrored rows (a front camera's picture) must not crash
            if (file == "qr_cfg_m.png")
                foreach (int quarter in new[] { 1, 2, 3 })
                {
                    var (rl, rw, rh) = Rotate(luma, w, h, quarter);
                    Check(QrDecoder.Decode(rl, rw, rh) == text, $"QR: {file} turned {quarter * 90} degrees");
                }
        }
        var (lumaUrl, uw, uh) = Grey(Path.Combine(Fixtures, "qr_cfg_camera1.png"));
        Check(CardboardParams.FromUrl(QrDecoder.Decode(lumaUrl, uw, uh) ?? "", out var p) == CardboardUrlKind.Params && p?.Model == "Sample viewer",
            "QR: a camera picture of a viewer's code gives its profile");
        var blank = new byte[320 * 240];
        Array.Fill(blank, (byte)200);
        var rnd = new Random(3);
        var noise = new byte[320 * 240];
        rnd.NextBytes(noise);
        Check(QrDecoder.Decode(blank, 320, 240) == null && QrDecoder.Decode(noise, 320, 240) == null && QrDecoder.Decode(blank, 10, 10) == null,
            "QR: blank, noise and tiny pictures read nothing");
        // the function-module map leaves exactly the standard's codeword count plus remainder bits (versions 1-10)
        int[] remainder = [0, 7, 7, 7, 7, 7, 0, 0, 0, 0];
        bool counts = true;
        for (int v = 1; v <= 10; v++)
        {
            var f = QrDecoder_FunctionCount(v, out int dataModules);
            var l = QrDecoderLayout(v);
            counts &= dataModules == l * 8 + remainder[v - 1] && f > 0;
        }
        Check(counts, "QR: data modules = 8 x codewords + remainder bits for versions 1-10");
    }

    static int QrDecoder_FunctionCount(int version, out int data)
    {
        int dim = 17 + 4 * version, function = 0;
        var map = QrDecoder.FunctionModules(version);
        for (int r = 0; r < dim; r++) for (int c = 0; c < dim; c++) if (map[r, c]) function++;
        data = dim * dim - function;
        return function;
    }

    static int QrDecoderLayout(int version)
    {
        var l = QrDecoder.BlockLayout(version, QrDecoder.LevelL);
        return l[1] * (l[2] + l[0]) + l[3] * (l[4] + l[0]);
    }

    static string Short(string? s) => s == null ? "(nothing)" : s.Length > 48 ? s[..48] + "..." : s;

    static (byte[] Luma, int W, int H) Grey(string path)
    {
        var px = PngReader.Decode(File.ReadAllBytes(path), out int w, out int h);
        var l = new byte[w * h];
        for (int i = 0; i < l.Length; i++) l[i] = (byte)StereoComposer.Luma(px[i]);
        return (l, w, h);
    }

    static (byte[] Luma, int W, int H) Rotate(byte[] src, int w, int h, int quarters)
    {
        var cur = src; int cw = w, ch = h;
        for (int q = 0; q < quarters; q++)
        {
            var next = new byte[cw * ch];
            for (int y = 0; y < ch; y++) for (int x = 0; x < cw; x++) next[x * ch + (ch - 1 - y)] = cur[y * cw + x];
            cur = next; (cw, ch) = (ch, cw);
        }
        return (cur, cw, ch);
    }

    // ------------------------------------------------------------------ OpenXR session

    /// <summary>A scripted OpenXR runtime: results per call and a queue of events; records the calls.</summary>
    sealed class FakeXr : IXrRuntime
    {
        public readonly List<string> Calls = [];
        public readonly Queue<XrEvent> Events = new();
        public bool NoRuntime;
        public int HeadsetOffFor;
        public XrCallResult FrameResult = XrCallResult.Ok;
        public bool Menu;
        public string? Error => null;
        public string RuntimeName => "Fake";
        public XrCallResult CreateInstance() { Calls.Add("instance"); return NoRuntime ? XrCallResult.RuntimeUnavailable : XrCallResult.Ok; }
        public XrCallResult GetSystem() { Calls.Add("system"); return HeadsetOffFor-- > 0 ? XrCallResult.HeadsetUnavailable : XrCallResult.Ok; }
        public XrCallResult CreateSession() { Calls.Add("session"); return XrCallResult.Ok; }
        public bool PollEvent(out XrEvent e) => Events.TryDequeue(out e);
        public XrCallResult BeginSession() { Calls.Add("begin"); return XrCallResult.Ok; }
        public XrCallResult EndSession() { Calls.Add("end"); return XrCallResult.Ok; }
        public XrCallResult RequestExitSession() { Calls.Add("exit"); return XrCallResult.Ok; }
        public void DestroySession() => Calls.Add("destroysession");
        public void DestroyInstance() => Calls.Add("destroyinstance");
        public XrCallResult Frame(bool focused, out bool menuPressed)
        {
            Calls.Add("frame");
            menuPressed = Menu; Menu = false;
            var r = FrameResult; FrameResult = XrCallResult.Ok;
            return r;
        }
        public void Recenter() => Calls.Add("recenter");
        public void Dispose() { }
        public int Count(string call) => Calls.Count(c => c == call);
    }

    sealed class FakeHost : IVrHost
    {
        public bool Paused { get; set; }
        public readonly List<string> Messages = [];
        public void Notify(string message) => Messages.Add(message);
    }

    static void Xr()
    {
        // no runtime: one clear message, nothing else
        {
            var xr = new FakeXr { NoRuntime = true };
            var host = new FakeHost();
            var m = new XrSessionMachine(xr, host);
            m.Start();
            for (int t = 0; t < 5; t++) m.Step(t * 100);
            Check(m.Phase == XrPhase.NoRuntime && m.Finished && host.Messages.Count == 1 && host.Messages[0].StartsWith("No VR runtime found: install SteamVR", StringComparison.Ordinal)
                && xr.Count("system") == 0, "XR: no runtime: \"No VR runtime found: install SteamVR\", finished");
        }
        // headset off, then on; ready, focus, focus lost and back; the menu button; the user ends VR
        {
            var xr = new FakeXr { HeadsetOffFor = 2 };
            var host = new FakeHost();
            var m = new XrSessionMachine(xr, host);
            m.Start();
            long now = 0;
            m.Step(now);
            Check(m.Phase == XrPhase.WaitingForHeadset && xr.Count("instance") == 1, "XR: headset off: waiting for it");
            m.Step(now += 500);
            Check(xr.Count("system") == 1, "XR: no new attempt before the retry time");
            m.Step(now += XrSessionMachine.RetryMs);
            m.Step(now += XrSessionMachine.RetryMs);
            Check(m.Phase == XrPhase.Idle && xr.Count("system") == 3 && xr.Count("session") == 1 && xr.Count("instance") == 1,
                "XR: headset on: one instance, the session created on the third attempt");
            m.Step(now += 50);
            Check(xr.Count("frame") == 0, "XR: no frames before the runtime is ready");
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Ready));
            m.Step(now += 50);
            Check(m.Phase == XrPhase.Running && xr.Count("begin") == 1 && xr.Count("frame") == 1, "XR: ready: session begun, frames run");
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Synchronized));
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Visible));
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Focused));
            m.Step(now += 11);
            Check(!host.Paused && m.SessionState == XrSessionState.Focused, "XR: visible then focused: the game runs");
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Visible));
            m.Step(now += 11);
            Check(host.Paused, "XR: focus lost (a runtime menu, the headset off the head): paused");
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Focused));
            m.Step(now += 11);
            Check(!host.Paused, "XR: focus back: resumed");
            xr.Menu = true;
            m.Step(now += 11);
            Check(host.Paused, "XR: controller menu button: paused");
            xr.Menu = true;
            m.Step(now += 11);
            Check(!host.Paused, "XR: menu button again: resumed");
            // a pause the user made stays when focus comes back
            host.Paused = true;
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Visible));
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Focused));
            m.Step(now += 11);
            Check(host.Paused, "XR: the user's own pause is kept across a focus change");
            host.Paused = false;
            // the user ends VR: exit requested, frames go on until the runtime stops the session
            m.Stop();
            m.Step(now += 11);
            Check(m.Phase == XrPhase.Stopping && xr.Count("exit") == 1, "XR: stop: exit requested");
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Visible));
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Synchronized));
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Stopping));
            m.Step(now += 11);
            Check(xr.Count("end") == 1 && !host.Paused, "XR: stopping: session ended (not paused by the stop)");
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Idle));
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Exiting));
            m.Step(now += 11);
            Check(m.Phase == XrPhase.Off && m.Finished && xr.Count("destroysession") == 1 && xr.Count("destroyinstance") == 1,
                "XR: exiting: session and instance destroyed, back to the window");
        }
        // the headset goes away mid-session (loss pending), comes back
        {
            var xr = new FakeXr();
            var host = new FakeHost();
            var m = Running(xr, host, out long now);
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.LossPending));
            m.Step(now += 11);
            Check(m.Phase == XrPhase.WaitingForHeadset && xr.Count("destroysession") == 1 && host.Paused, "XR: loss pending: session destroyed, paused, waiting");
            m.Step(now += XrSessionMachine.RetryMs);
            Check(m.Phase == XrPhase.Idle && xr.Count("session") == 2 && xr.Count("instance") == 1, "XR: the headset back: a new session on the same instance");
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Ready));
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Focused));
            m.Step(now += 11);
            Check(m.Phase == XrPhase.Running && !host.Paused, "XR: running again and resumed");
            // a frame call reports the session lost
            xr.FrameResult = XrCallResult.SessionLost;
            m.Step(now += 11);
            Check(m.Phase == XrPhase.WaitingForHeadset && xr.Count("destroysession") == 2, "XR: session lost in a frame: waiting again");
            m.Stop();
            m.Step(now += 11);
            Check(m.Phase == XrPhase.Off && xr.Count("destroyinstance") == 1 && !host.Paused, "XR: stop while waiting: off at once, not left paused");
        }
        // the runtime ends the session itself (SteamVR quit) / the instance goes away
        {
            var xr = new FakeXr();
            var host = new FakeHost();
            var m = Running(xr, host, out long now);
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Stopping));
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Idle));
            xr.Events.Enqueue(XrEvent.Session(XrSessionState.Exiting));
            m.Step(now += 11);
            Check(m.Phase == XrPhase.Off && xr.Count("end") == 1 && xr.Count("destroyinstance") == 1 && !host.Paused
                && host.Messages[^1].Contains("back to the window", StringComparison.Ordinal), "XR: the runtime exits: back to the window, playing");
            var xr2 = new FakeXr();
            var m2 = Running(xr2, host, out now);
            xr2.Events.Enqueue(XrEvent.InstanceLoss);
            m2.Step(now += 11);
            Check(m2.Phase == XrPhase.Off && xr2.Count("destroyinstance") == 1, "XR: instance loss: VR ends");
            var xr3 = new FakeXr();
            var m3 = Running(xr3, host, out now);
            xr3.FrameResult = XrCallResult.InstanceLost;
            m3.Step(now += 11);
            Check(m3.Phase == XrPhase.Off && xr3.Count("destroyinstance") == 1, "XR: instance lost in a frame: VR ends");
        }
        // the runtime never lets go: the stop times out
        {
            var xr = new FakeXr();
            var host = new FakeHost();
            var m = Running(xr, host, out long now);
            m.Stop();
            m.Step(now += 11);
            for (int i = 0; i < 10; i++) m.Step(now += 100);
            Check(m.Phase == XrPhase.Stopping, "XR: waiting for the runtime after a stop");
            m.Step(now += XrSessionMachine.StopTimeoutMs);
            Check(m.Phase == XrPhase.Off && xr.Count("destroyinstance") == 1, "XR: the stop gives up after the timeout and destroys everything");
        }
    }

    static XrSessionMachine Running(FakeXr xr, FakeHost host, out long now)
    {
        var m = new XrSessionMachine(xr, host);
        m.Start();
        now = 0;
        m.Step(now);
        xr.Events.Enqueue(XrEvent.Session(XrSessionState.Ready));
        xr.Events.Enqueue(XrEvent.Session(XrSessionState.Synchronized));
        xr.Events.Enqueue(XrEvent.Session(XrSessionState.Visible));
        xr.Events.Enqueue(XrEvent.Session(XrSessionState.Focused));
        m.Step(now += 11);
        return m;
    }

    // ------------------------------------------------------------------ layout and feed

    static void Layout()
    {
        var s = new VrSettings { Distance = 2, ScreenWidth = 3, Height = 0.1 };
        var p = VrLayout.Screen(s, VrPose.Identity with { Y = 1.6 });
        Check(Near(p.X, 0) && Near(p.Y, 1.7) && Near(p.Z, -2) && Near(p.Qw, 1), "layout: world-locked straight ahead at the head's height plus the setting");
        // a head turned 90 degrees to the left (looking along -X) and tilted: the screen is to the left, upright, facing back
        var head = Mul(VrPose.FromYaw(Math.PI / 2, 0.5, 1.2, 0.3), new VrPose(Math.Sin(0.2), 0, 0, Math.Cos(0.2), 0, 0, 0));
        var q = VrLayout.Screen(s, head);
        var (nx, ny, nz) = q.Rotate(0, 0, 1);
        var (ux, uy, uz) = q.Rotate(0, 1, 0);
        Check(Near(q.X, 0.5 - 2, 1e-9) && Near(q.Z, 0.3, 1e-9) && Near(q.Y, 1.3, 1e-9) && Near(nx, 1, 1e-9) && Near(nz, 0, 1e-9) && Near(uy, 1, 1e-9) && Near(ux, 0, 1e-9) && Near(uz, 0, 1e-9) && Near(ny, 0, 1e-9),
            "layout: from a turned, tilted head: in front along its yaw, upright, facing it");
        var hl = VrLayout.Screen(s with { HeadLocked = true }, head);
        Check(hl == VrPose.FromYaw(0, 0, 0.1, -2), "layout: head-locked: fixed in the view space");
        var (w, h) = VrLayout.ScreenSize(s, 4.0 / 3);
        Check(Near(w, 3) && Near(h, 2.25) && VrLayout.ScreenSize(s, double.NaN).H > 0, "layout: screen size from the aspect");
        // a frame image 1000x800 whose picture is (200, 100, 600, 450): the frame quad is larger and offset
        var (fp, fw, fh) = VrLayout.Frame(VrPose.Identity with { Z = -2 }, 3, 2.25, 1000, 800, 200, 100, 600, 450);
        Check(Near(fw, 5) && Near(fh, 4) && Near(fp.X, 0) && Near(fp.Y, -(400 - 325) * 0.005) && Near(fp.Z, -2 - VrLayout.FrameGap),
            "layout: the TV frame quad sized and moved so its opening is on the picture, just behind it");
        var (wp, ww, _) = VrLayout.Wall(VrPose.Identity with { Z = -2 }, 3, 2.25);
        Check(Near(wp.Z, -2 - VrLayout.WallGap) && Near(ww, 12), "layout: the dim room's back wall behind the screen");
        var c = new VrSettings { ScreenWidth = -5, Distance = double.NaN, Height = 99 }.Clamped();
        Check(c.ScreenWidth == 0.3 && c.Distance == 2.5 && c.Height == 3, "layout: settings clamped");
    }

    static VrPose Mul(VrPose a, VrPose b)
    {
        // a * b (b's rotation first), positions: a's
        double w = a.Qw * b.Qw - a.Qx * b.Qx - a.Qy * b.Qy - a.Qz * b.Qz;
        double x = a.Qw * b.Qx + a.Qx * b.Qw + a.Qy * b.Qz - a.Qz * b.Qy;
        double y = a.Qw * b.Qy - a.Qx * b.Qz + a.Qy * b.Qw + a.Qz * b.Qx;
        double z = a.Qw * b.Qz + a.Qx * b.Qy - a.Qy * b.Qx + a.Qz * b.Qw;
        return new VrPose(x, y, z, w, a.X, a.Y, a.Z);
    }

    static void Feed()
    {
        var f = new VrFeed();
        var into = new VrPicture();
        Check(!f.TakeLatest(into), "feed: nothing before the first picture");
        uint[] l = [1, 2, 3, 4], r = [5, 6, 7, 8];
        f.Publish(l, r, 2, 2, 1.5);
        Check(f.TakeLatest(into) && into.Stereo && into.Left.SequenceEqual(l) && into.Right.SequenceEqual(r) && into.Aspect == 1.5, "feed: a stereo pair");
        Check(!f.TakeLatest(into), "feed: the same picture is not taken twice");
        f.Publish(l, default, 2, 2, 1);
        f.Publish(r, default, 2, 2, 1);
        Check(f.TakeLatest(into) && !into.Stereo && into.Left.SequenceEqual(r), "feed: the headset takes the newest of several pictures");
        uint[] dest = [];
        var (w, h) = VrFeed.Upscale([0xFFFFFFFF, 0xFF000000], 2, 1, 3, true, ref dest);
        Check(w == 6 && h == 3 && dest[0] == 0xFFFFFFFF && dest[3] == 0xFF000000 && dest[2 * 6] == 0xFFBDBDBD,
            "feed: upscale by whole numbers, light scanlines on the last line of each");
        (w, h) = VrFeed.Upscale([0xFF123456], 1, 1, 1000, false, ref dest);
        Check(w == 4 && h == 4 && dest[15] == 0xFF123456, "feed: at most 4x");
    }
}
