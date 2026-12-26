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
    /// clocks. Aero the Acro-Bat's NMI handler waits for the read's end; with the read starting at H=130 (as it did), every frame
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
            if (startV[k] != 225 || startH[k] is < 33 or >= 130) { inWindow = false; bad = $"frame {k}: V {startV[k]} H {startH[k]}"; }
        Check(inWindow, "every read starts in line 225 between H=32.5 and H=95.5 (latched up to 28 dots later)", bad);
        // the 256-clock grid against a 357368-clock frame moves the start 2 dots a frame through the 64-dot window; a start at a
        // fixed place would vary only by the poll loop's 17 dots
        int spread = startH.Max() - startH.Min();
        Check(spread >= 40, "the start moves through the window from frame to frame (on a 256-clock grid)", $"spread {spread} dots{(spread >= 40 ? "" : ": " + string.Join(' ', startH))}");
        bool lasts = true;
        bad = $"end H {endH.Min()}-{endH.Max()}";
        for (int k = 0; k < Frames && lasts; k++)
        {
            int dots = (endV[k] - startV[k]) * 341 + endH[k] - startH[k];
            // the start's window plus 4224 clocks: line 228, H=65.5-129.5, latched up to 28 dots later
            if (endV[k] != 228 || endH[k] is < 60 or >= 165 || dots is < 1056 - 24 or > 1056 + 24)
            {
                lasts = false;
                bad = $"frame {k}: start {startV[k]}/{startH[k]} end {endV[k]}/{endH[k]} = {dots} dots";
            }
        }
        Check(lasts, "the read lasts 4224 clocks (1056 dots) and ends in line 228 between H=65.5 and H=129.5", bad);
        return failed;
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
            if (!File.Exists(path)) { Console.WriteLine($"  missing {path}"); continue; }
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
            if (!File.Exists(path)) { Console.WriteLine($"  missing {path}"); continue; }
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
        return failed;
    }
}
