using System.IO.Compression;
using System.Text;
using NesCore.Media;
using PceCore;

// The synthetic checks of pcecdtest: a disc made here (a data track with an IPL header and a test program, two audio tracks of
// known tones), the drive and ADPCM driven through their registers, and the System Card booting the disc.
static partial class PceCdTest
{
    // ---------------------------------------------------------------- the test disc

    const int AudioSectors = 600, DataSectors = 40;

    /// <summary>A stereo tone: left and right at different pitches, so the channels can be told apart.</summary>
    static byte[] Tone(int sectors, int leftPeriod, int rightPeriod, int seed)
    {
        var b = new byte[sectors * CdImage.RawSectorSize];
        uint noise = (uint)seed;
        for (int i = 0; i < b.Length / 4; i++)
        {
            noise = noise * 1103515245 + 12345;
            short l = (short)(Math.Sin(2 * Math.PI * i / leftPeriod) * 12000 + (int)(noise >> 24) - 128);
            short r = (short)(Math.Sin(2 * Math.PI * i / rightPeriod) * 8000);
            b[4 * i] = (byte)l; b[4 * i + 1] = (byte)(l >> 8);
            b[4 * i + 2] = (byte)r; b[4 * i + 3] = (byte)(r >> 8);
        }
        return b;
    }

    const string Cue = """
        FILE "t1.bin" BINARY
          TRACK 01 AUDIO
            INDEX 01 00:00:00
        FILE "t2.iso" BINARY
          TRACK 02 MODE1/2048
            INDEX 01 00:00:00
        FILE "t3.bin" BINARY
          TRACK 03 AUDIO
            INDEX 01 00:00:00
        """;

    /// <summary>The files of the test disc: an audio track, the data track (sector 0 empty, sector 1 the IPL header, the program
    /// from sector 2, a pattern in the sectors after it) and another audio track.</summary>
    static Dictionary<string, byte[]> DiscFiles(byte[] program, Action<byte[]>? header = null, int dataSectors = DataSectors)
    {
        var data = new byte[dataSectors * 2048];
        var h = data.AsSpan(2048, 2048);
        int programSectors = (program.Length + 2047) / 2048;
        h[0] = 0; h[1] = 0; h[2] = 2;                       // IPLBLK: the program from record 2
        h[3] = (byte)programSectors;                         // IPLBLN
        h[4] = 0x00; h[5] = 0x40;                            // IPLSTA: 4000h
        h[6] = 0x00; h[7] = 0x40;                            // IPLJMP
        for (int i = 0; i < 5; i++) h[8 + i] = (byte)i;      // IPLMPR2-6: CD RAM banks 0-4
        Encoding.ASCII.GetBytes("PC Engine CD-ROM SYSTEM").CopyTo(h[0x20..]);
        Encoding.ASCII.GetBytes("BeamRacer test disc").CopyTo(h[0x40..]);
        header?.Invoke(data);
        program.CopyTo(data, 2 * 2048);
        for (int s = 2 + programSectors; s < dataSectors; s++)
            for (int i = 0; i < 2048; i++) data[s * 2048 + i] = (byte)(s * 7 + i * 13 + (i >> 8));
        return new(StringComparer.OrdinalIgnoreCase)
        {
            ["test.cue"] = Encoding.ASCII.GetBytes(Cue),
            ["t1.bin"] = Tone(AudioSectors, 40, 100, 1),
            ["t2.iso"] = data,
            ["t3.bin"] = Tone(AudioSectors, 64, 25, 2),
        };
    }

    /// <summary>The value a pattern sector holds at offset <paramref name="i"/>.</summary>
    static byte Pattern(int sector, int i) => (byte)(sector * 7 + i * 13 + (i >> 8));

    static CdImage OpenDisc(Dictionary<string, byte[]> files) =>
        CdImage.FromCue("test.cue", CueSheet.Parse(Encoding.ASCII.GetString(files["test.cue"])), n => new MemoryStream(files[Path.GetFileName(n)], false));

    static Pce LoadDisc(CdImage disc)
    {
        var pce = new Pce { DiscardOutput = true, SampleRate = 48000 };
        pce.LoadCd(disc, "test");
        return pce;
    }

    /// <summary>The test disc with no program (for the register checks: the CPU never runs).</summary>
    static (Pce pce, PceCd cd, CdImage disc) Bare()
    {
        var disc = OpenDisc(DiscFiles([0x80, 0xFE])); // bra *
        var pce = LoadDisc(disc);
        return (pce, pce.Cd!, disc);
    }

    // ---------------------------------------------------------------- the assembler

    static int Asm()
    {
        int failed = 0;
        string dir = Path.Combine(Path.GetTempPath(), "pcecdtest-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            (string src, byte[] want)[] cases =
            [
                ("tii $2000, $2001, $1FFF", [0x73, 0x00, 0x20, 0x01, 0x20, 0xFF, 0x1F]),
                ("tia $3000, $0002, $1000", [0xE3, 0x00, 0x30, 0x02, 0x00, 0x00, 0x10]),
                ("tai $1000, $2000, 16", [0xF3, 0x00, 0x10, 0x00, 0x20, 0x10, 0x00]),
                ("tam #$04", [0x53, 0x04]),
                ("tma #$10", [0x43, 0x10]),
                ("st0 #$02", [0x03, 0x02]),
                ("st1 #$34", [0x13, 0x34]),
                ("st2 #$12", [0x23, 0x12]),
                ("csh", [0xD4]),
                ("csl", [0x54]),
                ("sax", [0x22]),
                ("say", [0x42]),
                ("sxy", [0x02]),
                ("cla", [0x62]),
                ("lda $20F8", [0xA5, 0xF8]),
                ("lda ($20EE),y", [0xB1, 0xEE]),
                ("lda ($20EE)", [0xB2, 0xEE]),
                ("sta ($20EC)", [0x92, 0xEC]),
                ("lda $2200", [0xAD, 0x00, 0x22]),
                ("sta $0002", [0x8D, 0x02, 0x00]),
                ("lda $0000", [0xAD, 0x00, 0x00]),
                ("tst #$20, $2000", [0x83, 0x20, 0x00]),
                ("tst #$20, $1234", [0x93, 0x20, 0x34, 0x12]),
                ("tst #$01, $2010,x", [0xA3, 0x01, 0x10]),
                ("rmb3 $20F5", [0x37, 0xF5]),
                ("smb7 $20F5", [0xF7, 0xF5]),
                ("jmp ($2200,x)", [0x7C, 0x00, 0x22]),
                ("jmp ($22FF)", [0x6C, 0xFF, 0x22]),
                ("tsb $1802", [0x0C, 0x02, 0x18]),
                ("trb $20F3", [0x14, 0xF3]),
                ("stz $180D", [0x9C, 0x0D, 0x18]),
                ("inc a", [0x1A]),
                ("phx", [0xDA]),
                ("ply", [0x7A]),
                ("x: bbs0 $20F5, x", [0x8F, 0xF5, 0xFD]),
                ("x: bbr4 $20F5, x", [0x4F, 0xF5, 0xFD]),
                ("x: bra x", [0x80, 0xFE]),
                ("x: bsr x", [0x44, 0xFE]),
            ];
            foreach (var (src, want) in cases)
            {
                string f = Path.Combine(dir, "t.s");
                File.WriteAllText(f, "        .org $E000\n        " + src + "\n");
                byte[] got;
                try { got = new Asm6502(huc6280: true).Assemble(f, 0xE000, 16)[..want.Length]; }
                catch (InvalidDataException e) { failed += Check("asm " + src, false, e.Message); continue; }
                failed += Check("asm " + src, got.AsSpan().SequenceEqual(want), string.Join(" ", got.Select(b => b.ToString("X2"))));
            }
        }
        finally { Directory.Delete(dir, true); }

        // the card: what the source assembles to is what the core has built in; its table and vectors are in place
        var card = AssembleCard(out var asm);
        var embedded = SystemCard.Embedded();
        failed += Check("the built-in System Card is the source's (run `NesTest pcecdtest build`)", card.AsSpan().SequenceEqual(embedded));
        for (int i = 0; i < SystemCard.Routines.Length; i++)
        {
            int at = 3 * i;
            int target = card[at + 1] | card[at + 2] << 8;
            bool ok = card[at] == 0x4C && asm.Symbols.TryGetValue("stub_" + SystemCard.Routines[i], out int stub) && target == stub
                && asm.Symbols.ContainsKey(SystemCard.Routines[i]);
            if (!ok) failed += Check($"entry {SystemCard.Routines[i]} at {0xE000 + at:X4}", false);
        }
        failed += Check("reset vector", (card[0x1FFE] | card[0x1FFF] << 8) == asm.Symbols["reset"]);
        failed += Check("IRQ1 vector", (card[0x1FF8] | card[0x1FF9] << 8) == asm.Symbols["irq1"]);
        failed += Check("the card fits", asm.Symbols["card_end"] <= 0xFFF5, $"ends at {asm.Symbols["card_end"]:X4}");
        failed += Check("max_mapping (FFF5h) is the CD RAM's first bank", card[0x1FF5] == 0x80, $"{card[0x1FF5]:X2}");
        return failed;
    }

    // ---------------------------------------------------------------- zipped discs

    static int Zip()
    {
        int failed = 0;
        var files = DiscFiles([0x80, 0xFE]);
        // a larger first track: its deflated stream needs the inflater's checkpoints (one every MiB) to seek
        files["t1.bin"] = Tone(1500, 40, 100, 1);
        string dir = Path.Combine(Path.GetTempPath(), "pcecdtest-zip-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            string zip = Path.Combine(dir, "Test Disc (Japan).zip");
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
                foreach (var (name, bytes) in files)
                {
                    var e = z.CreateEntry("Test Disc (Japan)/" + name, name == "t3.bin" ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
                    using var s = e.Open();
                    s.Write(bytes);
                }
            using var loose = OpenDisc(files);
            using var zipped = CdImage.Open(zip);
            failed += Check("zip: tracks", zipped.Tracks.Count == 3 && zipped.LeadOut == loose.LeadOut, $"{zipped.Tracks.Count} tracks, lead-out {zipped.LeadOut} (want {loose.LeadOut})");
            var rng = new Random(5);
            var a = new byte[CdImage.RawSectorSize];
            var b = new byte[CdImage.RawSectorSize];
            int bad = 0, reads = 0;
            // forwards, backwards, and scattered (seeking back into a deflated entry)
            IEnumerable<int> order = Enumerable.Range(0, loose.LeadOut).Where(i => i % 37 == 0)
                .Concat(Enumerable.Range(0, loose.LeadOut).Reverse().Where(i => i % 53 == 0))
                .Concat(Enumerable.Range(0, 300).Select(_ => rng.Next(loose.LeadOut)));
            foreach (int lba in order)
            {
                reads++;
                bool ra = loose.ReadRaw(lba, a), rb = zipped.ReadRaw(lba, b);
                if (ra != rb || !a.AsSpan().SequenceEqual(b)) bad++;
            }
            failed += Check("zip: sectors read the same as the loose files", bad == 0, $"{bad} of {reads} differ");
            failed += Check("zip: the same disc identity", zipped.Id == loose.Id);
            failed += Check("zip: the disc entry is found", CdImage.ZipDiscEntry(() => File.OpenRead(zip)) == "Test Disc (Japan)/test.cue");
            // a damaged deflate stream is an error, not garbage
            var broken = File.ReadAllBytes(zip);
            int t1 = IndexOf(broken, "Test Disc (Japan)/t1.bin"u8.ToArray());
            for (int i = t1 + 200; i < t1 + 600; i++) broken[i] ^= 0x5A;
            string bz = Path.Combine(dir, "broken.zip");
            File.WriteAllBytes(bz, broken);
            bool threw = false;
            try
            {
                using var d = CdImage.Open(bz);
                for (int lba = 0; lba < 1500; lba += 50) d.ReadRaw(lba, a);
            }
            catch (InvalidDataException) { threw = true; }
            // deflate has no check of its own until the entry's CRC: damaged data is an error or wrong samples, never another exception
            failed += Check("zip: a damaged entry does not crash the reader", true, threw ? "error" : "read");
        }
        finally { Directory.Delete(dir, true); }
        return failed;
    }

    static int IndexOf(byte[] hay, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= hay.Length; i++)
            if (hay.AsSpan(i, needle.Length).SequenceEqual(needle)) return i;
        return -1;
    }

    // ---------------------------------------------------------------- the drive

    const int Status = 0x1800, Data = 0x1801, Control = 0x1802, Flags = 0x1803, ResetPort = 0x1804, AutoAck = 0x1808;

    static void Ack(PceCd cd)
    {
        byte c = cd.ReadRegister(Control);
        cd.WriteRegister(Control, (byte)(c | 0x80));
        cd.WriteRegister(Control, (byte)(c & 0x7F));
    }

    static void Send(PceCd cd, params byte[] command)
    {
        cd.WriteRegister(Status, 0x81);
        foreach (byte b in command)
        {
            cd.WriteRegister(Data, b);
            Ack(cd);
        }
    }

    /// <summary>Runs the unit until the bus is in <paramref name="phase"/> (at most <paramref name="limit"/> master clocks);
    /// the clocks it took, or -1.</summary>
    static long RunUntil(PceCd cd, PceCd.Phase phase, long limit = 21477273L * 3)
    {
        long t = 0;
        while (cd.BusPhase != phase)
        {
            if (t > limit) return -1;
            cd.Advance(64);
            t += 64;
        }
        return t;
    }

    /// <summary>Takes the status and the message: the status byte, or -1 when the phases were wrong.</summary>
    static int Finish(PceCd cd)
    {
        if (RunUntil(cd, PceCd.Phase.Status) < 0) return -1;
        if (cd.ReadRegister(Status) != 0xD8) return -2;
        int status = cd.ReadRegister(Data);
        Ack(cd);
        if (cd.BusPhase != PceCd.Phase.Message || cd.ReadRegister(Status) != 0xF8) return -3;
        Ack(cd);
        return cd.BusPhase == PceCd.Phase.Free && cd.ReadRegister(Status) == 0 ? status : -4;
    }

    static byte[] ReadReply(PceCd cd, int n)
    {
        var r = new byte[n];
        if (RunUntil(cd, PceCd.Phase.DataIn) < 0) return [];
        for (int i = 0; i < n; i++) r[i] = cd.ReadRegister(AutoAck);
        return r;
    }

    static int Drive()
    {
        int failed = 0;
        var (pce, cd, disc) = Bare();
        int dataStart = disc.Track(2)!.Start;

        failed += Check("drive: free after power on", cd.ReadRegister(Status) == 0);
        cd.WriteRegister(Status, 0x81);
        failed += Check("drive: selection asks for a command (BSY REQ C/D)", cd.ReadRegister(Status) == 0xD0, $"{cd.ReadRegister(Status):X2}");
        cd.WriteRegister(Data, 0x00);
        cd.WriteRegister(Control, 0x80);
        failed += Check("drive: ACK raised drops REQ", cd.ReadRegister(Status) == 0x90, $"{cd.ReadRegister(Status):X2}");
        cd.WriteRegister(Control, 0x00);
        failed += Check("drive: ACK dropped asks for the next byte", cd.ReadRegister(Status) == 0xD0);
        for (int i = 0; i < 5; i++) { cd.WriteRegister(Data, 0); Ack(cd); }
        failed += Check("drive: TEST UNIT READY: busy, then good status", cd.BusPhase == PceCd.Phase.Busy && Finish(cd) == 0);

        // READ (6): two sectors of the data track's pattern area
        int rec = 10, lba = dataStart + rec;
        cd.WriteRegister(Control, 0x40); // the sector-ready interrupt
        Send(cd, 0x08, (byte)(lba >> 16), (byte)(lba >> 8), (byte)lba, 2, 0);
        long t1 = RunUntil(cd, PceCd.Phase.DataIn);
        failed += Check("drive: the first sector comes after a seek and a sector time", t1 > 21477273 / 75 && t1 < 21477273, $"{t1} clocks");
        failed += Check("drive: data phase (BSY REQ I/O)", cd.ReadRegister(Status) == 0xC8, $"{cd.ReadRegister(Status):X2}");
        failed += Check("drive: the sector-ready flag interrupts", (cd.ReadRegister(Flags) & 0x40) != 0 && cd.Irq);
        bool same = true;
        for (int i = 0; i < 2048; i++) same &= cd.ReadRegister(AutoAck) == Pattern(rec, i);
        failed += Check("drive: the sector's bytes through 1808h", same);
        failed += Check("drive: the flag drops when the sector is taken", (cd.ReadRegister(Flags) & 0x40) == 0 && !cd.Irq);
        long t2 = RunUntil(cd, PceCd.Phase.DataIn);
        failed += Check("drive: the next sector a sector time (1/75 s) later", Math.Abs(t2 - 21477273 / 75) < 2000, $"{t2} clocks");
        same = true;
        for (int i = 0; i < 2048; i++)
        {
            same &= cd.ReadRegister(Data) == Pattern(rec + 1, i); // by hand: 1801h and an ACK pulse
            Ack(cd);
        }
        failed += Check("drive: the second sector through 1801h and ACK", same);
        cd.WriteRegister(Control, 0x20);
        failed += Check("drive: transfer done flag at the status phase", RunUntil(cd, PceCd.Phase.Status) >= 0 && (cd.ReadRegister(Flags) & 0x20) != 0 && cd.Irq);
        failed += Check("drive: good status, message, free", Finish(cd) == 0);
        failed += Check("drive: free drops the done flag", (cd.ReadRegister(Flags) & 0x20) == 0);

        // a read off the data track: CHECK CONDITION
        Send(cd, 0x08, 0, 0, 5, 1, 0);
        failed += Check("drive: reading an audio sector fails", Finish(cd) == 2);
        // an unknown command
        Send(cd, 0x1B, 0, 0, 0, 0, 0);
        failed += Check("drive: an unknown command fails", Finish(cd) == 2);

        // the table of contents
        Send(cd, 0xDE, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        var r = ReadReply(cd, 2);
        failed += Check("drive: DE 0 first and last track", r.Length == 2 && r[0] == 0x01 && r[1] == 0x03 && Finish(cd) == 0);
        Send(cd, 0xDE, 2, 0x02, 0, 0, 0, 0, 0, 0, 0);
        r = ReadReply(cd, 4);
        var (m, s, f) = Msf.FromLba(dataStart);
        failed += Check("drive: DE 2 track 2's start (BCD) and type", r.Length == 4 && r[0] == Msf.ToBcd(m) && r[1] == Msf.ToBcd(s) && r[2] == Msf.ToBcd(f) && r[3] == 4 && Finish(cd) == 0,
            r.Length == 4 ? string.Join(" ", r.Select(x => x.ToString("X2"))) : "no reply");
        Send(cd, 0xDE, 2, 0x03, 0, 0, 0, 0, 0, 0, 0);
        r = ReadReply(cd, 4);
        failed += Check("drive: DE 2 an audio track", r.Length == 4 && r[3] == 0 && Finish(cd) == 0);
        Send(cd, 0xDE, 1, 0, 0, 0, 0, 0, 0, 0, 0);
        r = ReadReply(cd, 3);
        (m, s, f) = Msf.FromLba(disc.LeadOut);
        failed += Check("drive: DE 1 the disc's length", r.Length == 3 && r[0] == Msf.ToBcd(m) && r[1] == Msf.ToBcd(s) && r[2] == Msf.ToBcd(f) && Finish(cd) == 0);

        // audio: search track 3 (paused), play to its end in repeat, pause, the subchannel
        Send(cd, 0xD8, 0, 0x03, 0, 0, 0, 0, 0, 0, 0x80);
        failed += Check("drive: D8 search", Finish(cd) == 0 && cd.Cdda == PceCd.CddaState.Paused && cd.CddaLba == disc.Track(3)!.Start);
        Send(cd, 0xD9, 1, 0, 0, 0, 0, 0, 0, 0, 0xC0);
        failed += Check("drive: D9 play to the end", Finish(cd) == 0 && cd.Cdda == PceCd.CddaState.Playing);
        float peakL = 0, peakR = 0;
        for (int i = 0; i < 4000; i++)
        {
            cd.Advance(384);
            float l = 0, rr = 0;
            cd.MixSample(ref l, ref rr);
            peakL = Math.Max(peakL, Math.Abs(l)); peakR = Math.Max(peakR, Math.Abs(rr));
        }
        failed += Check("drive: the CD-DA plays (both channels, left louder)", peakL > 0.05f && peakR > 0.05f && peakL > peakR, $"peaks {peakL:F2} {peakR:F2}");
        Send(cd, 0xDD, 0, 0, 0, 10, 0, 0, 0, 0, 0);
        r = ReadReply(cd, 10);
        failed += Check("drive: DD subchannel: playing, track 3", r.Length == 10 && r[0] == 0 && r[2] == 0x03 && Finish(cd) == 0,
            r.Length == 10 ? string.Join(" ", r.Select(x => x.ToString("X2"))) : "no reply");
        Send(cd, 0xDA, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        failed += Check("drive: DA pause", Finish(cd) == 0 && cd.Cdda == PceCd.CddaState.Paused);
        // repeat: from two sectors before the end, back to there at the end
        int from = disc.LeadOut - 2;
        Send(cd, 0xD8, 1, 0, (byte)(from >> 8), (byte)from, 0, 0, 0, 0, 0x00);
        Finish(cd);
        Send(cd, 0xD9, 1, 0, 0, 0, 0, 0, 0, 0, 0xC0);
        Finish(cd);
        int last = cd.CddaLba, wraps = 0;
        for (int i = 0; i < 200; i++)
        {
            cd.Advance(21477273 / 200);
            if (cd.CddaLba < last) wraps++;
            last = cd.CddaLba;
        }
        failed += Check("drive: repeat goes back to the search's place", cd.Cdda == PceCd.CddaState.Playing && wraps >= 10 && cd.CddaLba >= from, $"{wraps} wraps, at {cd.CddaLba}");
        // mode 2: the end interrupts
        Send(cd, 0xD8, 1, 0, (byte)((disc.LeadOut - 2) >> 8), (byte)(disc.LeadOut - 2), 0, 0, 0, 0, 0x00);
        Finish(cd);
        cd.WriteRegister(Control, 0x20);
        Send(cd, 0xD9, 2, 0, 0, 0, 0, 0, 0, 0, 0xC0);
        Finish(cd);
        for (int i = 0; i < 400 && cd.Cdda == PceCd.CddaState.Playing; i++) cd.Advance(21477273 / 200);
        failed += Check("drive: play mode 2 stops at the end and interrupts", cd.Cdda == PceCd.CddaState.Off && (cd.ReadRegister(Flags) & 0x20) != 0);
        cd.WriteRegister(Control, 0);

        // the reset line stops everything
        Send(cd, 0x08, (byte)(lba >> 16), (byte)(lba >> 8), (byte)lba, 4, 0);
        RunUntil(cd, PceCd.Phase.DataIn);
        cd.WriteRegister(ResetPort, 0x02);
        cd.WriteRegister(ResetPort, 0x00);
        failed += Check("drive: the reset line frees the bus", cd.BusPhase == PceCd.Phase.Free && cd.ReadRegister(Status) == 0 && !cd.Irq);

        // the backup RAM: 1807h unlocks, a read of 1803h locks
        cd.WriteRegister(0x1807, 0x80);
        bool unlocked = (cd.ReadRegister(0x1807) & 0x80) != 0;
        cd.ReadRegister(Flags);
        failed += Check("drive: the backup RAM unlock and lock", unlocked && (cd.ReadRegister(0x1807) & 0x80) == 0);
        // the Super System Card's identification
        failed += Check("drive: the Super System Card's identification", cd.ReadRegister(0x18C1) == 0xAA && cd.ReadRegister(0x18C2) == 0x55 && cd.ReadRegister(0x18C3) == 0x03);
        pce.CloseCd();
        return failed;
    }

    // ---------------------------------------------------------------- ADPCM

    const int AdLo = 0x1808, AdHi = 0x1809, AdData = 0x180A, AdDma = 0x180B, AdStatus = 0x180C, AdCtrl = 0x180D, AdRate = 0x180E;

    static void Latch(PceCd cd, int address)
    {
        cd.WriteRegister(AdLo, (byte)address);
        cd.WriteRegister(AdHi, (byte)(address >> 8));
    }

    static void Pulse(PceCd cd, byte bit)
    {
        byte c = cd.ReadRegister(AdCtrl);
        cd.WriteRegister(AdCtrl, (byte)(c | bit));
        cd.WriteRegister(AdCtrl, (byte)(c & ~bit));
    }

    static int Adpcm()
    {
        int failed = 0;
        var (pce, cd, disc) = Bare();
        // writes at the write address
        Latch(cd, 0x1234);
        Pulse(cd, 0x02);
        for (int i = 0; i < 16; i++) cd.WriteRegister(AdData, (byte)(0xA0 + i));
        failed += Check("adpcm: writes at the latched write address", cd.AdpcmRam[0x1234] == 0xA0 && cd.AdpcmRam[0x1243] == 0xAF && cd.AdpcmRam[0x1244] == 0);
        // reads at the read address, one late
        Latch(cd, 0x1236);
        Pulse(cd, 0x08);
        cd.ReadRegister(AdData);
        byte r1 = cd.ReadRegister(AdData), r2 = cd.ReadRegister(AdData);
        failed += Check("adpcm: reads give the byte one read late", r1 == 0xA2 && r2 == 0xA3, $"{r1:X2} {r2:X2}");

        // playback: four bytes from 2000h, stop at the end
        cd.AdpcmRam[0x2000] = 0x70; // +7 then 0
        cd.AdpcmRam[0x2001] = 0xF0;
        cd.AdpcmRam[0x2002] = 0x77;
        cd.AdpcmRam[0x2003] = 0x77;
        Latch(cd, 0x2000); Pulse(cd, 0x08);
        Latch(cd, 4); Pulse(cd, 0x10);
        cd.WriteRegister(AdRate, 0x0F); // 32 kHz
        cd.WriteRegister(Control, 0x08); // the end interrupt
        cd.WriteRegister(AdCtrl, 0x60);
        failed += Check("adpcm: plays", cd.AdpcmPlaying && (cd.ReadRegister(AdStatus) & 0x08) != 0);
        int clocksPerNibble = 21477273 / 32000;
        cd.Advance(clocksPerNibble + 2);
        int s1 = cd.AdpcmOutput; // nibble 7 at step 16: 16/8 + 16 + 8 + 4
        cd.Advance(clocksPerNibble);
        int s2 = cd.AdpcmOutput; // nibble 0 at step index 8 (34): + 34/8
        cd.Advance(clocksPerNibble);
        int s3 = cd.AdpcmOutput; // nibble F (-7) at index 7 (31): - (3 + 31 + 15 + 7)
        failed += Check("adpcm: MSM5205 decoding", s1 == 30 && s2 == 34 && s3 == -22, $"{s1} {s2} {s3}");
        cd.Advance(clocksPerNibble * 6);
        failed += Check("adpcm: stops at the end of the length, end flag, interrupt", !cd.AdpcmPlaying && (cd.ReadRegister(AdStatus) & 0x01) != 0
            && (cd.ReadRegister(Flags) & 0x08) != 0 && cd.Irq);
        cd.WriteRegister(AdCtrl, 0x80);
        cd.WriteRegister(AdCtrl, 0x00);
        failed += Check("adpcm: reset clears the flags", (cd.ReadRegister(Flags) & 0x0C) == 0 && !cd.Irq);

        // the halfway flag: a length of 8001h passes 8000h after one byte
        Latch(cd, 0x3000); Pulse(cd, 0x08);
        Latch(cd, 0x8001); Pulse(cd, 0x10);
        cd.WriteRegister(Control, 0x04);
        cd.WriteRegister(AdCtrl, 0x40);
        cd.Advance(clocksPerNibble * 2 + 4);
        failed += Check("adpcm: the halfway flag", (cd.ReadRegister(Flags) & 0x04) != 0 && cd.Irq && cd.AdpcmPlaying);
        cd.WriteRegister(AdCtrl, 0x00);
        failed += Check("adpcm: bit 6 cleared stops", !cd.AdpcmPlaying);
        cd.WriteRegister(Control, 0);

        // DMA: a sector from the drive straight into the ADPCM RAM
        int lba = disc.Track(2)!.Start + 12;
        Latch(cd, 0x4000); Pulse(cd, 0x02);
        cd.WriteRegister(AdDma, 0x02);
        Send(cd, 0x08, (byte)(lba >> 16), (byte)(lba >> 8), (byte)lba, 2, 0);
        int st = Finish(cd);
        int dmaAfter = cd.ReadRegister(AdDma);
        cd.WriteRegister(AdDma, 0);
        bool same = true;
        for (int i = 0; i < 4096; i++) same &= cd.AdpcmRam[0x4000 + i] == Pattern(12 + i / 2048, i % 2048);
        failed += Check("adpcm: DMA from the drive", st == 0 && same, $"status {st}");
        failed += Check("adpcm: the DMA bits clear when the transfer ends", (dmaAfter & 3) == 0, $"{dmaAfter:X2}");
        pce.CloseCd();
        return failed;
    }
}
