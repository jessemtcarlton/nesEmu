using System.Reflection;
using System.Text;
using SnesCore;

// snestest --part joypad: where the auto-joypad read starts and ends, measured by a program with the H/V counter latch.
// snestest --roms <dir>: (opt-in) games that depend on that timing or on the sound ports' (SnesTest.Ports.cs), from the user's
// Super NES folder.
static partial class SnesTest
{
    /// <summary>
    /// A program that, for 64 frames, waits for the vblank, then for the auto-joypad busy flag ($4212 bit 0) to rise and to fall,
    /// latching the H/V counters ($2137) at each edge and storing them at $0200-$07FF (H low, H high, V for the start; the same for
    /// the end). Each poll of the flag is a 66-clock loop, so a latched H is 10-28 dots after the edge.
    /// </summary>
    static readonly byte[] JoypadEdgeProgram =
    [
        0x78, 0x18, 0xFB,                   // SEI; CLC; XCE (native, 8-bit A and X)
        0xA9, 0x01, 0x8D, 0x00, 0x42,       // NMITIMEN: auto-joypad read on, no NMI
        0xA2, 0x00,                         // LDX #0
        0x2C, 0x12, 0x42, 0x30, 0xFB,       // frame: BIT $4212; BMI: wait for the end of the vblank
        0x2C, 0x12, 0x42, 0x10, 0xFB,       // BIT $4212; BPL: wait for the next vblank
        0xAD, 0x12, 0x42, 0x4A, 0x90, 0xFA, // LDA $4212; LSR; BCC: wait for the read to start
        0xAD, 0x37, 0x21, 0xAD, 0x3F, 0x21, // latch the counters; reset the low/high toggles
        0xAD, 0x3C, 0x21, 0x9D, 0x00, 0x02, // H low  -> $0200,X
        0xAD, 0x3C, 0x21, 0x9D, 0x00, 0x03, // H high -> $0300,X
        0xAD, 0x3D, 0x21, 0x9D, 0x00, 0x04, // V low  -> $0400,X
        0xAD, 0x12, 0x42, 0x4A, 0xB0, 0xFA, // LDA $4212; LSR; BCS: wait for the read to end
        0xAD, 0x37, 0x21, 0xAD, 0x3F, 0x21,
        0xAD, 0x3C, 0x21, 0x9D, 0x00, 0x05, // H low  -> $0500,X
        0xAD, 0x3C, 0x21, 0x9D, 0x00, 0x06, // H high -> $0600,X
        0xAD, 0x3D, 0x21, 0x9D, 0x00, 0x07, // V low  -> $0700,X
        0xE8, 0xE0, 0x40, 0xD0, 0xB5,       // INX; CPX #64; BNE frame
        0x80, 0xFE,                         // BRA *
    ];

    /// <summary>Each vblank: waits for the auto-joypad read to start and end, then stores $4219 (B, Y, Select, Start, the pad) in
    /// work RAM $10.</summary>
    internal static readonly byte[] PadEchoProgram =
    [
        0x78, 0xA9, 0x01, 0x8D, 0x00, 0x42, // SEI; LDA #1; STA $4200 (auto-joypad read on)
        0xAD, 0x12, 0x42, 0x10, 0xFB,       // vblank: LDA $4212; BPL vblank
        0xAD, 0x12, 0x42, 0x4A, 0x90, 0xFA, // the read starts: LDA $4212; LSR; BCC
        0xAD, 0x12, 0x42, 0x4A, 0xB0, 0xFA, // and ends: LDA $4212; LSR; BCS
        0xAD, 0x19, 0x42, 0x85, 0x10,       // LDA $4219; STA $10
        0xAD, 0x12, 0x42, 0x30, 0xFB,       // the vblank's end: LDA $4212; BMI
        0x80, 0xE3,                         // BRA vblank
    ];

    /// <summary>A button the host sets for a frame reaches the game in that frame (as in Mesen 2 and Mesen-S; the frame ends at
    /// the vblank's start, before the auto-joypad read): the pad set before frame B is in $10 after frame B. While a movie of an
    /// earlier build plays, the read takes the pad of the frame before, as those builds did.</summary>
    static void InputLagChecks(Action<bool, string, string> check)
    {
        int PadAfter(bool olderMovie)
        {
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(TimingRom(PadEchoProgram));
            if (olderMovie) s.PlayMovieOptions(null);
            for (int f = 0; f < 30; f++) s.RunFrame();
            s.SetButtons(0, 0x0001); // B
            s.RunFrame();
            int v = s.PeekBus(0x7E0010);
            s.EndMovieOptions();
            return v;
        }
        int now = PadAfter(false), older = PadAfter(true);
        check((now & 0x80) != 0, "a button set for a frame reaches the game's auto-joypad read in that frame", $"$4219 {now:X2}");
        check((older & 0x80) == 0, "while a movie of an earlier build plays, it reaches the game a frame later (as those builds did)", $"$4219 {older:X2}");
    }

    /// <summary>A 32 KiB slow LoROM with <paramref name="program"/> at $8000 (the reset vector).</summary>
    internal static byte[] TimingRom(byte[] program)
    {
        var rom = new byte[0x8000];
        program.CopyTo(rom, 0);
        Encoding.ASCII.GetBytes("JOYPAD TIMING TEST   ").CopyTo(rom, 0x7FC0);
        rom[0x7FD5] = 0x20; // LoROM, slow
        rom[0x7FD7] = 0x05; // 32 KiB
        rom[0x7FD9] = 0x01; // NTSC
        rom[0x7FFC] = 0x00; rom[0x7FFD] = 0x80;
        return rom;
    }

    /// <summary>
    /// The auto-joypad read's window (fullsnes "SNES Controllers I/O Ports - Automatic Reading"): it begins between H=32.5 and
    /// H=95.5 of the first vblank line, at H=74.5 on the first frame and then on a 256-clock grid from there, and lasts 4224 master
    /// clocks. Every line starts on a multiple of 4 clocks and the first read 298 clocks into its line, so each start is 2 mod 4
    /// clocks into its line; the one grid point in clocks 130-385 of the line is then in 130-382, H=32.5-95.5 exactly
    /// (<see cref="JoypadStartOffsets"/> prints them over NTSC and PAL frames). Aero the Acro-Bat's NMI handler waits for the read's end; with the read starting at H=130 (as it did), every frame
    /// lost 134-390 clocks and the game stayed on the Iguana logo.
    /// </summary>
    static int RunJoypadTiming()
    {
        int failed = 0;
        void Check(bool ok, string what, string detail)
        {
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? " (" + detail + ")" : "")}");
            if (!ok) failed++;
        }
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(TimingRom(JoypadEdgeProgram));
        for (int f = 0; f < 70; f++) s.RunFrame();
        const int Frames = 64;
        var startH = new int[Frames];
        var startV = new int[Frames];
        var endH = new int[Frames];
        var endV = new int[Frames];
        for (int k = 0; k < Frames; k++)
        {
            startH[k] = s.PeekBus(0x0200 + k) | (s.PeekBus(0x0300 + k) & 1) << 8;
            startV[k] = s.PeekBus(0x0400 + k);
            endH[k] = s.PeekBus(0x0500 + k) | (s.PeekBus(0x0600 + k) & 1) << 8;
            endV[k] = s.PeekBus(0x0700 + k);
        }
        Check(s.PeekBus(0x0400 + Frames - 1) != 0, "the edge program measured all 64 frames", $"last V {s.PeekBus(0x0400 + Frames - 1)}");
        // a latched H is 10-28 dots after the edge (the poll loop and the latch read)
        Check(startV[0] == 225 && startH[0] is >= 75 and < 105, "the first read starts at H=74.5 of line 225 (latched 10-28 dots later)",
            $"V {startV[0]} H {startH[0]}");
        bool inWindow = true;
        string bad = $"H {startH.Min()}-{startH.Max()}";
        for (int k = 0; k < Frames && inWindow; k++)
            if (startV[k] != 225 || startH[k] is < 43 or > 123) { inWindow = false; bad = $"frame {k}: V {startV[k]} H {startH[k]}"; }
        Check(inWindow, "every read starts in line 225 between H=32.5 and H=95.5 (latched 10-28 dots later: H=43-123)", bad);
        // the 256-clock grid against a 357368-clock frame moves the start 2 dots a frame through the 64-dot window; a start at a
        // fixed place would vary only by the poll loop's 17 dots
        int spread = startH.Max() - startH.Min();
        Check(spread >= 40, "the start moves through the window from frame to frame (on a 256-clock grid)", $"spread {spread} dots{(spread >= 40 ? "" : ": " + string.Join(' ', startH))}");
        bool lasts = true;
        bad = $"end H {endH.Min()}-{endH.Max()}";
        for (int k = 0; k < Frames && lasts; k++)
        {
            int dots = (endV[k] - startV[k]) * 341 + endH[k] - startH[k];
            // the start's window plus 4224 clocks (3 lines and 33 dots): line 228, H=65.5-128.5, latched 10-28 dots later
            if (endV[k] != 228 || endH[k] is < 76 or > 156 || dots is < 1056 - 24 or > 1056 + 24)
            {
                lasts = false;
                bad = $"frame {k}: start {startV[k]}/{startH[k]} end {endV[k]}/{endH[k]} = {dots} dots";
            }
        }
        Check(lasts, "the read lasts 4224 clocks (1056 dots) and ends in line 228 between H=65.5 and H=128.5", bad);
        foreach (bool pal in new[] { false, true })
        {
            var (offsets, frames) = JoypadStartOffsets(pal, 2000);
            bool grid = offsets.Count > 0 && offsets.All(o => o % 4 == 2 && o is >= 130 and <= 382);
            // NTSC frames are 248 or 244 clocks past a multiple of 256 and reach all 64 places; PAL frames 96, so 8 of them
            Check(grid && frames == 2000 && offsets.Count == (pal ? 8 : 64),
                $"{(pal ? "PAL" : "NTSC")}: over {frames} frames every start is 2 mod 4 clocks into line 225, at {offsets.Count} places from {offsets.Min / 4.0:F1} to {offsets.Max / 4.0:F1} dots (fullsnes: H=32.5-95.5)",
                grid ? "" : string.Join(' ', offsets.Where(o => o % 4 != 2 || o is < 130 or > 382)));
        }
        InputLagChecks(Check);
        return failed;
    }

    /// <summary>The start of each auto-joypad read, in clocks after the start of its line, over <paramref name="frames"/> frames of
    /// the edge program (taken from the console's fields as each read is set up, at the start of line 225).</summary>
    static (SortedSet<long> Offsets, int Frames) JoypadStartOffsets(bool pal, int frames)
    {
        const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Instance;
        var start = typeof(Snes).GetField("_autoJoyStart", Any)!;
        var clock = typeof(Snes).GetField("_clock", Any)!;
        var h = typeof(Snes).GetField("_h", Any)!;
        var v = typeof(Snes).GetField("_v", Any)!;
        var s = new Snes { RegionOverride = pal };
        s.Apu.DiscardOutput = true;
        s.Load(TimingRom(JoypadEdgeProgram));
        var offsets = new SortedSet<long>();
        long last = -1;
        int seen = 0;
        s.StepHook = () =>
        {
            long at = (long)start.GetValue(s)!;
            if (at == last || at == 0) return;
            last = at;
            long lineStart = (long)clock.GetValue(s)! - (int)h.GetValue(s)!;
            if ((int)v.GetValue(s)! != 225) return;
            offsets.Add(at - lineStart);
            seen++;
        };
        for (int f = 0; f < frames + 2; f++) s.RunFrame();
        s.StepHook = null;
        return (offsets, Math.Min(seen, frames));
    }

    /// <summary>
    /// Opt-in game checks (snestest --roms &lt;the Super NES folder&gt;): games whose progress depends on timing found wrong before.
    /// Only the pictures' hashes are compared with each other; no game data is printed or kept.
    /// </summary>
    static int RunGameChecks(string dir)
    {
        int failed = 0;
        // Aero the Acro-Bat counts down the Iguana logo with a counter that its NMI handler and its main loop both decrement; a
        // decompression between them must end before the right NMI, or the main loop never sees zero (the logo stayed for good).
        // Aero the Acro-Bat 2 shares the engine.
        foreach (string name in new[] { "Aero the Acro-Bat (USA).zip", "Aero the Acro-Bat 2 (USA).zip" })
        {
            string path = Path.Combine(dir, name);
            if (!File.Exists(path)) { Console.WriteLine($"  FAIL  missing {path}"); failed++; continue; }
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(LoadRomFile(path));
            var seen = new HashSet<uint>();
            uint atLogo = 0;
            for (int f = 1; f <= 3000; f++)
            {
                // Start every two seconds from frame 1800 (on the title), A a second later
                int ph = f % 120;
                s.SetButtons(0, (ushort)(f >= 1800 && ph < 6 ? 0x0008 : f >= 1800 && ph is >= 60 and < 66 ? 0x0100 : 0));
                s.RunFrame();
                if (f == 1500) atLogo = FrameHash(s);
                if (f > 1500 && f % 30 == 0) seen.Add(FrameHash(s));
            }
            seen.Remove(atLogo);
            bool ok = seen.Count >= 4;
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {Path.GetFileNameWithoutExtension(name)} goes on after frame 1500 ({seen.Count} other pictures by frame 3000)");
            if (!ok) failed++;
        }
        // Parlor! Mini 6 and Sankyo Fever! Fever! stream sound data in a race the SPC700 must win (SnesTest.Ports.cs); a lost
        // race sends the sound program into its data, and the console then waits for it for good. The baseline's input script
        // (SnesAddOnTest.Script) plays both into it with the port writes seen early. Dream Basketball - Dunk & Hoop uploads
        // with a loop that must see the console's next index within about 20 SPC700 cycles (SnesTest.Ports.cs, the other way),
        // and Mega Man Soccer loses its NMI if one enabled during the vblank is taken straight away (SnesTest.Nmi.cs). The Lost
        // Vikings 1 and 2 hold port 0 at 00 for about ten SPC700 cycles and need it seen in that window (a write in the cycle of a
        // read comes after it; no read run ahead of the CPU). The script brings each to the place where it waited for good.
        foreach (string name in new[]
        {
            "Parlor! Mini 6 - Pachinko Jikki Simulation Game (Japan).zip", "Sankyo Fever! Fever! (Japan).zip",
            "Dream Basketball - Dunk & Hoop (Japan).zip", "Mega Man Soccer (USA).zip",
            "Lost Vikings, The (USA).zip", "Lost Vikings 2 (USA).zip",
        })
        {
            string path = Path.Combine(dir, name);
            if (!File.Exists(path)) { Console.WriteLine($"  FAIL  missing {path}"); failed++; continue; }
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(LoadRomFile(path));
            var seen = new HashSet<uint>();
            for (int f = 1; f <= 3000; f++)
            {
                s.SetButtons(0, SnesAddOnTest.Script(f - 1));
                s.RunFrame();
                if (f > 2200 && f % 30 == 0) seen.Add(FrameHash(s));
            }
            bool ok = seen.Count >= 4;
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {Path.GetFileNameWithoutExtension(name)} still runs after frame 2200 ({seen.Count} pictures by frame 3000, sound program at ${s.Apu.Smp.PC:X4})");
            if (!ok) failed++;
        }
        failed += RunRoboCopCheck(dir);
        failed += RunSweepFixChecks(dir);
        return failed;
    }

    /// <summary>
    /// Games the whole-set sweep found black or crashed, each held up by one cause (docs/cleanroom/SNESCORE.md): Young Merlin and
    /// Champions World Class Soccer call the boot program at $FFC9 (SnesTest.Boards.cs); Derby Stallion 96 and Sound Novel
    /// Tsukuru are SpecialLoROM boards (SnesTest.Boards.cs); Popful Mail and Zool need an NMI raised during a DMA taken after the
    /// next instruction (SnesTest.Nmi.cs); Marko's Magic Football needs an IRQ waiting at a CLI taken after the next instruction
    /// (SnesTest.Irq.cs); Kishin Douji Zenki - Tenchi Meidou and Rendering Ranger R2 need an SPC700 read to take the port before
    /// a port clear in its cycle acts (SnesTest.Ports.cs). With the sweep's input each must show at least 4 different pictures of 4 or more colours from frame 900
    /// to 2400, sampled every 30 frames, and its CPU must not be stopped.
    /// </summary>
    static int RunSweepFixChecks(string dir)
    {
        int failed = 0;
        foreach (string name in new[]
        {
            "Young Merlin (USA).zip", "Champions - World Class Soccer (USA) (En,Fr,De,Es).zip", "Derby Stallion 96 (Japan).zip",
            "Sound Novel Tsukuru (Japan).zip", "Popful Mail (Japan).zip", "Zool - Ninja of the 'Nth' Dimension (USA).zip",
            "Marko's Magic Football (Europe) (En,Fr,De,Es).zip", "Kishin Douji Zenki - Tenchi Meidou (Japan).zip",
            "Rendering Ranger R2 (Japan) (En).zip",
        })
        {
            string path = Path.Combine(dir, name);
            if (!File.Exists(path)) { Console.WriteLine($"  FAIL  missing {path}"); failed++; continue; }
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(LoadRomFile(path));
            var seen = new HashSet<uint>();
            for (int f = 1; f <= 2400; f++)
            {
                s.SetButtons(0, SweepButtons(f));
                s.RunFrame();
                if (f >= 900 && f % 30 == 0 && DistinctColors(s, 8) >= 4) seen.Add(FrameHash(s));
            }
            bool ok = seen.Count >= 4 && !s.Cpu.Stopped;
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {Path.GetFileNameWithoutExtension(name)} runs to frame 2400 ({seen.Count} pictures from frame 900{(s.Cpu.Stopped ? ", CPU stopped" : "")})");
            if (!ok) failed++;
        }
        return failed;
    }

    /// <summary>
    /// RoboCop versus The Terminator splits the screen with V-IRQs at lines 8, 31 and 32, and the line-8 handler turns the
    /// screen on. Its line-31 handler acknowledges by writing $4200 off and on again after line 32's IRQ was raised; when that
    /// write does not raise it again (SnesTest.Irq.cs), the line-32 handler runs a frame late and every second frame is black.
    /// With the baseline's input script the game is in play from about frame 2150 (the story screens and the level's loading
    /// before it are black for a while): every frame from 2200 to 3000 must show a picture (more than one colour).
    /// </summary>
    static int RunRoboCopCheck(string dir)
    {
        const string Name = "RoboCop versus The Terminator (USA).zip";
        string path = Path.Combine(dir, Name);
        if (!File.Exists(path)) { Console.WriteLine($"  FAIL  missing {path}"); return 1; }
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(LoadRomFile(path));
        int black = 0, firstBlack = 0;
        for (int f = 1; f <= 3000; f++)
        {
            s.SetButtons(0, SnesAddOnTest.Script(f - 1));
            s.RunFrame();
            if (f < 2200 || DistinctColors(s, 2) > 1) continue;
            if (black++ == 0) firstBlack = f;
        }
        bool ok = black == 0;
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {Path.GetFileNameWithoutExtension(Name)} shows a picture in every frame from 2200 to 3000 ({black} black{(black > 0 ? $", the first at frame {firstBlack}" : "")})");
        return ok ? 0 : 1;
    }
}
