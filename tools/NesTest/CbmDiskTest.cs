using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using CommodoreCore;
using NesCore;
using NesCore.Media;

/// <summary>
/// cbmdisktest: the Commodore disk side. GCR 4-to-5 round trip; D64 (35 / 40 tracks, error bytes) to GCR tracks and back;
/// G64 write and read; CBM DOS on a synthetic disk (directory, "$" listing, read, write with the DOS's interleave, scratch,
/// rename, validate, disk full, commands); real D64 and NIB images from the user's sets when present (read only); the virtual
/// drive driven over the IEC lines by a small computer-side protocol written here (LOAD, SAVE, error channel, file not found,
/// listing); and the true 1541 with the user's ROM when present: it boots to its idle loop with the light off, answers the
/// error channel with "73," over the bus, loads a file from GCR and saves one back into the image's overlay. Save states of
/// both drives round trip. Exit code 1 on any failure; missing sets or ROM are skipped with a message.
/// </summary>
static class CbmDiskTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    const string DefaultSets = @"X:\Emulators\Console";

    public static int Run(string[] args)
    {
        string sets = DefaultSets, rom = Path.Combine(DefaultSets, "Commodore - 64", "[BIOS] Commodore 1541 (World) (R2).zip");
        for (int i = 1; i + 1 < args.Length; i++)
        {
            if (args[i] == "--sets") sets = args[++i];
            else if (args[i] == "--rom") rom = args[++i];
        }
        GcrRoundTrip();
        D64RoundTrip();
        DosTests();
        WideDisks();
        RealImages(sets);
        VirtualDriveOverBus();
        TrueDrive(rom);
        Console.WriteLine(_fail == 0 ? "cbmdisktest: all passed" : $"cbmdisktest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- GCR and images

    static void GcrRoundTrip()
    {
        bool ok = true;
        Span<byte> four = stackalloc byte[4], five = stackalloc byte[5], back = stackalloc byte[4];
        var rng = new Random(1541);
        for (int i = 0; i < 100000 && ok; i++)
        {
            rng.NextBytes(four);
            Gcr.EncodeGroup(four, five);
            ok = Gcr.DecodeGroup(five, back) && back.SequenceEqual(four);
            // never more than two zero bits in a row inside a group, never ten ones
            ulong bits = 0;
            foreach (byte b in five) bits = bits << 8 | b;
            for (int k = 0; k < 38 && ok; k++) if ((bits >> k & 7) == 0) ok = false;
        }
        Check(ok, "GCR: 100000 random groups encode and decode, no three zero bits in a row");
        five.Clear();
        Check(!Gcr.DecodeGroup(five, back), "GCR: a non-GCR code is refused");
        int codes = 0;
        for (int c = 0; c < 32; c++) if (Gcr.Decode5To4[c] != 0xFF) codes++;
        Check(codes == 16, "GCR: 16 valid 5-bit codes");
    }

    static byte[] RandomD64(int tracks, int seed, bool errors)
    {
        int sectors = D64Format.SectorCount(tracks);
        var d = new byte[sectors * 256 + (errors ? sectors : 0)];
        new Random(seed).NextBytes(d.AsSpan(0, sectors * 256));
        if (errors) d.AsSpan(sectors * 256).Fill(1);
        return d;
    }

    static void D64RoundTrip()
    {
        foreach (int tracks in (int[])[35, 40])
        {
            var d64 = RandomD64(tracks, tracks, false);
            var gcr = GcrDisk.FromD64(d64);
            var back = gcr.ToD64(tracks, out int found);
            Check(found == D64Format.SectorCount(tracks) && back.AsSpan().SequenceEqual(d64), $"D64 {tracks} tracks -> GCR -> D64: {found} sectors, identical");
            Check(gcr.Track(2)!.Length == 7692 && gcr.Track(36)!.Length == 7142 && gcr.Track(50)!.Length == 6666 && gcr.Track(70)!.Length == 6250,
                "GCR tracks have the zone lengths (7692 / 7142 / 6666 / 6250 bytes)");
            var g64 = gcr.ToG64();
            var fromG64 = GcrDisk.Load(g64);
            var back2 = fromG64.ToD64(tracks, out int found2);
            Check(fromG64.Source == GcrSource.G64 && fromG64.TrackCount == tracks && found2 == found && back2.AsSpan().SequenceEqual(d64), $"G64 written and read back: {fromG64.TrackCount} tracks, {found2} sectors identical");
            Check(fromG64.Zone(2) == 3 && fromG64.Zone(36) == 2 && fromG64.Zone(50) == 1 && fromG64.Zone(70) == 0, "G64 speed zones");
        }
        // error bytes: 23 (checksum) and 20 (no header) make those sectors unreadable, the rest reads
        var e = RandomD64(35, 7, true);
        int errBase = 683 * 256;
        e[errBase + 5] = 5; e[errBase + 400] = 2; e[errBase + 600] = 9;
        var withErrors = GcrDisk.FromD64(e);
        var r = withErrors.ToD64(35, out int f);
        Check(f == 680 && r.AsSpan(0, 5 * 256).SequenceEqual(e.AsSpan(0, 5 * 256)), $"D64 with error bytes: {f} of 683 sectors read (3 damaged as the table says)");
        bool threw = false;
        try { GcrDisk.Load(new byte[1000]); } catch (InvalidDataException) { threw = true; }
        Check(threw, "a file of the wrong size is refused as a D64");
        var nibLike = new byte[0x100 + 0x2000];
        "MNIB-1541-RAW"u8.CopyTo(nibLike);
        nibLike[13] = 1; nibLike[0x10] = 36; nibLike[0x11] = 2;
        var track18 = GcrDisk.EncodeTrack(18, RandomD64(35, 3, false), default, (byte)'A', (byte)'B');
        for (int k = 0; k < 0x2000; k++) nibLike[0x100 + k] = track18[(k + 300) % track18.Length];
        var nd = GcrDisk.FromNib(nibLike);
        Check(nd.Track(36)?.Length == track18.Length, $"NIB: one revolution cut from a raw read ({nd.Track(36)?.Length} bytes, track has {track18.Length})");
    }

    // ---------------------------------------------------------------- CBM DOS

    static MediaImage BlankImage(string name = "TEST DISK", string id = "BR") => new("Test", "test.d64", CbmDisk.Blank(name, id));

    static byte[] Prg(int load, int length, int seed)
    {
        var p = new byte[length + 2];
        p[0] = (byte)load; p[1] = (byte)(load >> 8);
        new Random(seed).NextBytes(p.AsSpan(2));
        return p;
    }

    static void DosTests()
    {
        var img = BlankImage();
        var dos = new CbmDisk(img);
        Check(dos.BlocksFree == 664 && dos.Directory().Count == 0, $"blank disk: 664 blocks free, empty directory ({dos.BlocksFree})");
        var a = Prg(0x0801, 3000, 1);
        var st = dos.WriteFile("HELLO"u8, CbmFileType.Prg, a);
        Check(st.Code == 0, $"write PRG \"HELLO\" ({st})");
        var e = dos.Find("HELLO");
        Check(e != null && e.Blocks == 12 && e.Track == 17 && e.Sector == 0, $"directory entry: 12 blocks at 17/0 ({e})");
        var second = dos.Sector(17, 0);
        Check(second[0] == 17 && second[1] == 10, $"second block {CbmDisk.FileInterleave} sectors on (17/{second[1]})");
        var read = dos.ReadFile(e!, out st);
        Check(read != null && read.AsSpan().SequenceEqual(a), "read back the same bytes");
        Check(dos.BlocksFree == 652, $"BAM: 652 blocks free ({dos.BlocksFree})");
        Check(dos.WriteFile("HELLO"u8, CbmFileType.Prg, a).Code == 63, "63, FILE EXISTS");
        Check(dos.WriteFile("HELLO"u8, CbmFileType.Prg, Prg(0x1000, 10, 2), replace: true).Code == 0 && dos.Find("HELLO")!.Blocks == 1 && dos.BlocksFree == 663, "@: replaces the file");
        var seq = Encoding.ASCII.GetBytes("SOME SEQUENTIAL DATA\r");
        dos.WriteFile("DATA FILE"u8, CbmFileType.Seq, seq);
        for (int i = 0; i < 20; i++) dos.WriteFile(Encoding.ASCII.GetBytes($"FILE{i:D2}"), CbmFileType.Prg, Prg(0xC000, 100 * i, i));
        var dir = dos.Directory();
        Check(dir.Count == 22, $"22 files, directory grows past one sector ({dir.Count})");
        Check(dos.Find("FILE1?") is { NameText: "FILE10" } && dos.Find("D*") is { Type: CbmFileType.Seq } && dos.Find("*")!.NameText == "HELLO" && dos.Find("FILE1") == null,
            "wildcards: ? one character, * the rest, no partial matches");
        Check(dos.Find("0:DATA FILE") != null, "drive prefix 0: is accepted");
        var listing = dos.Listing();
        var lines = BasicLines(listing);
        Check(listing[0] == 1 && listing[1] == 4 && lines.Count == 24 && lines[0].Text.Contains("\"TEST DISK       \" BR 2A", StringComparison.Ordinal)
            && lines[^1].Number == dos.BlocksFree && lines[^1].Text.StartsWith("BLOCKS FREE.", StringComparison.Ordinal)
            && lines[2].Text == "   \"DATA FILE\"        SEQ  ", $"\"$\" listing: {lines.Count} lines, header, entries, blocks free");
        Console.WriteLine("      " + string.Join("\n      ", lines.Take(4).Select(l => $"{l.Number} {l.Text}")));
        Check(dos.Command("S0:FILE0*"u8) is { Code: 1, Track: 10 } && dos.Directory().Count == 12, "S0:FILE0*: 01, FILES SCRATCHED,10");
        int freeBefore = dos.BlocksFree;
        Check(dos.Command("R0:NEW NAME=DATA FILE"u8).Code == 0 && dos.Find("NEW NAME") != null && dos.Find("DATA FILE") == null, "R0:new=old renames");
        Check(dos.Command("R0:HELLO=NEW NAME"u8).Code == 63 && dos.Command("R0:X=NOPE"u8).Code == 62, "rename errors 63 / 62");
        Check(dos.Command("V"u8).Code == 0 && dos.BlocksFree == freeBefore, $"V rebuilds the same BAM ({dos.BlocksFree})");
        Check(dos.Command("C0:COPY=HELLO"u8).Code == 0 && dos.ReadFile(dos.Find("COPY")!, out _)!.AsSpan().SequenceEqual(dos.ReadFile(dos.Find("HELLO")!, out _)), "C0:copy=old");
        Check(dos.Command("XYZ"u8).Code == 31, "unknown command: 31, SYNTAX ERROR");
        Check(dos.WriteFile("BIG"u8, CbmFileType.Prg, new byte[700 * 254]).Code == 72, "72, DISK FULL for a file larger than the disk");
        Check(new CbmStatus(62).ToString() == "62,FILE NOT FOUND,00,00" && CbmStatus.Ok.ToString() == "00, OK,00,00" && CbmStatus.Version.ToString().StartsWith("73,", StringComparison.Ordinal),
            "error channel messages");
        Check(dos.Command("N0:NEW DISK,XY"u8).Code == 0 && dos.Directory().Count == 0 && dos.BlocksFree == 664 && dos.DiskId.SequenceEqual("XY"u8), "N0:name,id formats");
        dos.WriteProtected = true;
        Check(dos.WriteFile("P"u8, CbmFileType.Prg, a).Code == 26, "26, WRITE PROTECT ON");
        Check(img.Changed && img.Crc == new MediaImage("x", "x.d64", CbmDisk.Blank("TEST DISK", "BR")).Crc, "writes went to the image's overlay, the original is untouched");
        // a full disk by small files: allocation covers every block
        var img2 = BlankImage();
        var d2 = new CbmDisk(img2);
        int n = 0;
        while (d2.WriteFile(Encoding.ASCII.GetBytes($"F{n}"), CbmFileType.Seq, new byte[254 * 4]).Code == 0) n++;
        Check(n == 144 && d2.BlocksFree == 664 - 576, $"filled the directory: {n} entries (144 max), {d2.BlocksFree} blocks free");
    }

    /// <summary>The 1571's and 1581's disks: blank images (their BAMs: 1328 and 3160 blocks free, as the drives' guides give), a file
    /// past side 1 of a D71 (its BAM for tracks 36-70 in 18/0 and 53/0), a D81's directory from 40/3, listing, validate, format.</summary>
    static void WideDisks()
    {
        var d71 = new CbmDisk(new MediaImage("Test", "test.d71", CbmDisk.Blank("SIDES", "71", CbmGeometry.D71)));
        Check(d71.Tracks == 70 && d71.BlocksFree == 1328 && d71.Directory().Count == 0 && d71.Sector(18, 0)[3] == 0x80,
            $"D71: 70 tracks, 1328 blocks free, the double-sided flag ({d71.BlocksFree})");
        var big = Prg(0x0801, 254 * 900 - 2, 71);
        var st = d71.WriteFile("BIG"u8, CbmFileType.Prg, big);
        var back = st.IsOk ? d71.ReadFile(d71.Find("BIG")!, out _) : null;
        var chain = new List<int>();
        if (d71.Find("BIG") is { } be) { int t = be.Track, sct = be.Sector; for (int k = 0; k < 1000 && t != 0; k++) { chain.Add(t); var sec = d71.Sector(t, sct); t = sec[0]; sct = sec[1]; } }
        Check(st.IsOk && back != null && back.AsSpan().SequenceEqual(big) && chain.Any(t => t > 35) && !chain.Contains(53) && !chain.Contains(18) && d71.BlocksFree == 1328 - 900,
            $"D71: a 900-block file uses both sides, not tracks 18 and 53, and reads back ({st}, {d71.BlocksFree} free)");
        int free53 = d71.Sector(18, 0)[0xDD + 53 - 36];
        Check(d71.Command("V"u8).Code == 0 && d71.BlocksFree == 1328 - 900 && free53 == 0, $"D71: V rebuilds the same BAM, track 53 stays allocated ({d71.BlocksFree})");

        var img81 = new MediaImage("Test", "test.d81", CbmDisk.Blank("NINETEEN EIGHTY", "81", CbmGeometry.D81));
        var d81 = new CbmDisk(img81);
        Check(d81.Tracks == 80 && d81.BlocksFree == 3160 && d81.DiskName.StartsWith("NINETEEN EIGHTY"u8) && d81.DiskId.SequenceEqual("81"u8),
            $"D81: 80 tracks of 40 sectors, 3160 blocks free, the header in 40/0 ({d81.BlocksFree})");
        var a = Prg(0x0801, 5000, 81);
        st = d81.WriteFile("PROGRAM"u8, CbmFileType.Prg, a);
        for (int i = 0; i < 12; i++) d81.WriteFile(Encoding.ASCII.GetBytes($"FILE{i:D2}"), CbmFileType.Seq, new byte[300 * i + 1]);
        var e = d81.Find("PROGRAM");
        var lines = BasicLines(d81.Listing());
        Check(st.IsOk && e != null && d81.ReadFile(e, out _)!.AsSpan().SequenceEqual(a) && e.DirTrack == 40 && e.DirSector == 3 && e.Track != 40
            && d81.Directory().Count == 13 && lines[0].Text.Contains("\"NINETEEN EIGHTY \" 81 3D", StringComparison.Ordinal) && lines[^1].Number == d81.BlocksFree,
            $"D81: files written and read back, the directory from 40/3 past one sector, the listing's header ({lines[0].Text})");
        int free = d81.BlocksFree;
        Check(d81.Command("V"u8).Code == 0 && d81.BlocksFree == free && d81.Command("N0:EMPTY,XY"u8).Code == 0 && d81.Directory().Count == 0 && d81.BlocksFree == 3160 && d81.DiskId.SequenceEqual("XY"u8),
            "D81: V keeps the BAM, N0:name,id formats");
        var vd = new VirtualDrive(8);
        vd.Insert(new MediaImage("Test", "t.d81", CbmDisk.Blank("D", "81", CbmGeometry.D81)), false);
        Check(vd.HasDisk && vd.SaveFile("HELLO", Prg(0x0801, 10, 1)) && vd.LoadFile("HELLO", out ushort at) is { Length: 10 } && at == 0x0801,
            "the virtual drive saves and loads on a D81");
    }

    static List<(int Number, string Text)> BasicLines(byte[] prg, bool checkLinks = true)
    {
        var lines = new List<(int, string)>();
        int p = 2;
        while (p + 4 <= prg.Length && (prg[p] | prg[p + 1]) != 0)
        {
            int next = prg[p] | prg[p + 1] << 8;
            int num = prg[p + 2] | prg[p + 3] << 8;
            int q = p + 4;
            var sb = new StringBuilder();
            while (q < prg.Length && prg[q] != 0) { if (prg[q] >= 0x20) sb.Append((char)prg[q]); q++; }
            lines.Add((num, sb.ToString()));
            if (checkLinks && next != 0x0401 + (q + 1 - 2)) { lines.Add((-1, "bad link")); break; }
            p = q + 1;
        }
        return lines;
    }

    // ---------------------------------------------------------------- the user's sets (read only)

    static byte[]? ZipEntry(string zip, string ext, out string entryName)
    {
        entryName = "";
        if (!File.Exists(zip)) return null;
        using var z = ZipFile.OpenRead(zip);
        foreach (var en in z.Entries)
        {
            if (!en.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase) || en.Length > 1 << 20) continue;
            using var s = en.Open();
            var ms = new MemoryStream();
            s.CopyTo(ms);
            entryName = en.Name;
            return ms.ToArray();
        }
        return null;
    }

    static void RealImages(string sets)
    {
        string games = sets == DefaultSets ? @"X:\Emulators\Roms" : sets; // the game sets moved to Roms; the [BIOS] zips stayed in Console
        string c64 = Path.Combine(games, games == sets ? "Commodore - 64" : "Commodore - Commodore 64"), pp = Path.Combine(games, games == sets ? "Commodore - 64 (PP)" : "Commodore - Commodore 64 (PP)");
        if (!Directory.Exists(c64) || !Directory.Exists(pp)) { Console.WriteLine($"SKIP  real images: {sets} not found"); return; }
        var d64 = ZipEntry(Path.Combine(c64, "COMAL 80 (USA, Europe) (Program).zip"), ".d64", out string name);
        if (d64 != null)
        {
            var dos = new CbmDisk(new MediaImage(name, name, d64));
            var files = dos.Directory();
            Console.WriteLine($"      {name}: \"{CbmDisk.Text(dos.DiskName)}\" {files.Count} files, {dos.BlocksFree} blocks free; first {files.FirstOrDefault()}");
            var first = files.FirstOrDefault(f => f.Type == CbmFileType.Prg);
            Check(files.Count > 0 && first != null && dos.ReadFile(first, out _) is { Length: > 2 }, "real D64: directory and a PRG read");
            var back = GcrDisk.FromD64(d64).ToD64(35, out int found);
            Check(found == 683 && back.AsSpan().SequenceEqual(d64.AsSpan(0, back.Length)), $"real D64 -> GCR -> D64 identical ({found} sectors)");
        }
        else Console.WriteLine("SKIP  real D64 (COMAL 80) not found");
        int nibs = 0;
        foreach (var zip in Directory.EnumerateFiles(pp, "*.zip").Order(StringComparer.Ordinal).Take(6))
        {
            var nib = ZipEntry(zip, ".nib", out name);
            if (nib == null) continue;
            var disk = GcrDisk.Load(nib);
            var sectors = disk.ToD64(35, out int found);
            var dir18 = new bool[21];
            int t18 = GcrDisk.DecodeTrack(disk.Track(36)!, 18, new byte[21 * 256], dir18);
            var dos = new CbmDisk(new MediaImage(name, "x.d64", sectors));
            var files = dos.Directory();
            Console.WriteLine($"      {name}: {disk.TrackCount} tracks, {found}/683 sectors decode, track 18: {t18}/19, \"{CbmDisk.Text(dos.DiskName)}\" {files.Count} files"
                + (files.Count > 0 ? $", first {files[0]}" : ""));
            Check(disk.Source == GcrSource.Nib && disk.TrackCount >= 35 && t18 >= 2 && files.Count > 0, $"NIB {name}: tracks, sectors and directory");
            if (++nibs == 3) break;
        }
        if (nibs == 0) Console.WriteLine("SKIP  no NIB in " + pp);
    }

    // ---------------------------------------------------------------- the computer side of the IEC bus (test-only)

    /// <summary>The computer's half of the serial protocol, line by line, running the device one cycle at a time.</summary>
    sealed class IecHost(IecBus bus, Action<int> runDevice)
    {
        public long Time;
        public string? Error;

        public void Wait(int us) { for (int i = 0; i < us; i++) Tick(); }
        public int TraceLines;
        int _last = -1;

        void Tick()
        {
            runDevice(1);
            Time++;
            if (TraceLines <= 0) return;
            int now = (bus.ComputerAtn ? 1 : 0) | (bus.ComputerClk ? 2 : 0) | (bus.ComputerData ? 4 : 0) | (bus.DevicesPullClk ? 8 : 0) | (bus.DevicesPullData ? 16 : 0);
            if (now == _last) return;
            _last = now;
            TraceLines--;
            Console.WriteLine($"      {Time,8} us  computer {(bus.ComputerAtn ? "A" : "-")}{(bus.ComputerClk ? "C" : "-")}{(bus.ComputerData ? "D" : "-")}  device {(bus.DevicesPullClk ? "C" : "-")}{(bus.DevicesPullData ? "D" : "-")}");
        }

        bool WaitUntil(Func<bool> condition, int timeout)
        {
            for (int i = 0; i < timeout; i++) { if (condition()) return true; Tick(); }
            return condition();
        }

        bool Fail(string what) { Error ??= what + $" at {Time} us"; return false; }

        /// <summary>ATN with command bytes; the computer keeps CLK low afterwards (talker).</summary>
        public bool Atn(params byte[] commands)
        {
            bus.ComputerAtn = true; bus.ComputerClk = true; bus.ComputerData = false;
            if (!WaitUntil(() => bus.DataLow, 1000)) return Fail("device not present (no DATA after ATN)");
            Wait(1000);
            foreach (byte b in commands) if (!Send(b, false)) return false;
            return true;
        }

        public bool Send(byte b, bool eoi)
        {
            bus.ComputerClk = false; // ready to send
            if (!WaitUntil(() => !bus.DataLow, 3_000_000)) return Fail($"listener not ready for {b:X2}"); // the KERNAL waits as long as it takes (a 1541 spins up and searches first)
            if (eoi)
            {
                if (!WaitUntil(() => bus.DataLow, 1000)) return Fail("no EOI acknowledge");
                if (!WaitUntil(() => !bus.DataLow, 1000)) return Fail("EOI acknowledge too long");
            }
            Wait(40); // Tne, the talker's typical non-EOI response
            bus.ComputerClk = true;
            for (int bit = 0; bit < 8; bit++)
            {
                bus.ComputerData = (b >> bit & 1) == 0;
                Wait(70); // bit setup: the documented typical (the 1541 debounces its reads)
                bus.ComputerClk = false;
                Wait(60);
                bus.ComputerClk = true;
                bus.ComputerData = false;
            }
            if (!WaitUntil(() => bus.DataLow, 1000)) return Fail($"byte {b:X2} not acknowledged");
            Wait(100);
            return true;
        }

        public void ReleaseAtn() { bus.ComputerAtn = false; Wait(100); }

        public void ReleaseAll() { bus.ComputerAtn = false; Wait(60); bus.ComputerClk = false; bus.ComputerData = false; Wait(200); }

        /// <summary>After TALK + secondary: the computer becomes listener and the device talker.</summary>
        public bool Turnaround()
        {
            bus.ComputerData = true; bus.ComputerClk = false; bus.ComputerAtn = false;
            return WaitUntil(() => bus.ClkLow, 5000) || Fail("no talker after turnaround");
        }

        /// <summary>One byte as listener: -1 on a timeout (the KERNAL's status bit 1: nothing to read).</summary>
        public int Receive(out bool eoi)
        {
            eoi = false;
            if (!WaitUntil(() => !bus.ClkLow, 3_000_000)) { Fail("talker never ready"); return -1; }
            bus.ComputerData = false; // ready for data
            if (!WaitUntil(() => bus.ClkLow, 200))
            {
                eoi = true;
                bus.ComputerData = true; Wait(70); bus.ComputerData = false;
                if (!WaitUntil(() => bus.ClkLow, 1000)) return -1;
            }
            int v = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                if (!WaitUntil(() => !bus.ClkLow, 2000)) { Fail("bit clock lost"); return -1; }
                if (!bus.DataLow) v |= 1 << bit;
                if (!WaitUntil(() => bus.ClkLow, 2000)) { Fail("bit clock stuck"); return -1; }
            }
            bus.ComputerData = true; // acknowledge (held until the next byte or command, as the KERNAL does)
            Wait(20);
            return v;
        }

        public bool Open(int dev, int sa, string name)
        {
            if (!Atn((byte)(0x20 | dev), (byte)(0xF0 | sa))) return false;
            ReleaseAtn();
            var n = CbmDisk.Petscii(name);
            for (int i = 0; i < n.Length; i++) if (!Send(n[i], i == n.Length - 1)) return false;
            if (!Atn(0x3F)) return false;
            ReleaseAll();
            return true;
        }

        public bool Close(int dev, int sa)
        {
            if (!Atn((byte)(0x20 | dev), (byte)(0xE0 | sa), 0x3F)) return false;
            ReleaseAll();
            return true;
        }

        public bool Write(int dev, int sa, ReadOnlySpan<byte> data)
        {
            if (!Atn((byte)(0x20 | dev), (byte)(0x60 | sa))) return false;
            ReleaseAtn();
            for (int i = 0; i < data.Length; i++) if (!Send(data[i], i == data.Length - 1)) return false;
            if (!Atn(0x3F)) return false;
            ReleaseAll();
            return true;
        }

        /// <summary>TALK, read to EOI (or a timeout: null when not even one byte came), UNTALK.</summary>
        public byte[]? Read(int dev, int sa, int max = 1 << 18)
        {
            if (!Atn((byte)(0x40 | dev), (byte)(0x60 | sa)) || !Turnaround()) return null;
            var o = new List<byte>();
            bool timeout = false;
            while (o.Count < max)
            {
                int b = Receive(out bool eoi);
                if (b < 0) { timeout = true; break; }
                o.Add((byte)b);
                if (eoi) break;
            }
            Atn(0x5F);
            ReleaseAll();
            return timeout && o.Count == 0 ? null : [.. o];
        }

        public byte[]? Load(int dev, string name)
        {
            if (!Open(dev, 0, name)) return null;
            var data = Read(dev, 0);
            Close(dev, 0);
            return data;
        }

        public string Status(int dev) => Read(dev, 15) is { } s ? Encoding.ASCII.GetString(s).TrimEnd('\r') : "(no answer)";
    }

    // ---------------------------------------------------------------- virtual drive

    static void VirtualDriveOverBus()
    {
        var img = BlankImage("VIRTUAL", "VD");
        var prg = Prg(0x0801, 5000, 9);
        new CbmDisk(img).WriteFile("GAME"u8, CbmFileType.Prg, prg);
        var bus = new IecBus();
        var drive = new VirtualDrive(8);
        drive.Attach(bus);
        drive.Reset();
        drive.Insert(img, false);
        var host = new IecHost(bus, drive.Run);
        string status = host.Status(8);
        Check(status.StartsWith("73,", StringComparison.Ordinal), $"virtual drive: error channel after reset \"{status}\"");
        host.TraceLines = 0;
        string st2 = host.Status(8);
        host.TraceLines = 0;
        Check(st2 == "00, OK,00,00", $"error channel resets to 00, OK after a read \"{st2}\"{(host.Error != null ? " " + host.Error : "")}");
        long t0 = host.Time;
        var loaded = host.Load(8, "GAME");
        Check(loaded != null && loaded.AsSpan().SequenceEqual(prg), $"virtual drive: LOAD\"GAME\",8 over the bus ({loaded?.Length} bytes in {(host.Time - t0) / 1000} ms){(host.Error != null ? " " + host.Error : "")}");
        var wild = host.Load(8, "G*");
        Check(wild != null && wild.Length == prg.Length, "LOAD\"G*\",8");
        var missing = host.Load(8, "NOTHERE");
        string st = host.Status(8);
        Check(missing == null && st.StartsWith("62,", StringComparison.Ordinal), $"file not found: no data (read timeout) and \"{st}\"");
        var listing = host.Load(8, "$");
        var lines = listing != null ? BasicLines(listing) : [];
        Check(lines.Count == 3 && lines[1].Text.Contains("\"GAME\"", StringComparison.Ordinal), $"LOAD\"$\",8: {lines.Count} lines");
        // SAVE: OPEN 1 with the name, data on secondary 1, CLOSE
        var save = Prg(0xC000, 700, 10);
        host.Error = null;
        bool ok = host.Open(8, 1, "SAVED") && host.Write(8, 1, save) && host.Close(8, 1);
        var back = drive.LoadFile("SAVED", out ushort addr);
        Check(ok && back != null && addr == 0xC000 && back.AsSpan().SequenceEqual(save.AsSpan(2)), $"SAVE\"SAVED\",8 over the bus, read back directly{(host.Error != null ? " " + host.Error : "")}");
        // command channel: scratch
        ok = host.Open(8, 15, "S0:SAVED");
        st = host.Status(8);
        Check(ok && st == "01, FILES SCRATCHED,01,00" && drive.Disk!.Find("SAVED") == null, $"OPEN 15,8,15,\"S0:SAVED\": \"{st}\"");
        // a sequential file through channel 2
        ok = host.Open(8, 2, "NOTES,S,W") && host.Write(8, 2, "HELLO\r"u8) && host.Close(8, 2);
        Check(ok && drive.Disk!.Find("NOTES", CbmFileType.Seq) != null, "OPEN 2,8,2,\"NOTES,S,W\" writes a SEQ file");
        ok = host.Open(8, 2, "NOTES,S,R");
        var seq = host.Read(8, 2);
        host.Close(8, 2);
        Check(ok && seq != null && Encoding.ASCII.GetString(seq) == "HELLO\r", "read the SEQ file back on channel 2");
        // the firmware's direct entries
        Check(drive.LoadFile("GAME", out addr) is { Length: 5000 } && addr == 0x0801, "LoadFile (no bus)");
        Check(drive.LoadFile("$", out addr) is { } dl && addr == 0x0401 && drive.DirectoryListing().Length == dl.Length + 2, "LoadFile(\"$\") and DirectoryListing");
        Check(drive.SaveFile("DIRECT", prg) && drive.Status == "00, OK,00,00" && !drive.SaveFile("DIRECT", prg) && drive.Status.StartsWith("63,", StringComparison.Ordinal), "SaveFile and FILE EXISTS");
        // no disk
        drive.Insert(null, false);
        Check(drive.LoadFile("GAME", out _) == null && drive.Status.StartsWith("74,", StringComparison.Ordinal), "no disk: 74, DRIVE NOT READY");
        // two virtual drives on one bus: device 9 answers, device 8 stays quiet
        var d9 = new VirtualDrive(9);
        d9.Attach(bus); d9.Reset(); d9.Insert(img, false);
        drive.Insert(BlankImage(), false);
        var host2 = new IecHost(bus, c => { drive.Run(c); d9.Run(c); });
        var from9 = host2.Load(9, "GAME");
        Check(from9 != null && from9.AsSpan().SequenceEqual(prg), "device 9 on a shared bus loads, device 8 stays off the bus");
        // save state of the virtual drive
        var ms = new MemoryStream();
        StateSnapshot.Save(drive, ms, []);
        StateSnapshot.Load(drive, ms.ToArray(), []);
        Check(ms.Length > 0, $"virtual drive state saves and loads ({ms.Length} bytes)");
    }

    // ---------------------------------------------------------------- the true 1541

    static byte[]? LoadRom(string zip)
    {
        if (!File.Exists(zip)) return null;
        using var z = ZipFile.OpenRead(zip);
        var parts = z.Entries.Where(e => e.Length is 0x2000 or 0x4000).OrderBy(e => e.Name.Contains("901229", StringComparison.Ordinal) ? 1 : 0).ToList();
        var rom = new List<byte>();
        foreach (var e in parts)
        {
            using var s = e.Open();
            var ms = new MemoryStream();
            s.CopyTo(ms);
            rom.AddRange(ms.ToArray());
            if (rom.Count >= 0x4000) break;
        }
        return rom.Count == 0x4000 ? [.. rom] : null;
    }

    static void TrueDrive(string romZip)
    {
        var rom = LoadRom(romZip);
        if (rom == null) { Console.WriteLine($"SKIP  true 1541: ROM not found ({romZip})"); return; }
        var bus = new IecBus();
        var drive = new Drive1541(rom, 8);
        drive.Attach(bus);
        var img = BlankImage("TRUE DRIVE", "TD");
        var prg = Prg(0x0801, 3000, 11);
        new CbmDisk(img).WriteFile("PROGRAM"u8, CbmFileType.Prg, prg);
        drive.Insert(img, false);
        var sw = Stopwatch.StartNew();
        drive.Run(2_000_000);
        // idle: over the next 200 ms of drive time the CPU stays in a small part of the ROM with the light off
        int lo = 0xFFFF, hi = 0;
        var pages = new HashSet<int>();
        for (int i = 0; i < 200_000; i += 4)
        {
            drive.Run(4);
            lo = Math.Min(lo, drive.Cpu.PC); hi = Math.Max(hi, drive.Cpu.PC);
            pages.Add(drive.Cpu.PC >> 8);
        }
        Console.WriteLine($"      after reset: PC {lo:X4}-{hi:X4} over {pages.Count} pages, LED {(drive.LedOn ? "on" : "off")}, motor {(drive.MotorOn ? "on" : "off")}, head {drive.HalfTrack / 2.0}");
        Check(!drive.Cpu.Jammed && !drive.LedOn && lo >= 0xC000 && pages.Count <= 12, "true 1541 boots to its idle loop with the light off");
        var host = new IecHost(bus, drive.Run) { TraceLines = Environment.GetEnvironmentVariable("CBMTRACE") is { } tr ? int.Parse(tr, System.Globalization.CultureInfo.InvariantCulture) : 0 };
        string status = host.Status(8);
        host.TraceLines = 0;
        Check(status.StartsWith("73,", StringComparison.Ordinal), $"true 1541 answers the error channel over the bus: \"{status}\"{(host.Error != null ? " " + host.Error : "")}");
        host.Error = null;
        long t0 = host.Time;
        var loaded = host.Load(8, "PROGRAM");
        Check(loaded != null && loaded.AsSpan().SequenceEqual(prg), $"true 1541: LOAD\"PROGRAM\",8 from GCR ({loaded?.Length} bytes in {(host.Time - t0) / 1000} ms){(host.Error != null ? " " + host.Error : "")}");
        host.Error = null;
        var listing = host.Load(8, "$");
        var lines = listing != null ? BasicLines(listing, false) : []; // the drive sends dummy line links (BASIC relinks after LOAD)
        Check(lines.Count == 3 && lines[1].Text.Contains("\"PROGRAM\"", StringComparison.Ordinal), $"true 1541: LOAD\"$\",8 ({lines.Count} lines: {string.Join(" | ", lines.Select(l => l.Number + " " + l.Text))})");
        // SAVE through the true drive: GCR written by the drive's head, decoded back into the D64's sectors (the overlay)
        host.Error = null;
        var save = Prg(0x2000, 2000, 12);
        t0 = host.Time;
        bool ok = host.Open(8, 1, "WRITTEN") && host.Write(8, 1, save) && host.Close(8, 1);
        host.Wait(500_000);
        drive.Flush();
        var dos = new CbmDisk(img);
        var e = dos.Find("WRITTEN");
        var back = e != null ? dos.ReadFile(e, out _) : null;
        status = host.Status(8);
        Check(ok && back != null && back.AsSpan().SequenceEqual(save), $"true 1541: SAVE\"WRITTEN\",8 lands in the D64 overlay ({(host.Time - t0) / 1000} ms, status \"{status}\"){(host.Error != null ? " " + host.Error : "")}");
        var again = host.Load(8, "WRITTEN");
        Check(again != null && again.AsSpan().SequenceEqual(save), "true 1541: the saved file loads again");
        // write protect: the DOS refuses
        drive.Insert(img, true);
        host.Wait(400_000);
        host.Error = null;
        host.Open(8, 1, "NOPE"); host.Write(8, 1, save); host.Close(8, 1);
        status = host.Status(8);
        Check(new CbmDisk(img).Find("NOPE") == null && status.StartsWith("26,", StringComparison.Ordinal), $"true 1541: write protected disk: \"{status}\"");
        // state round trip: run on from a snapshot twice, the same
        var ms = new MemoryStream();
        StateSnapshot.Save(drive, ms, []);
        var snap = ms.ToArray();
        drive.Run(300_000);
        ushort pc1 = drive.Cpu.PC; long c1 = drive.Cpu.Cycles;
        StateSnapshot.Load(drive, snap, []);
        drive.AfterStateLoad(img, true);
        drive.Run(300_000);
        Check(drive.Cpu.PC == pc1 && drive.Cpu.Cycles == c1, $"true 1541 state ({snap.Length} bytes) runs on the same");
        // speed: drive cycles per second with the motor running (reading the disk)
        host.Open(8, 15, "I");
        var swRun = Stopwatch.StartNew();
        drive.Run(5_000_000);
        double mhz = 5.0 / swRun.Elapsed.TotalSeconds;
        Console.WriteLine($"      speed: {mhz:F1} MHz drive cycles ({mhz:F0}x real time), whole true-drive test {sw.Elapsed.TotalSeconds:F1} s");
    }
}
