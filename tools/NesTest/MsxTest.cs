using MsxCore;
using NesCore.Media;
using NesCore.Systems;

/// <summary>
/// msxtest: the MSX and MSX2 (MsxCore) with BeamRacer's own BIOS. A test cartridge built here (no game ROM needed) boots through
/// the BIOS's cartridge scan, prints through CHPUT, echoes typed keys through CHGET and reads the joystick through GTSTCK; then
/// determinism, save-state round trips, the PSG, the cartridge mappers, the V9938 (ports, palette, every bitmap mode's commands,
/// sprite mode 2, the line interrupt) and the tape. Exit code 1 on any failure.
///   NesTest msxtest [--shots dir]
///   NesTest msxshot &lt;file&gt; &lt;out.png&gt; [--frames N] [--msx2]
/// </summary>
static partial class MsxTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    public static int Run(string[] a)
    {
        string? shots = null;
        for (int i = 1; i < a.Length; i++) if (a[i] == "--shots") shots = a[++i];
        foreach (var model in new[] { MsxModel.Msx1, MsxModel.Msx2 })
        {
            Boot(model, shots);
            Typing(model);
            States(model);
            BiosRefusals(model);
            BrotliBomb(model);
            LargeDisks(model);
        }
        Psg();
        Mappers();
        V9938Ports();
        V9938Commands();
        V9938Sprites();
        Tape();
        VramRoutineRegisters();
        ScreenModeR1();
        SnsmatEnablesInterrupts();
        VramRoutineFlags();
        Basic();
        JapaneseFont();
        Fixture();
        Console.WriteLine(_fail == 0 ? "msxtest: all passed" : $"msxtest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ the test cartridge

    /// <summary>The desktop selftest's MSX pass runs tools/NesTest/fixtures/msx/hello.rom: it must be this test's cartridge
    /// (written there when missing or stale).</summary>
    static void Fixture()
    {
        string? dir = null;
        // NesTest runs from the repo root (the test ROMs are relative), and may be built outside the repo: try the working
        // directory first, then the folders above the build.
        foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            for (var d = new DirectoryInfo(start); d != null && dir == null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "tools", "NesTest", "fixtures"))) dir = Path.Combine(d.FullName, "tools", "NesTest", "fixtures", "msx");
            if (dir != null) break;
        }
        if (dir == null) { Check(false, "fixtures: the tools/NesTest/fixtures folder is found"); return; }
        string path = Path.Combine(dir, "hello.rom");
        var rom = TestCartridge();
        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(rom))
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(path, rom);
            Console.WriteLine("wrote " + path);
        }
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(rom), "fixtures: msx/hello.rom is the test cartridge");
    }

    /// <summary>Sixteen 720 KB disks written all over (incompressible) in the MSX's disk drive media: the state holds them all, and a load
    /// into a new machine brings each back as saved. The console's own part of a state is about 8 MB, so this passes only when the disks
    /// count toward the state's limit.</summary>
    static void LargeDisks(MsxModel model)
    {
        string n = model == MsxModel.Msx1 ? "MSX1" : "MSX2";
        const int count = 16, size = 720 * 1024;
        var imgs = RandomDisks.Empty(count, size, ".dsk");
        var src = new Msx(model, MsxRegion.Europe, false) { SampleRate = 44100 };
        src.Load("test.rom", TestCartridge(), new MediaSet(imgs));
        RandomDisks.Fill(new Random(count + size), imgs);
        byte[] file;
        try { file = src.SaveState(); }
        catch (Exception e) { Check(false, $"{n}: {count} disks of 720 KB written all over are saved ({e.GetType().Name}: {e.Message})"); return; }
        var dsts = RandomDisks.Empty(count, size, ".dsk");
        var dst = new Msx(model, MsxRegion.Europe, false) { SampleRate = 44100 };
        dst.Load("test.rom", TestCartridge(), new MediaSet(dsts));
        string got;
        try { dst.LoadState(file); got = "loaded"; }
        catch (Exception e) { got = e.GetType().Name + ": " + e.Message; }
        Check(got == "loaded" && RandomDisks.Same(dsts, imgs),
            $"{n}: {count} disks of 720 KB written all over load back as saved ({file.Length >> 20} MB compressed, {got})");
    }

    /// <summary>A 16 KB cartridge at 4000h: SCREEN 1 (INIT32), "HELLO MSX" through CHPUT, then a loop that stores GTSTCK(0) at
    /// C000h, GTTRIG(0) at C001h and echoes keys (CHSNS / CHGET / CHPUT).</summary>
    internal static byte[] TestCartridge()
    {
        var r = new byte[0x4000];
        r[0] = (byte)'A'; r[1] = (byte)'B'; r[2] = 0x10; r[3] = 0x40;
        var c = new List<byte>();
        void B(params int[] b) { foreach (int x in b) c.Add((byte)x); }
        B(0xF3);                         // DI
        B(0x31, 0x00, 0xF0);             // LD SP,F000h
        B(0xCD, 0x6F, 0x00);             // CALL INIT32
        B(0x21, 0x00, 0x41);             // LD HL,msg (4100h)
        int loop = c.Count;
        B(0x7E, 0xB7);                   // LD A,(HL) / OR A
        B(0x28, 0x06);                   // JR Z,+6
        B(0xCD, 0xA2, 0x00, 0x23);       // CALL CHPUT / INC HL
        B(0x18, (byte)(loop - (c.Count + 2)));
        B(0xFB);                         // EI
        int main = c.Count;
        B(0x76);                         // HALT
        B(0xAF, 0xCD, 0xD5, 0x00);       // XOR A / CALL GTSTCK
        B(0x32, 0x00, 0xC0);             // LD (C000h),A
        B(0xAF, 0xCD, 0xD8, 0x00);       // XOR A / CALL GTTRIG
        B(0x32, 0x01, 0xC0);             // LD (C001h),A
        B(0xCD, 0x9C, 0x00);             // CALL CHSNS
        B(0x28, 0x06);                   // JR Z,+6
        B(0xCD, 0x9F, 0x00);             // CALL CHGET
        B(0xCD, 0xA2, 0x00);             // CALL CHPUT
        B(0x18, (byte)(main - (c.Count + 2)));
        c.CopyTo(r, 0x10);
        "HELLO MSX\0"u8.CopyTo(r.AsSpan(0x100));
        return r;
    }

    /// <summary>SNSMAT returns with interrupts enabled, like the VDP routines: Exoide-Z disables them, reads the keyboard through
    /// SNSMAT and then waits for the counter its interrupt routine steps (docs/site/errata.md). LD A,I copies IFF2 to P/V.</summary>
    static void SnsmatEnablesInterrupts()
    {
        var r = new byte[0x4000];
        r[0] = (byte)'A'; r[1] = (byte)'B'; r[2] = 0x10; r[3] = 0x40;
        byte[] c =
        [
            0xF3, 0x31, 0x00, 0xF0,       // DI / LD SP,F000h
            0x3E, 0x08, 0xCD, 0x41, 0x01, // LD A,8 / CALL SNSMAT
            0xED, 0x57, 0xF3,             // LD A,I / DI
            0xF5, 0xE1, 0x22, 0x00, 0xE0, // PUSH AF / POP HL / LD (E000h),HL
            0x18, 0xFE,
        ];
        c.CopyTo(r, 0x10);
        foreach (var model in new[] { MsxModel.Msx1, MsxModel.Msx2 })
        {
            var m = Machine(model, r, "snsmat.rom");
            Frames(m, 60);
            Check((m.Peek(0xE000) & 0x04) != 0, $"{N(model)}: SNSMAT returns with interrupts enabled (F {m.Peek(0xE000):X2})");
        }
    }

    /// <summary>R1 after the screen-mode routines, as the original BIOS leaves it (seen by running it, not by reading it): the
    /// SETxxx routines change only the mode bits, keeping display, interrupt enable and sprite size; the MSX1's INIxxx routines also
    /// turn the display on, the MSX2's INIxxx set R1 = 60h | mode | sprite size. Jyan Friend turns the VDP interrupt off, calls
    /// SETGRP and INIGRP, and sets up its work area before it turns the interrupt on: with the interrupt turned on by SETGRP its
    /// frame handler ran on an unset work area, nested every frame and left the screen black.</summary>
    static void ScreenModeR1()
    {
        var r = new byte[0x4000];
        r[0] = (byte)'A'; r[1] = (byte)'B'; r[2] = 0x10; r[3] = 0x40;
        var c = new List<byte>();
        void B(params int[] b) { foreach (int x in b) c.Add((byte)x); }
        // WRTVDP R1 = v, DI, CALL routine, DI, then the VDP's R1 as RG1SAV (F3E0h) holds it stored at an address
        void Call(int v, int routine, int at) => B(0x06, v, 0x0E, 0x01, 0xCD, 0x47, 0x00, 0xF3, 0xCD, routine, 0x00, 0xF3, 0x3A, 0xE0, 0xF3, 0x32, at & 255, at >> 8);
        B(0xF3, 0x31, 0x00, 0xF0);
        Call(0x82, 0x7E, 0xE000); // SETGRP
        Call(0xE3, 0x78, 0xE001); // SETTXT
        Call(0x82, 0x81, 0xE002); // SETMLT
        Call(0x82, 0x72, 0xE003); // INIGRP
        Call(0x80, 0x6C, 0xE004); // INITXT
        B(0x18, 0xFE);
        c.CopyTo(r, 0x10);
        foreach (var model in new[] { MsxModel.Msx1, MsxModel.Msx2 })
        {
            var m = Machine(model, r, "r1.rom");
            Frames(m, 300);
            string got = string.Join(" ", Enumerable.Range(0, 5).Select(i => m.Peek((ushort)(0xE000 + i)).ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
            string want = model == MsxModel.Msx1 ? "82 F3 8A C2 D0" : "82 F3 8A 62 70";
            Check(got == want, $"{N(model)}: SETGRP / SETTXT / SETMLT keep R1's other bits, INIGRP / INITXT as the original ({got}, want {want})");
        }
    }

    /// <summary>The registers the BIOS's VRAM routines return, as the original MSX BIOS returns them (seen by running it, not by
    /// reading it): LDIRVM leaves HL = the VRAM address, DE past the source, BC and A 0 (Moai no Hibou steps HL by 800h to fill
    /// the next third of its tables); LDIRMV DE past the destination; FILVRM BC 0; SETWRT A the address's high bits | 40h.</summary>
    static void VramRoutineRegisters()
    {
        var r = new byte[0x4000];
        r[0] = (byte)'A'; r[1] = (byte)'B'; r[2] = 0x10; r[3] = 0x40;
        var c = new List<byte>();
        void B(params int[] b) { foreach (int x in b) c.Add((byte)x); }
        // stores HL, DE, BC, AF (L H E D C B F A) at an address
        void Store(int at) { B(0x22, at & 255, at >> 8, 0xED, 0x53, (at + 2) & 255, (at + 2) >> 8, 0xED, 0x43, (at + 4) & 255, (at + 4) >> 8, 0xF5, 0xE1, 0x22, (at + 6) & 255, (at + 6) >> 8); }
        B(0xF3, 0x31, 0x00, 0xF0);                                                        // DI / LD SP,F000h
        B(0x21, 0x00, 0xC0, 0x11, 0x34, 0x12, 0x01, 0x10, 0x00, 0x3E, 0x55, 0xCD, 0x5C, 0x00); Store(0xE000); // LDIRVM C000h -> 1234h, 16
        B(0x21, 0x34, 0x12, 0x11, 0x00, 0xC1, 0x01, 0x10, 0x00, 0x3E, 0x55, 0xCD, 0x59, 0x00); Store(0xE008); // LDIRMV 1234h -> C100h, 16
        B(0x21, 0x00, 0x13, 0x11, 0x77, 0x66, 0x01, 0x10, 0x00, 0x3E, 0xAA, 0xCD, 0x56, 0x00); Store(0xE010); // FILVRM 1300h, 16 x AAh
        B(0x21, 0x00, 0x13, 0xCD, 0x53, 0x00); Store(0xE018);                                                 // SETWRT 1300h
        B(0x21, 0x00, 0x13, 0xCD, 0x50, 0x00); Store(0xE020);                                                 // SETRD 1300h
        B(0x18, 0xFE);
        c.CopyTo(r, 0x10);
        foreach (var model in new[] { MsxModel.Msx1, MsxModel.Msx2 })
        {
            var m = Machine(model, r, "regs.rom");
            Frames(m, 120);
            int W(int a) => m.Peek((ushort)a) | m.Peek((ushort)(a + 1)) << 8;
            Check(W(0xE000) == 0x1234 && W(0xE002) == 0xC010 && W(0xE004) == 0 && m.Peek(0xE007) == 0,
                $"{N(model)}: LDIRVM returns HL = the VRAM address, DE past the source, BC and A 0 (HL {W(0xE000):X4} DE {W(0xE002):X4} BC {W(0xE004):X4} A {m.Peek(0xE007):X2})");
            Check(W(0xE008) == 0x1234 && W(0xE00A) == 0xC110 && W(0xE00C) == 0 && m.Peek(0xE00F) == 0,
                $"{N(model)}: LDIRMV returns DE past the destination, BC and A 0 (HL {W(0xE008):X4} DE {W(0xE00A):X4} BC {W(0xE00C):X4})");
            Check(W(0xE010) == 0x1300 && W(0xE014) == 0 && m.Peek(0xE017) == 0xAA, $"{N(model)}: FILVRM returns BC 0, A and HL kept");
            Check(m.Peek(0xE01F) == 0x53, $"{N(model)}: SETWRT returns A = the address's high bits | 40h ({m.Peek(0xE01F):X2})");
            Check(m.Peek(0xE027) == 0x13, $"{N(model)}: SETRD returns A = the address's high bits ({m.Peek(0xE027):X2})");
            Check(m.Peek(0xE006) == 0x44 && m.Peek(0xE00E) == 0x44,
                $"{N(model)}: LDIRVM and LDIRMV leave F = 44h (Z and P/V) ({m.Peek(0xE006):X2} {m.Peek(0xE00E):X2}; FILVRM: VramRoutineFlags)");
            Check(m.Vdp.Vram[0x1300] == 0xAA && m.Peek(0xC100) == m.Peek(0xC000), $"{N(model)}: the copies and the fill reached their places");
        }
    }

    /// <summary>The flags after the VRAM block routines, with the flags they start from set to 00h and to FFh (POP AF): LDIRVM and
    /// LDIRMV leave 44h on both models; FILVRM leaves 43h on the MSX2 and the starting flags on the MSX1 (the original BIOS, black
    /// box). Starting from one value alone hid the FILVRM case, since LDIRMV had just left 44h.</summary>
    static void VramRoutineFlags()
    {
        var r = new byte[0x4000];
        r[0] = (byte)'A'; r[1] = (byte)'B'; r[2] = 0x10; r[3] = 0x40;
        var c = new List<byte>();
        void B(params int[] b) { foreach (int x in b) c.Add((byte)x); }
        // stores HL, DE, BC, AF (L H E D C B F A) at an address
        void Store(int at) { B(0x22, at & 255, at >> 8, 0xED, 0x53, (at + 2) & 255, (at + 2) >> 8, 0xED, 0x43, (at + 4) & 255, (at + 4) >> 8, 0xF5, 0xE1, 0x22, (at + 6) & 255, (at + 6) >> 8); }
        void SetF(int f) => B(0x21, f, 0x00, 0xE5, 0xF1); // LD HL,f / PUSH HL / POP AF: F = f
        B(0xF3, 0x31, 0x00, 0xF0);                  // DI / LD SP,F000h
        int at = 0xE100;
        foreach (int f in new[] { 0x00, 0xFF })
        {
            SetF(f); B(0x21, 0x00, 0xC0, 0x11, 0x34, 0x12, 0x01, 0x10, 0x00, 0x3E, 0x55, 0xCD, 0x5C, 0x00); Store(at); at += 8;
            SetF(f); B(0x21, 0x34, 0x12, 0x11, 0x00, 0xC1, 0x01, 0x10, 0x00, 0x3E, 0x55, 0xCD, 0x59, 0x00); Store(at); at += 8;
            SetF(f); B(0x21, 0x00, 0x13, 0x11, 0x77, 0x66, 0x01, 0x10, 0x00, 0x3E, 0xAA, 0xCD, 0x56, 0x00); Store(at); at += 8;
        }
        B(0x18, 0xFE);
        c.CopyTo(r, 0x10);
        foreach (var model in new[] { MsxModel.Msx1, MsxModel.Msx2 })
        {
            var m = Machine(model, r, "flags.rom");
            Frames(m, 120);
            // six results: LDIRVM, LDIRMV, FILVRM from 00h, then from FFh; each stored at E100h + 8 n, F at +6
            int F(int n) => m.Peek((ushort)(0xE100 + 8 * n + 6));
            bool msx2 = model == MsxModel.Msx2;
            Check(F(0) == 0x44 && F(1) == 0x44 && F(3) == 0x44 && F(4) == 0x44,
                $"{N(model)}: LDIRVM and LDIRMV leave F = 44h whatever F was ({F(0):X2} {F(1):X2} {F(3):X2} {F(4):X2})");
            Check(F(2) == (msx2 ? 0x43 : 0x00) && F(5) == (msx2 ? 0x43 : 0xFF),
                $"{N(model)}: FILVRM leaves F = {(msx2 ? "43h" : "as it was")} ({F(2):X2} from 00h, {F(5):X2} from FFh)");
        }
    }

    /// <summary>A Japanese machine's BIOS has the Japanese character set: kana where the international set has accented letters and
    /// blocks, the yen sign at 5Ch; the international machines keep theirs. Animal Land's menu prints its Japanese through it.</summary>
    static void JapaneseFont()
    {
        byte[] jp = MsxFont.Japanese, intl = MsxFont.Rom;
        bool Drawn(int c) => jp.AsSpan(c * 8, 8).IndexOfAnyExcept((byte)0) >= 0;
        bool Same(int c) => jp.AsSpan(c * 8, 8).SequenceEqual(intl.AsSpan(c * 8, 8));
        int missing = Enumerable.Range(0x86, 0x9F - 0x86 + 1).Concat(Enumerable.Range(0xA1, 0xDF - 0xA1 + 1)).Concat(Enumerable.Range(0xE0, 0xFD - 0xE0 + 1))
            .Count(c => c != 0x90 && !Drawn(c));
        Check(missing == 0 && !Same(0xB1) && !Same(0x5C) && Same('A') && Same('a') && Drawn(0x01),
            $"font: the Japanese set has every kana drawn ({missing} blank), differs at B1h and 5Ch and keeps ASCII letters");
        foreach (var (region, want) in new[] { (MsxRegion.Japan, jp), (MsxRegion.Europe, intl) })
        {
            var m = new Msx(MsxModel.Msx1, region, false) { SampleRate = 44100 };
            m.Load("test.rom", TestCartridge());
            Frames(m, 120);
            var vram = m.Vdp.Vram;
            bool found = false;
            foreach (int pattern in new[] { 0x0000, 0x0800 })
                found |= vram.AsSpan(pattern + 0xB1 * 8, 8).SequenceEqual(want.AsSpan(0xB1 * 8, 8)) && vram.AsSpan(pattern + 0x5C * 8, 8).SequenceEqual(want.AsSpan(0x5C * 8, 8));
            Check(found, $"font: a {region} MSX's screen uses its own character set (B1h and 5Ch in the pattern table)");
        }
    }

    internal static Msx Machine(MsxModel model, byte[]? rom = null, string name = "test.rom")
    {
        var m = new Msx(model, MsxRegion.Europe, false) { SampleRate = 44100 };
        m.Load(name, rom ?? TestCartridge());
        return m;
    }

    static void Frames(Msx m, int n, Func<int, InputFrame>? input = null)
    {
        var buf = new float[8192];
        for (int i = 0; i < n; i++)
        {
            m.ApplyInput(input?.Invoke(i) ?? default);
            m.RunFrame();
            while (m.ReadSamples(buf) > 0) { }
        }
    }

    /// <summary>The text of the SCREEN 1 name table's first row.</summary>
    static string Row(Msx m, int row, int width = 32)
    {
        int name = m.Model == MsxModel.Msx2 ? 0x1800 : 0x1800;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < width; i++) { byte b = m.Vdp.Vram[name + row * 32 + i]; sb.Append(b is >= 32 and < 127 ? (char)b : '.'); }
        return sb.ToString().TrimEnd();
    }

    static string N(MsxModel m) => m == MsxModel.Msx2 ? "MSX2" : "MSX";

    static void Boot(MsxModel model, string? shots)
    {
        var m = Machine(model);
        Frames(m, 60);
        Check(Row(m, 0).Trim() == "HELLO MSX", $"{N(model)}: the cartridge boots and prints through CHPUT (\"{Row(m, 0)}\")");
        var f = m.FrameBuffer;
        bool varied = false;
        for (int i = 1; i < m.FrameWidth * m.FrameHeight; i++) if (f[i] != f[0]) { varied = true; break; }
        Check(varied, $"{N(model)}: the picture shows the text ({m.FrameWidth}x{m.FrameHeight})");
        Check(m.FrameRate is > 59 and < 61, $"{N(model)}: 60 Hz ({m.FrameRate:F2})");
        if (shots != null)
        {
            Directory.CreateDirectory(shots);
            CompatTest.Png.Save(m.FrameBuffer, Path.Combine(shots, $"msxtest-{N(model).ToLowerInvariant()}.png"), m.FrameWidth, m.FrameHeight);
        }
    }

    static InputFrame Keys(params int[] bits)
    {
        var f = new InputFrame();
        foreach (int b in bits) f[MsxKeyboard.Offset + b / 8] |= (byte)(1 << (b % 8));
        return f;
    }

    static void Typing(MsxModel model)
    {
        var m = Machine(model);
        Frames(m, 30);
        // A (row 2 bit 6), then B, each held 3 frames with a gap
        int a = 2 * 8 + 6, b = 2 * 8 + 7;
        Frames(m, 12, i => i < 3 ? Keys(a) : i is >= 6 and < 9 ? Keys(b) : default);
        Check(Row(m, 1).StartsWith("ab", StringComparison.Ordinal) || Row(m, 0).Contains("ab", StringComparison.Ordinal),
            $"{N(model)}: typed keys reach CHGET (\"{Row(m, 0)}|{Row(m, 1)}\")");
        // SHIFT + A
        Frames(m, 6, i => i < 3 ? Keys(MsxKeyboard.Shift, a) : default);
        string all = Row(m, 0) + Row(m, 1);
        Check(all.Contains("abA", StringComparison.Ordinal), $"{N(model)}: SHIFT gives capitals (\"{all}\")");
        // the joystick (pad 1 right + trigger A) through GTSTCK(0) (the cursor keys) and GTTRIG(0) (space)
        var pad = new InputFrame();
        pad[0] = 0x80 | 0x04; // right, Select = space
        Frames(m, 3, _ => pad);
        Check(m.Peek(0xC000) == 3, $"{N(model)}: GTSTCK reads pad 1's right as direction 3 ({m.Peek(0xC000)})");
        Check(m.Peek(0xC001) == 0xFF, $"{N(model)}: GTTRIG(0) reads the space bar ({m.Peek(0xC001):X2})");
    }

    /// <summary>A refused state that names the other firmware leaves the firmware in use alone (the switch is made only after the
    /// load has gone through): the machine on its originals stays on them, and a good state from the built-in firmware switches.</summary>
    static void BiosRefusals(MsxModel model)
    {
        var fromBuiltIn = Machine(model);
        Frames(fromBuiltIn, 20);
        byte[] good = fromBuiltIn.SaveState();
        var on = new Msx(model, MsxRegion.Europe, false) { SampleRate = 44100, FirmwareChoice = MsxFirmwareChoice.Original };
        on.SetOriginals(new MsxRoms(Enumerable.Repeat((byte)0xEA, 0x8000).ToArray(), null, null)); // a stand-in: never the real ROM
        on.Load("test.rom", TestCartridge());
        Frames(on, 20);
        uint? want = on.BiosId;
        string got;
        try { on.LoadState(good[..^16]); got = "loaded"; } // cut short in its body: refused after the switch would have been made
        catch (InvalidDataException) { got = "refused"; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        Check(got == "refused" && on.BiosId == want && want != BiosIds.BuiltIn,
            $"{N(model)}: a refused state naming the built-in firmware leaves the originals in use ({got}, BiosId {on.BiosId:X8} before {want:X8})");
        try { on.LoadState(good); Check(on.BiosId == BiosIds.BuiltIn, $"{N(model)}: a good state from the built-in firmware loads and switches to it"); }
        catch (Exception e) { Check(false, $"{N(model)}: a good state from the built-in firmware loads ({e.GetType().Name}: {e.Message})"); }
    }

    /// <summary>A state whose Brotli body inflates to 64 MB is refused with a bounded allocation (the body is read up to the cap).</summary>
    static void BrotliBomb(MsxModel model)
    {
        var m = Machine(model);
        byte[] file = m.SaveState();
        using var bomb = new MemoryStream();
        bomb.Write(file, 0, 24);
        using (var z = new System.IO.Compression.BrotliStream(bomb, System.IO.Compression.CompressionLevel.Fastest, true))
        {
            var zeros = new byte[1 << 20];
            for (int i = 0; i < 64; i++) z.Write(zeros);
        }
        byte[] evil = bomb.ToArray();
        long before = GC.GetAllocatedBytesForCurrentThread();
        string got;
        try { m.LoadState(evil); got = "loaded"; }
        catch (InvalidDataException) { got = "refused"; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(got == "refused" && allocated < 64L << 20, $"{N(model)}: a 64 MB Brotli bomb in a {evil.Length >> 10} KB state is refused ({got}, {allocated >> 20} MB allocated)");
    }

    static void States(MsxModel model)
    {
        var m = Machine(model);
        Frames(m, 40);
        var s = m.SaveState();
        Frames(m, 30, i => i % 10 < 3 ? Keys(2 * 8 + 6) : default);
        uint h1 = m.StateHash();
        var f1 = (uint[])m.FrameBuffer.Clone();
        m.LoadState(s);
        Frames(m, 30, i => i % 10 < 3 ? Keys(2 * 8 + 6) : default);
        Check(m.StateHash() == h1 && f1.AsSpan().SequenceEqual(m.FrameBuffer), $"{N(model)}: a save state replays identically");
        var m2 = Machine(model);
        Frames(m2, 40);
        Frames(m2, 30, i => i % 10 < 3 ? Keys(2 * 8 + 6) : default);
        Check(m2.StateHash() == h1, $"{N(model)}: two runs are identical (determinism)");
        bool threw = false;
        try { m.LoadState([1, 2, 3]); } catch (InvalidDataException) { threw = true; }
        Check(threw, $"{N(model)}: a damaged state is refused");
    }
}

static partial class MsxTest
{
    /// <summary>Opens a file the way the apps do: the machine by its name or folder (MSX2 folder: an MSX2), the region by the
    /// No-Intro name, zips looked into.</summary>
    internal static Msx Boot(string path, MsxMapper? mapper = null)
    {
        var sys = RomFiles.Detect(path);
        var content = MsxContent.Open(File.ReadAllBytes(path), path);
        var (region, pal) = MsxContent.RegionOf(Path.GetFileName(path));
        var m = new Msx(sys == ConsoleSystem.Msx2 ? MsxModel.Msx2 : MsxModel.Msx1, region, pal) { SampleRate = 44100 };
        if (mapper is { } board) m.Load(content.FileName, content.Data, content.Media, board);
        else content.LoadInto(m);
        return m;
    }

    /// <summary>The text of row <paramref name="row"/> of a text screen (SCREEN 0's name table at 0).</summary>
    internal static string ScreenLine(Msx m, int row)
    {
        var sb = new System.Text.StringBuilder();
        int w = m.Peek(MsxBios.Linlen) > 40 ? 80 : 40;
        for (int i = 0; i < w; i++) { byte b = m.Vdp.Vram[row * w + i]; sb.Append(b is >= 32 and < 127 ? (char)b : ' '); }
        return sb.ToString().Trim();
    }

    /// <summary>BeamRacer's own start screen is showing (SCREEN 0 with its title on the first line).</summary>
    internal static bool OnStartScreen(Msx m) =>
        m.Peek(MsxBios.Scrmod) == 0 && ScreenLine(m, 0).StartsWith("BeamRacer MSX", StringComparison.Ordinal);
}

static partial class MsxTest
{
    /// <summary>msxshot &lt;file&gt; &lt;out.png&gt; [--frames N] [--press] [--mapper board] [--trace] [--watch hhhh]: runs a game and saves the
    /// picture; prints the slot of each page, the PC and the screen mode. --press gives it the compat sweep's input
    /// (CompatTest.MsxScript); --mapper forces a cartridge board (an <see cref="MsxMapper"/> name); --trace prints the BIOS entries
    /// called, the bank and slot changes and the last addresses run (MsxTest.Trace.cs); --watch adds the PCs of the first writes to
    /// an address.</summary>
    public static int ShotCmd(string[] a)
    {
        if (a.Length < 3) { Console.WriteLine("msxshot <file> <out.png> [--frames N] [--press] [--mapper board] [--trace] [--watch hhhh]"); return 2; }
        int frames = 600;
        bool press = false;
        MsxMapper? board = null;
        Trace? trace = null;
        for (int i = 3; i < a.Length; i++)
        {
            if (a[i] == "--frames") frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--press") press = true;
            else if (a[i] == "--mapper") board = Enum.Parse<MsxMapper>(a[++i], true);
            else if (a[i] == "--trace") trace ??= new Trace();
            else if (a[i] == "--watch") (trace ??= new Trace()).Watch = Convert.ToInt32(a[++i], 16);
        }
        var m = Boot(a[1], board);
        trace?.Attach(m);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Frames(m, frames, f =>
        {
            return press ? CompatTest.MsxScript(m, f) : new InputFrame();
        });
        double ms = sw.Elapsed.TotalMilliseconds / frames;
        CompatTest.Png.Save(m.FrameBuffer, a[2], m.FrameWidth, m.FrameHeight);
        Console.WriteLine($"{m.System} {m.RegionName} mapper {(m.Cart?.Mapper.ToString() ?? "-")} PC={m.Cpu.PC:X4} slots {m.SlotOfPage(0):X}/{m.SlotOfPage(1):X}/{m.SlotOfPage(2):X}/{m.SlotOfPage(3):X} SCRMOD {m.Peek(MsxBios.Scrmod)} {m.FrameWidth}x{m.FrameHeight} {ms:F2} ms/frame");
        Console.WriteLine("vdp: " + string.Join(" ", Enumerable.Range(0, 8).Select(r => m.Vdp.Register(r).ToString("X2", System.Globalization.CultureInfo.InvariantCulture)))
            + $" iff={m.Cpu.Iff1} im={m.Cpu.IM} halt={m.Cpu.Halted} sp={m.Cpu.SP:X4} hooks FD9A={m.Peek(0xFD9A):X2} FD9F={m.Peek(0xFD9F):X2}");
        Console.WriteLine("screen: " + ScreenLine(m, 0) + " | " + ScreenLine(m, 2) + " | " + ScreenLine(m, 3));
        trace?.Print();
        return 0;
    }
}
