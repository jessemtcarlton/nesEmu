using System.Buffers.Binary;
using FmTownsCore;
using NesCore.Systems;

/// <summary>
/// fmtownstest: the FM Towns core (FmTownsCore) without and with the user's ROMs. Always: the interrupt controllers (init, masks,
/// priorities, end of interrupt, cascade), the interval timer (modes 2 and 3, latch), the clock chip's BCD digits, floppy images
/// (.d88 track headers, raw 2HD by size), CD sheets (a .cue with a PREGAP, a .ccd), the media set of a CD with its user disk, the
/// input layout and the keyboard's codes for the main block (as the OS's own key table lists them: Esc 01h, the digits from 02h,
/// Tab 10h, Q 11h, A 1Eh, Z 2Ah, space 35h). With the ROMs (--roms dir, or FMTOWNS_ROMS, a folder or zip with fmt_sys.rom,
/// fmt_dos.rom, fmt_fnt.rom): a boot floppy this test writes itself (an "IPL4" sector whose program counts, reads pad 1 and the
/// keyboard and draws into the FMR planes) is booted by the original boot ROM, the pad reaches it, and states, power cycles and
/// two runs agree. Exit code 1 on any failure.
///   NesTest fmtownstest [--roms dir]
/// </summary>
static class FmTownsTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    public static int Run(string[] a)
    {
        string? roms = Environment.GetEnvironmentVariable("FMTOWNS_ROMS");
        for (int i = 1; i < a.Length; i++) if (a[i] == "--roms" && i + 1 < a.Length) roms = a[++i];
        Pic();
        Pit();
        Rtc();
        Floppies();
        Discs();
        InputLayout();
        if (TownsRoms.Read(roms) is { } set) Boot(set);
        else Console.WriteLine("SKIP  boot tests: no FM Towns ROMs (--roms dir or FMTOWNS_ROMS)");
        Console.WriteLine(_fail == 0 ? "fmtownstest: all passed" : $"fmtownstest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void Pic()
    {
        var p = new Pic8259();
        p.WriteCommand(0x11); p.WriteData(0x40); p.WriteData(0x80); p.WriteData(0x1D); // edge, cascade, ICW4: the master's set-up
        p.WriteData(0xFB); // only IR2 unmasked
        p.SetLine(0, true); p.SetLine(2, true);
        Check(p.Int && p.Pending == 2, $"8259: only the unmasked line is pending ({p.Pending})");
        int irq = p.Acknowledge();
        Check(irq == 2 && p.Vector(irq) == 0x42 && (p.Isr & 4) != 0 && !p.Int, "8259: acknowledge gives vector 42h and sets the in-service bit");
        p.WriteData(0x00); // unmask all: IR0's request (latched while masked) has a higher priority than IR2 in service
        Check(p.Int && p.Pending == 0, $"8259: IR0 interrupts the IR2 in service ({p.Pending})");
        p.WriteCommand(0x20); // non-specific EOI: the highest in service (IR2)
        Check(p.Isr == 0 && p.Pending == 0, "8259: end of interrupt clears the in-service bit; IR0 still requested");
        int a0 = p.Acknowledge();
        p.SetLine(2, false); p.SetLine(2, true);
        Check(a0 == 0 && !p.Int, "8259: IR2's new request waits while IR0 (higher priority) is in service");
    }

    static void Pit()
    {
        var t = new Pit8253();
        t.WriteControl(0x34); // counter 0, LSB then MSB, mode 2
        t.WriteCounter(0, 100); t.WriteCounter(0, 0);
        int edges = t.Advance(0, 1000);
        Check(edges == 10, $"8253: mode 2 with 100 fires 10 times in 1000 ticks ({edges})");
        t.WriteControl(0x00); // latch counter 0
        int lo = t.ReadCounter(0), hi = t.ReadCounter(0);
        Check((lo | hi << 8) is > 0 and <= 100, $"8253: the latched count is within the period ({lo | hi << 8})");
        t.WriteControl(0x76); // counter 1, mode 3
        t.WriteCounter(1, 10); t.WriteCounter(1, 0);
        Check(t.Advance(1, 100) == 10, "8253: mode 3 square wave with 10: 10 rising edges in 100 ticks");
    }

    static void Rtc()
    {
        var r = new Rtc58321();
        r.Advance(3_600_000_000L + 2_000_000); // one hour and two seconds after the start
        static int Digit(Rtc58321 c, int addr) { c.WriteData((byte)addr); c.WriteCommand(0x81); c.WriteCommand(0x80); c.WriteCommand(0x84); return c.ReadData() & 0x0F; }
        Check(Digit(r, 0) == 2 && Digit(r, 1) == 0, $"58321: seconds read back as BCD digits 0 and 2");
    }

    static void Floppies()
    {
        var raw = FloppyDisk.Parse(new byte[1261568], "a.hdm");
        Check(raw.HighDensity && raw.Cylinders == 77 && raw.Track(76, 1).Length == 8 && raw.Track(76, 1)[7].Offset == 1261568 - 1024,
            "raw 2HD image: 77 cylinders x 2 heads x 8 sectors of 1024 bytes");
        // a .d88 with one track of two 256-byte sectors on cylinder 0, head 0
        var d = new byte[0x2B0 + 2 * (16 + 256)];
        d[0x1B] = 0x20;
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(0x1C), (uint)d.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(0x20), 0x2B0);
        for (int s = 0; s < 2; s++)
        {
            int o = 0x2B0 + s * (16 + 256);
            d[o + 2] = (byte)(s + 1); d[o + 3] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(o + 4), 2);
            BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(o + 14), 256);
            d[o + 16] = (byte)(0xA0 + s);
        }
        var f = FloppyDisk.Parse(d, "a.d88");
        var t = f.Track(0, 0);
        Check(f.HighDensity && t.Length == 2 && t[1].R == 2 && t[1].N == 1 && d[t[1].Offset] == 0xA1 && f.Track(1, 0).Length == 0,
            ".d88: track table, sector headers (R, N, size) and data offsets");
    }

    static void Discs()
    {
        string dir = Path.Combine(Path.GetTempPath(), "beamracer-fmtowns-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            // a data track of 20 sectors, then an audio track after a 2-second pregap that is not in the file
            var bin = new byte[(20 + 30) * 2352];
            bin[16 * 2352 + 16] = 0x01; bin[16 * 2352 + 17] = (byte)'C'; // LBA 16's user data starts "\x01C"
            File.WriteAllBytes(Path.Combine(dir, "Game (Japan).bin"), bin);
            File.WriteAllText(Path.Combine(dir, "Game (Japan).cue"),
                "FILE \"Game (Japan).bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n  TRACK 02 AUDIO\n    PREGAP 00:02:00\n    INDEX 01 00:00:20\n");
            File.WriteAllBytes(Path.Combine(dir, "Game (Japan)[UserDisk].d88"), MakeD88Blank());
            using (var disc = DiscImage.Open(Path.Combine(dir, "Game (Japan).cue")))
            {
                var buf = new byte[2048];
                Check(disc.TrackCount == 2 && disc.TrackStart(1) == 0 && disc.TrackStart(2) == 20 + 150 && disc.TrackIsAudio(2) && !disc.TrackIsAudio(1)
                    && disc.LeadOut == 20 + 150 + 30, $".cue: tracks at 0 and {disc.TrackStart(2)} (the PREGAP's 150 sectors are on the disc, not in the file), lead-out {disc.LeadOut}");
                Check(disc.ReadData(16, buf) && buf[0] == 1 && buf[1] == 'C', ".cue: a MODE1/2352 sector's 2048 user bytes");
            }
            var set = FmTowns.OpenMedia(Path.Combine(dir, "Game (Japan).cue"));
            Check(set.Count == 2 && set[0].FileName.EndsWith(".cue", StringComparison.OrdinalIgnoreCase) && set[1].FileName.EndsWith(".d88", StringComparison.OrdinalIgnoreCase),
                "media set of a CD: its sheet and the user disk beside it (for the floppy drives)");
            // a CloneCD control file over the same image
            File.Copy(Path.Combine(dir, "Game (Japan).bin"), Path.Combine(dir, "Clone.img"));
            File.WriteAllText(Path.Combine(dir, "Clone.ccd"),
                "[CloneCD]\nVersion=3\n[Disc]\nTocEntries=4\n[Entry 0]\nPoint=0xa0\n[Entry 1]\nPoint=0x01\nPLBA=0\n[Entry 2]\nPoint=0x02\nPLBA=20\n[TRACK 1]\nMODE=1\nINDEX 1=0\n[TRACK 2]\nMODE=0\nINDEX 1=20\n");
            using (var ccd = DiscImage.Open(Path.Combine(dir, "Clone.ccd")))
                Check(ccd.TrackCount == 2 && ccd.TrackStart(2) == 20 && ccd.TrackIsAudio(2), $".ccd + .img: {ccd.TrackCount} tracks, track 2 at {ccd.TrackStart(2)}");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    static byte[] MakeD88Blank()
    {
        var d = new byte[0x2B0];
        d[0x1B] = 0x20;
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(0x1C), (uint)d.Length);
        return d;
    }

    static void InputLayout()
    {
        var l = FmTowns.Layout;
        var kb = l.Keyboard!;
        Check(l.Ports.Count == 2 && l.FlagsOffset == 11 && kb.Offset == 12 && kb.Offset + kb.Bytes <= 30 && l.Devices.Contains("Mouse"),
            $"input: two pads, the mouse in bytes 4-6, the flags in 11, a keyboard of {kb.Keys.Count} keys in bytes 12-{11 + kb.Bytes}");
        int Code(string n) => kb.Find(n)?.Bit ?? -1;
        Check(Code("Esc") == 0x01 && Code("1") == 0x02 && Code("0") == 0x0B && Code("Tab") == 0x10 && Code("Q") == 0x11 && Code("Return") == 0x1D
            && Code("A") == 0x1E && Code("Z") == 0x2A && Code("Space") == 0x35, "keyboard: the main block's codes (Esc 01h, 1 02h, Tab 10h, Q 11h, Return 1Dh, A 1Eh, Z 2Ah, space 35h)");
    }

    /// <summary>A 2HD raw image whose first sector is an "IPL4" boot program: it counts at B000:0200, stores pad 1 at 0202 and the
    /// keyboard's last byte at 0203, and writes the count into the FMR planes at C000:0000 (so the picture changes every pass).</summary>
    public static byte[] BootFloppy()
    {
        var img = new byte[1261568];
        byte[] code =
        [
            (byte)'I', (byte)'P', (byte)'L', (byte)'4',
            0xFA,                   // cli
            0x8C, 0xC8, 0x8E, 0xD8, // mov ax, cs / mov ds, ax
            0xB8, 0x00, 0xC0, 0x8E, 0xC0, // mov ax, C000h / mov es, ax
            0x31, 0xFF,             // xor di, di
            0xFF, 0x06, 0x00, 0x02, // loop: inc word [0200h]
            0xBA, 0xD0, 0x04, 0xEC, 0xA2, 0x02, 0x02, // mov dx, 04D0h / in al, dx / mov [0202h], al
            0xBA, 0x02, 0x06, 0xEC, 0xA8, 0x01, 0x74, 0x07, // mov dx, 0602h / in al, dx / test al, 1 / jz +7
            0xBA, 0x00, 0x06, 0xEC, 0xA2, 0x03, 0x02, // mov dx, 0600h / in al, dx / mov [0203h], al
            0xA1, 0x00, 0x02, 0x02, 0x06, 0x03, 0x02, 0xAB, // mov ax, [0200h] / add al, [0203h] / stosw
            0x81, 0xE7, 0xFF, 0x7F, // and di, 7FFFh
            0xEB, 0x00,             // jmp loop
        ];
        code[^1] = (byte)(sbyte)(16 - code.Length);
        code.CopyTo(img, 0);
        return img;
    }

    /// <summary>An FM Towns running the test boot floppy (written to a temp file), or null without ROMs.</summary>
    public static FmTowns? MakeBooted(TownsRoms roms, string floppyPath, int frames)
    {
        var t = new FmTowns { SampleRate = 48000 };
        t.SetOriginals(roms);
        t.Load(floppyPath);
        for (int i = 0; i < frames; i++) t.RunFrame();
        return t;
    }

    static void Boot(TownsRoms roms)
    {
        string path = Path.Combine(Path.GetTempPath(), $"beamracer-fmtowns-boot-{Environment.ProcessId}.hdm");
        File.WriteAllBytes(path, BootFloppy());
        try
        {
            var t = MakeBooted(roms, path, 300)!;
            var m = t.Machine;
            int c1 = m.Ram[0xB0200] | m.Ram[0xB0201] << 8;
            t.RunFrame();
            int c2 = m.Ram[0xB0200] | m.Ram[0xB0201] << 8;
            Check(m.Cpu.Sel[1] == 0xB000 && c1 != c2, $"boot: the original boot ROM loads the IPL sector and runs it at B000h (count {c1:X4} -> {c2:X4}, {t.FrameWidth}x{t.FrameHeight})");
            var f = new InputFrame();
            f[0] = 0x10 | 0x01; // Up + A in the NES order
            t.ApplyInput(f);
            t.RunFrame();
            Check((m.Ram[0xB0202] & 0x11) == 0, $"pad 1: Up and A reach port 04D0h as 0 bits ({m.Ram[0xB0202]:X2})");
            var state = t.SaveState();
            uint h = t.StateHash();
            for (int i = 0; i < 30; i++) t.RunFrame();
            uint later = t.StateHash();
            t.LoadState(state);
            Check(t.StateHash() == h, $"states: a state loads back to its hash ({state.Length} bytes)");
            for (int i = 0; i < 30; i++) t.RunFrame();
            Check(t.StateHash() == later, "states: 30 frames after the load equal the 30 frames after the save");
            var u = MakeBooted(roms, path, 300)!;
            var v = MakeBooted(roms, path, 300)!;
            Check(u.StateHash() == v.StateHash() && u.FrameBuffer.AsSpan(0, u.FrameWidth * u.FrameHeight).SequenceEqual(v.FrameBuffer.AsSpan(0, v.FrameWidth * v.FrameHeight)),
                "determinism: two power-ons run the same 300 frames to the same state and picture");
            u.PowerOn();
            Check(u.StateHash() == MakeBooted(roms, path, 0)!.StateHash(), "power cycle: back to the state right after loading");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 300; i++) v.RunFrame();
            Console.WriteLine($"INFO  speed: {sw.Elapsed.TotalMilliseconds / 300:F2} ms per frame (the 16 MHz 386 running flat out)");
        }
        finally { try { File.Delete(path); } catch (IOException) { } }
    }
}
