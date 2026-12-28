using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using GwCore;
using NesCore;
using NesCore.GameAndWatch;
using NesCore.Systems;

// gwarttest [--part bzip2|rle|mgw|map|builtin|compose|fallback] [--mgw <dir>] [--roms <dir>] [--shots <dir>] [--frames n] [--map <draft.gwart>]...
// gwarttest --segments <rom|zip> [--hold <button>@<from>-<to>]... [--line <hex>@<from>-<to>]... [--frames n] [--levels]
//   Game & Watch artwork from the user's .mgw packages (NesCore.GameAndWatch): the bzip2 decoder (a reference stream and the
//   test's own encoder), .rle pictures, .mgw archives and hostile ones, maps, compositing and the fallback to the segment grid,
//   all on synthetic data made here; the built-in maps against the core's segment table and a package made from their own
//   names (builtin). --mgw: the opt-in check of the built-in maps on the user's files and ROMs (per game: lit
//   segments, how many are mapped, the unmapped ones; PNGs with --shots; --map adds draft maps). --segments: which segments light, frame by frame,
//   under held buttons (the black-box tool the maps are worked out with; --levels prints every level; --line holds a raw input
//   line, strobe * 4 + K or 80 = BA / alpha, 81 = beta, in place of Action, to find what a line the button tables leave out does).
static class GwArtTest
{
    static int _fails, _checks;

    static void Check(string what, bool ok)
    {
        _checks++;
        if (!ok) { _fails++; Console.WriteLine("  FAIL " + what); }
    }

    static void Throws<T>(string what, Action a) where T : Exception
    {
        try { a(); Check(what + " (no exception)", false); }
        catch (T) { Check(what, true); }
        catch (Exception e) { Check($"{what} (threw {e.GetType().Name}: {e.Message})", false); }
    }

    public static int Run(string[] a)
    {
        string? part = null, mgw = null, roms = null, shots = null, segments = null;
        int frames = 3000;
        var holds = new List<string>();
        var lines = new List<string>();
        bool levels = false;
        var extraMaps = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--part": part = a[++i]; break;
                case "--mgw": mgw = a[++i]; break;
                case "--roms": roms = a[++i]; break;
                case "--shots": shots = a[++i]; break;
                case "--segments": segments = a[++i]; break;
                case "--hold": holds.Add(a[++i]); break;
                case "--line": lines.Add(a[++i]); break;
                case "--levels": levels = true; break;
                case "--map": extraMaps.Add(a[++i]); break;
                case "--frames": frames = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
            }
        }
        if (segments != null) return Segments(segments, holds, lines, frames, levels);
        if (part is null or "bzip2") Bzip2Checks();
        if (part is null or "rle") RleChecks();
        if (part is null or "mgw") MgwChecks();
        if (part is null or "map") MapChecks();
        if (part is null or "builtin") BuiltInChecks();
        if (part is null or "compose") ComposeChecks();
        if (part is null or "fallback") FallbackChecks();
        Console.WriteLine(_fails == 0 ? $"gwarttest: {_checks} checks ok" : $"gwarttest: {_fails} of {_checks} checks failed");
        int fails = _fails;
        if (mgw != null) fails += RealCheck(mgw, roms ?? mgw, roms != null, shots, frames, extraMaps);
        return fails == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- bzip2

    /// <summary>A stream made by Python's bz2 module (level 1, then a second stream at level 9) from text made here: the
    /// decoder against the reference encoder.</summary>
    const string ReferenceBz2 =
        "425a68313141592653593e8f50c80000c5ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffb00158084000000000000000000000000000000000260130000000000000000000000980009800930004c0004c00000000000000000000000000000000000000000000000000000000125482268d3d234d1a069a19034d1906800323d401a1a001a00019a9e9018800000000d00c8000000000068000000034007ebfcc8276c268d5d1d654ed2b963bcb5b3c4ba5ef3307a98cc9ee67349acda6ef9387d9ccea0df98490450088401118021fe7d3fa040506068543818283a2515c0088b01108f548a4b90114b7ba65369d4fa8546a5538586aa555bd5aaf3c49047566b55bae5761ebd5fb044586c563b2596cd4a01167b45a6d56b89b65b6dd6fb85c6e573ba36011790045d9f8045dd900864021980860045e1fc0439010e0044534010e916c804386b00022f6d00439600443460086c021dd8010facc04440086eec0219c2bc0086e022f8eb7dbf5ff00f2287c0c6811cf8021849ac7e0b0784c2e1b0f8885868788898a8b8cfec6c747c848c949ca4acb4bcc4ccd4dce4ecf4fd050d151d252d353d454d555d656d757d858d959da5adb5bdc5cdd5dde5edf5fe060e161e262e363e464e565e666e767e868e969ea6aeb6bec6ced6dee6eef6ff070f171f27fb979b9fa3a7abafb3b7bbbfc3c7cbcfffe9ebedeff1a3f3f3f5f7f9fa2ee48a70a1207d1ea1900425a6839314159265359f09397fb000005118040002e039c0020003100d34d0401a3255b0e20f24878bb9229c28487849cbfd8";

    static byte[] ReferenceText()
    {
        var ms = new MemoryStream();
        for (int i = 0; i < 40; i++) ms.Write("BeamRacer clean-room bzip2 check. "u8);
        for (int i = 0; i < 256; i++) ms.WriteByte((byte)i);
        ms.Write(new byte[300]);
        for (int i = 0; i < 7; i++) ms.Write("xyz"u8);
        ms.Write("second stream"u8);
        return ms.ToArray();
    }

    static void Bzip2Checks()
    {
        int before = _fails;
        var reference = Convert.FromHexString(ReferenceBz2);
        byte[] got = Bzip2.Decompress(reference, 1 << 20);
        Check("bzip2: Python's two-stream file decodes to its text (runs, all 256 byte values, 300 zeros)", got.AsSpan().SequenceEqual(ReferenceText()));
        var rnd = new Random(12345);
        foreach (int n in new[] { 1, 5, 4, 260, 3000, 20000 })
        {
            var data = new byte[n];
            for (int i = 0; i < n; i++) data[i] = n == 260 ? (byte)'A' : (byte)(rnd.Next(4) == 0 ? rnd.Next(256) : 'a' + (i % 7));
            var enc = TestBzip2.Compress(data);
            Check($"bzip2: the test encoder's {n}-byte stream round-trips", Bzip2.Decompress(enc, 1 << 20).AsSpan().SequenceEqual(data));
        }
        Throws<InvalidDataException>("bzip2: output over the cap is refused", () => Bzip2.Decompress(reference, 1000));
        Throws<InvalidDataException>("bzip2: a stream cut short is refused", () => Bzip2.Decompress(reference.AsSpan(0, 200), 1 << 20));
        var bad = (byte[])reference.Clone(); bad[120] ^= 0x10;
        Throws<InvalidDataException>("bzip2: a changed byte fails (CRC or structure)", () => Bzip2.Decompress(bad, 1 << 20));
        var crc = TestBzip2.Compress("hello hello hello"u8.ToArray());
        crc[10] ^= 1; // the block CRC field (bytes 10-13)
        Throws<InvalidDataException>("bzip2: a wrong block CRC is refused", () => Bzip2.Decompress(crc, 1 << 20));
        // the stream CRC agrees with the wrong block CRC here: only the check of the block's own data can refuse it
        Throws<InvalidDataException>("bzip2: a block whose data does not match its CRC is refused", () => Bzip2.Decompress(TestBzip2.Compress("hello hello hello"u8.ToArray(), 0x00010000), 1 << 20));
        Throws<InvalidDataException>("bzip2: not bzip2 data is refused", () => Bzip2.Decompress("BZx9 not at all"u8, 1 << 20));
        Throws<InvalidDataException>("bzip2: an empty input is refused", () => Bzip2.Decompress([], 1 << 20));
        var rnd2 = new Random(7);
        int refused = 0, crashed = 0;
        for (int i = 0; i < 300; i++)
        {
            var m = (byte[])reference.Clone();
            for (int k = 0; k < 1 + (i % 4); k++) m[4 + rnd2.Next(m.Length - 4)] = (byte)rnd2.Next(256);
            try { Bzip2.Decompress(m, 1 << 20); }
            catch (InvalidDataException) { refused++; }
            catch (Exception e) { crashed++; if (crashed == 1) Console.WriteLine("  first crash: " + e.GetType().Name + ": " + e.Message); }
        }
        Check($"bzip2: 300 damaged copies are refused with InvalidDataException or decode, none crashes ({refused} refused, {crashed} other)", crashed == 0);
        Console.WriteLine(_fails == before ? "bzip2: ok" : "bzip2: FAILED");
    }

    // ---------------------------------------------------------------- .rle pictures

    /// <summary>An .rle picture of <paramref name="px"/> (0 = transparent, else 0xFFRRGGBB reduced to RGB565), as the packages
    /// lay them out: width, height, opaque count, row offsets, rows of runs.</summary>
    public static byte[] MakeRle(int w, int h, uint[] px)
    {
        var rows = new List<byte[]>();
        int opaque = 0;
        for (int y = 0; y < h; y++)
        {
            var runs = new List<ushort>();
            int x = 0;
            while (x < w)
            {
                int s = x;
                bool on = px[(y * w) + x] != 0;
                while (x < w && (px[(y * w) + x] != 0) == on && x - s < 0x7FFF) x++;
                runs.Add((ushort)((on ? 0x8000 : 0) | (x - s)));
                if (on)
                    for (int i = s; i < x; i++) { runs.Add(To565(px[(y * w) + i])); opaque++; }
            }
            int tokens = 0;
            for (int i = 0; i < runs.Count; i++) { tokens++; if ((runs[i] & 0x8000) != 0) i += runs[i] & 0x7FFF; }
            var row = new byte[4 + (2 * runs.Count)];
            BinaryPrimitives.WriteUInt16BigEndian(row, 1);
            BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(2), (ushort)tokens);
            for (int i = 0; i < runs.Count; i++) BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(4 + (2 * i)), runs[i]);
            rows.Add(row);
        }
        var o = new MemoryStream();
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)w); o.Write(b[..2]);
        BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)h); o.Write(b[..2]);
        BinaryPrimitives.WriteUInt32BigEndian(b, (uint)opaque); o.Write(b);
        uint off = 0;
        foreach (var r in rows) { BinaryPrimitives.WriteUInt32BigEndian(b, off); o.Write(b); off += (uint)r.Length; }
        foreach (var r in rows) o.Write(r);
        return o.ToArray();
    }

    static ushort To565(uint c) => (ushort)((((c >> 19) & 31) << 11) | (((c >> 10) & 63) << 5) | ((c >> 3) & 31));

    /// <summary>A colour that survives RGB565 exactly.</summary>
    static uint Exact(uint c) => RlePicture.FromRgb565(To565(c));

    static uint[] Solid(int w, int h, uint c) { var p = new uint[w * h]; Array.Fill(p, Exact(c)); return p; }

    static void RleChecks()
    {
        int before = _fails;
        // a 7 x 3 picture: transparent, opaque runs, a full row, a transparent row
        uint red = Exact(0xFFFF0000), green = Exact(0xFF00FF00), blue = Exact(0xFF0000FF);
        uint[] px =
        [
            0, red, red, 0, 0, green, 0,
            blue, blue, blue, blue, blue, blue, blue,
            0, 0, 0, 0, 0, 0, 0,
        ];
        var p = RlePicture.Decode(MakeRle(7, 3, px));
        Check("rle: size", p.Width == 7 && p.Height == 3);
        Check("rle: opaque runs, transparent runs and rows decode exactly", p.Pixels.AsSpan().SequenceEqual(px));
        Check("rle: RGB565 white is FFFFFF, a mid grey keeps its top bits", RlePicture.FromRgb565(0xFFFF) == 0xFFFFFFFF && RlePicture.FromRgb565(0x8410) == 0xFF848284);
        var good = MakeRle(7, 3, px);
        Throws<InvalidDataException>("rle: truncated header", () => RlePicture.Decode(good.AsSpan(0, 6)));
        Throws<InvalidDataException>("rle: truncated row table", () => RlePicture.Decode(good.AsSpan(0, 12)));
        Throws<InvalidDataException>("rle: truncated rows", () => RlePicture.Decode(good.AsSpan(0, good.Length - 3)));
        var wide = (byte[])good.Clone(); BinaryPrimitives.WriteUInt16BigEndian(wide, 3);
        Throws<InvalidDataException>("rle: a row wider than the picture", () => RlePicture.Decode(wide));
        // transparent rows of 8 in a picture said to be 7 wide: no pixel count or offset is off, only the row's width
        var clear = MakeRle(8, 3, new uint[24]); BinaryPrimitives.WriteUInt16BigEndian(clear, 7);
        Throws<InvalidDataException>("rle: a transparent run past the picture's width", () => RlePicture.Decode(clear));
        var huge = (byte[])good.Clone(); BinaryPrimitives.WriteUInt16BigEndian(huge, 0xFFFF); BinaryPrimitives.WriteUInt16BigEndian(huge.AsSpan(2), 0xFFFF);
        Throws<InvalidDataException>("rle: a 65535 x 65535 size claim", () => RlePicture.Decode(huge));
        var zero = (byte[])good.Clone(); BinaryPrimitives.WriteUInt16BigEndian(zero, 0);
        Throws<InvalidDataException>("rle: a zero width", () => RlePicture.Decode(zero));
        var count = (byte[])good.Clone(); BinaryPrimitives.WriteUInt32BigEndian(count.AsSpan(4), 5);
        Throws<InvalidDataException>("rle: an opaque count that the runs do not match", () => RlePicture.Decode(count));
        var off = (byte[])good.Clone(); BinaryPrimitives.WriteUInt32BigEndian(off.AsSpan(8 + 4), 0x7FFFFFF0);
        Throws<InvalidDataException>("rle: a row offset past the end", () => RlePicture.Decode(off));
        var rnd = new Random(99);
        int crashed = 0;
        for (int i = 0; i < 500; i++)
        {
            var m = (byte[])good.Clone();
            m[rnd.Next(m.Length)] = (byte)rnd.Next(256);
            try { RlePicture.Decode(m); }
            catch (InvalidDataException) { }
            catch (Exception) { crashed++; }
        }
        Check($"rle: 500 damaged copies never crash ({crashed})", crashed == 0);
        Console.WriteLine(_fails == before ? "rle: ok" : "rle: FAILED");
    }

    // ---------------------------------------------------------------- .mgw archives

    /// <summary>The archive inside a package: 512-byte headers (name, octal size; checksum left zero as in the packages), the
    /// data padded to 512, each file followed by an empty header of the same name, two zero blocks at the end.</summary>
    public static byte[] MakeTar(IEnumerable<(string Name, byte[] Data)> files, bool twins = true)
    {
        var o = new MemoryStream();
        void Header(string name, long size)
        {
            var h = new byte[512];
            Encoding.ASCII.GetBytes(name).CopyTo(h, 0);
            Encoding.ASCII.GetBytes("0000000\0").CopyTo(h, 100);
            Encoding.ASCII.GetBytes(Convert.ToString(size, 8).PadLeft(11, '0') + "\0").CopyTo(h, 124);
            Encoding.ASCII.GetBytes("0000000\0").CopyTo(h, 148);
            h[156] = (byte)' ';
            o.Write(h);
        }
        foreach (var (name, data) in files)
        {
            Header(name, data.Length);
            o.Write(data);
            o.Write(new byte[((data.Length + 511) / 512 * 512) - data.Length]);
            if (twins) Header(name, 0);
        }
        o.Write(new byte[1024]);
        return o.ToArray();
    }

    static void MgwChecks()
    {
        int before = _fails;
        var pic = MakeRle(2, 2, Solid(2, 2, 0xFF102030));
        var tar = MakeTar([("main.bs", new byte[700]), ("im_background.rle", pic), ("Miss.pcm", new byte[3])]);
        var mgw = MgwArchive.Parse(TestBzip2.Compress(tar));
        Check("mgw: three files, the empty twin headers skipped", mgw.Count == 3 && mgw.Get("im_background.rle")?.Length == pic.Length && mgw.Get("main.bs")?.Length == 700);
        Check("mgw: names are case-insensitive", mgw.Get("IM_BACKGROUND.RLE") != null && mgw.Get("nothing.rle") == null);
        Check("mgw: read from a stream", MgwArchive.Read(new MemoryStream(TestBzip2.Compress(tar))).Count == 3);
        var pkg = TestBzip2.Compress(tar);
        Throws<InvalidDataException>("mgw: a package cut short (bzip2 truncated)", () => MgwArchive.Parse(pkg.AsSpan(0, pkg.Length / 2)));
        var flipped = (byte[])pkg.Clone(); flipped[^20] ^= 0x41;
        Throws<InvalidDataException>("mgw: bad bzip2 data", () => MgwArchive.Parse(flipped));
        Throws<InvalidDataException>("mgw: not bzip2 at all (a plain tar)", () => MgwArchive.Parse(tar));
        var huge = (byte[])tar.Clone();
        Encoding.ASCII.GetBytes("77777777777\0").CopyTo(huge, 124);
        Throws<InvalidDataException>("mgw: a huge size field", () => MgwArchive.ParseArchive(huge));
        var past = (byte[])tar.Clone();
        Encoding.ASCII.GetBytes("00000100000\0").CopyTo(past, 124);
        Throws<InvalidDataException>("mgw: an entry running past the end", () => MgwArchive.ParseArchive(past));
        var octal = (byte[])tar.Clone();
        Encoding.ASCII.GetBytes("0000000009x\0").CopyTo(octal, 124);
        Throws<InvalidDataException>("mgw: a size field that is not octal", () => MgwArchive.ParseArchive(octal));
        var name = (byte[])tar.Clone();
        name[2] = (byte)'/';
        Throws<InvalidDataException>("mgw: a name with a path separator", () => MgwArchive.ParseArchive(name));
        Throws<InvalidDataException>("mgw: an archive with no files", () => MgwArchive.ParseArchive(new byte[2048]));
        var many = Enumerable.Range(0, MgwArchive.MaxFiles + 1).Select(i => ($"f{i}.rle", new byte[1])).ToList();
        Throws<InvalidDataException>("mgw: more files than the cap", () => MgwArchive.ParseArchive(MakeTar(many, twins: false)));
        var rnd = new Random(3);
        int crashed = 0;
        for (int i = 0; i < 200; i++)
        {
            var m = (byte[])tar.Clone();
            for (int k = 0; k < 3; k++) m[rnd.Next(1536)] = (byte)rnd.Next(256);
            try { MgwArchive.ParseArchive(m); }
            catch (InvalidDataException) { }
            catch (Exception) { crashed++; }
        }
        Check($"mgw: 200 damaged headers never crash ({crashed})", crashed == 0);
        Console.WriteLine(_fails == before ? "mgw: ok" : "mgw: FAILED");
    }

    // ---------------------------------------------------------------- maps

    internal const string TestMapText = """
        # a synthetic unit: a 40 x 20 background, one element, one digit, a button
        title Test unit
        rom 0BADF00D 1234ABCD
        mgw Test Unit (Synthetic).mgw
        background im_background.rle
        seg 5 im_dot.rle 10 4      # lit by segment 5
        seg 7,8 im_bar.rle 30 2
        digit 0,1,2,3,4,5,6 im_number_#.rle 20 8
        always im_frame.rle 0 0
        button GameA btn_game_a_down.rle 36 16
        """;

    static GwArtMap TestMap() => GwArtMap.Parse(TestMapText, "test", GwInputLayout.Buttons);

    static void MapChecks()
    {
        int before = _fails;
        var m = TestMap();
        Check("map: title, ROMs, package, background", m.Title == "Test unit" && m.Roms.SequenceEqual([0x0BADF00Du, 0x1234ABCDu]) && m.Mgw == "Test Unit (Synthetic).mgw" && m.Background == "im_background.rle");
        Check("map: five items in order, a comment after an item ignored", m.Items.Count == 5 && m.Items[0].Kind == GwArtMap.ItemKind.Segment && m.Items[0].X == 10 && m.Items[0].Y == 4
            && m.Items[1].Segments.SequenceEqual([7, 8]) && m.Items[2].Kind == GwArtMap.ItemKind.Digit && m.Items[2].Picture == "im_number_#.rle"
            && m.Items[3].Kind == GwArtMap.ItemKind.Always && m.Items[4].Kind == GwArtMap.ItemKind.Button && m.Items[4].Button == GwInputLayout.GameA);
        Check("map: mapped segments", m.MappedSegments.SequenceEqual([0, 1, 2, 3, 4, 5, 6, 7, 8]));
        {
            // outputs with no picture (lit only by the lamp test, or always): mapped, nothing to draw
            var n = GwArtMap.Parse(TestMapText + "\nnone 9,10   # lamp test only\n", "none", GwInputLayout.Buttons);
            Check("map: a none line: no picture, its segments counted as mapped", n.Items.Count == 6 && n.Items[5] is { Kind: GwArtMap.ItemKind.None, Picture: "" } nn
                && nn.Segments.SequenceEqual([9, 10]) && n.MappedSegments.SequenceEqual([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10]));
        }
        foreach (var (text, why) in new[]
        {
            ("mgw a.mgw\nbackground b.rle\nrom 1\nseg 200 x.rle 1 1", "a segment past 131"),
            ("mgw a.mgw\nbackground b.rle\nrom 1\nseg 1 x.rle 1", "a seg without y"),
            ("mgw a.mgw\nbackground b.rle\nrom 1\ndigit 1,2,3 x#.rle 1 1", "a digit of three segments"),
            ("mgw a.mgw\nbackground b.rle\nrom 1\ndigit 1,2,3,4,5,6,7 x.rle 1 1", "a digit picture without #"),
            ("mgw a.mgw\nbackground b.rle\nrom 1\nseg 1 x.rle 99999 1", "a coordinate out of range"),
            ("mgw a.mgw\nbackground b.rle\nrom xyz", "a bad CRC"),
            ("mgw a.mgw\nbackground b.rle\nrom 1\nbutton Jump j.rle 1 1", "an unknown button"),
            ("mgw a.mgw\nbackground b.rle\nrom 1\nsprite 1 x.rle 1 1", "an unknown item"),
            ("mgw a.mgw\nbackground b.rle\nrom 1\nnone", "a none line without segments"),
            ("mgw a.mgw\nbackground b.rle\nrom 1\nnone 1 x.rle 1 1", "a none line with a picture"),
            ("mgw a.mgw\nbackground b.rle\nrom 1\nnone 1,200", "a none segment past 131"),
            ("mgw a.mgw\nbackground b.rle\nrom 1\nseg 5 x.rle 1 1\nnone 5", "a none segment another item draws"),
            ("mgw a.mgw\nbackground b.rle\nrom 1\nnone 1,6\ndigit 0,1,2,3,4,5,6 x#.rle 1 1", "a none segment a digit draws"),
            ("background b.rle\nrom 1", "no mgw line"),
            ("mgw a.mgw\nrom 1", "no background line"),
            ("mgw ../a.mgw\nbackground b.rle\nrom 1", "an mgw name going up a folder"),
            ("mgw sub/a.mgw\nbackground b.rle\nrom 1", "an mgw name with a slash"),
            ("mgw sub\\a.mgw\nbackground b.rle\nrom 1", "an mgw name with a backslash"),
            ("mgw C:a.mgw\nbackground b.rle\nrom 1", "an mgw name with a drive"),
            ("mgw a..mgw\nbackground b.rle\nrom 1", "an mgw name with '..'"),
            ("mgw a.mgw\nbackground b.rle", "no rom line"),
        })
            Throws<FormatException>("map: refused, " + why, () => GwArtMap.Parse(text, "bad", GwInputLayout.Buttons));
        try
        {
            GwArtMap.Parse("mgw a.mgw\nbackground b.rle\nrom 1\n\nseg 1 x.rle 1", "where", GwInputLayout.Buttons);
        }
        catch (FormatException e) { Check($"map: the message names the line ({e.Message})", e.Message.Contains("line 5", StringComparison.Ordinal)); }
        var builtIn = GwArtMap.BuiltIn(GwInputLayout.Buttons);
        // every map that ships must parse and name its ROMs and items (BuiltInChecks checks each against its dump)
        Check($"map: the {builtIn.Count} built-in maps parse, each with items", builtIn.All(b => b.Items.Count > 0 && b.Roms.Count > 0));
        Check("map: the built-in maps are parsed once per button list", ReferenceEquals(GwArtMap.BuiltIn(GwInputLayout.Buttons), builtIn)
            && !ReferenceEquals(GwArtMap.BuiltIn([.. GwInputLayout.Buttons, "Extra"]), builtIn) && ReferenceEquals(GwArtMap.BuiltIn([.. GwInputLayout.Buttons]), GwArtMap.BuiltIn(GwInputLayout.Buttons)));
        Console.WriteLine(_fails == before ? $"map: ok ({builtIn.Count} built-in: {string.Join(", ", builtIn.Select(b => b.Title))})" : "map: FAILED");
    }

    // ---------------------------------------------------------------- the built-in maps

    /// <summary>The program ROMs the built-in maps are for: each dump's CRC32 (No-Intro), its size (the chip) and the segment
    /// outputs its game never drives (not wired on the unit: lit neither by the lamp test after ACL nor in play, found with
    /// <c>--segments</c>; GWARTWORK.md). Every other output of the chip must be mapped.</summary>
    static readonly (uint Crc, string Title, int RomSize, int[] NotWired)[] MappedDumps =
    [
        (0xCB820C32, "Mickey Mouse ~ Egg", Gw.Sm5aRomSize, []),
        (0x392B545E, "Parachute", Gw.Sm5aRomSize, []),
        (0x284E7224, "Turtle Bridge", Gw.Sm510RomSize, [24, 57, 58]),
        (0x1F88F6A2, "Lifeboat", Gw.Sm510RomSize, [32, 65, 98, 131]),
    ];

    /// <summary>Each built-in map: its CRC is a known dump's, every segment output the core has for that chip is mapped (or
    /// listed as not wired), and every picture it names is found in a package made of exactly those names.</summary>
    static void BuiltInChecks()
    {
        int before = _fails;
        var maps = GwArtMap.BuiltIn(GwInputLayout.Buttons);
        foreach (var (crc, title, _, _) in MappedDumps)
            Check($"builtin: {title} ({crc:X8}) has a map", maps.Any(m => m.Roms.Contains(crc)));
        foreach (var map in maps)
        {
            string name = map.Source;
            var dumps = MappedDumps.Where(d => map.Roms.Contains(d.Crc)).ToList();
            Check($"builtin {name}: every ROM CRC it names is a known dump ({string.Join(" ", map.Roms.Select(c => c.ToString("X8", CultureInfo.InvariantCulture)))})",
                dumps.Count == map.Roms.Count && dumps.Count > 0);
            foreach (var (crc, title, romSize, notWired) in dumps)
            {
                // the core's segment table for the dump's chip: an output past it can never light, every one below it can
                var gw = new Gw { DiscardAudio = true };
                gw.Load(new byte[romSize]);
                int outputs = gw.SegmentLevels.Length;
                var mapped = map.MappedSegments.ToHashSet();
                var unmapped = Enumerable.Range(0, outputs).Where(s => !mapped.Contains(s) && !notWired.Contains(s)).ToList();
                Check($"builtin {name}: all {outputs} segment outputs of {title} are mapped or not wired"
                    + (unmapped.Count == 0 ? "" : " (unmapped: " + string.Join(" ", unmapped.Select(s => s + "=" + gw.SegmentName(s))) + ")"), unmapped.Count == 0);
                var beyond = mapped.Where(s => s >= outputs).Order().ToList();
                Check($"builtin {name}: no segment past the chip's {outputs}" + (beyond.Count == 0 ? "" : $" ({string.Join(" ", beyond)})"), beyond.Count == 0);
                var both = notWired.Where(mapped.Contains).ToList();
                Check($"builtin {name}: no segment both mapped and not wired" + (both.Count == 0 ? "" : $" ({string.Join(" ", both)})"), both.Count == 0);
            }
            // a package holding exactly the pictures the map names (each glyph of a digit): the map must find all of them
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { map.Background };
            foreach (var item in map.Items)
            {
                if (item.Kind == GwArtMap.ItemKind.Digit)
                    for (int d = 0; d < 10; d++) names.Add(item.Picture.Replace("#", d.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
                else if (item.Kind != GwArtMap.ItemKind.None) names.Add(item.Picture);   // a none line names no picture
            }
            int backW = Math.Max(8, map.Items.Select(i => i.X + 8).DefaultIfEmpty(0).Max()), backH = Math.Max(8, map.Items.Select(i => i.Y + 8).DefaultIfEmpty(0).Max());
            var files = names.Select(n => (n, string.Equals(n, map.Background, StringComparison.OrdinalIgnoreCase) ? EmptyRle(backW, backH) : MakeRle(2, 2, Solid(2, 2, DotColour)))).ToList();
            var art = GwArtwork.Build(map, MgwArchive.ParseArchive(MakeTar(files)), "synthetic");
            Check($"builtin {name}: its {names.Count} picture names, digits expanded to 0-9, build ({(art.Missing.Count == 0 ? "none missing" : string.Join(" ", art.Missing))})", art.Missing.Count == 0);
            Check($"builtin {name}: every item is placed on the background (no negative position)", map.Items.All(i => i.X >= 0 && i.Y >= 0));
            var noneSegs = map.Items.Where(i => i.Kind == GwArtMap.ItemKind.None).SelectMany(i => i.Segments).ToHashSet();
            var bothNone = map.Items.Where(i => i.Kind != GwArtMap.ItemKind.None).SelectMany(i => i.Segments).Where(noneSegs.Contains).Distinct().Order().ToList();
            Check($"builtin {name}: no output both on a none line and drawn" + (bothNone.Count == 0 ? "" : $" ({string.Join(" ", bothNone)})"), bothNone.Count == 0);
            Check($"builtin {name}: names its title, package and items", map.Title.Length > 0 && map.Mgw.EndsWith(".mgw", StringComparison.OrdinalIgnoreCase) && map.Items.Count > 0);
        }
        Console.WriteLine(_fails == before ? $"builtin: ok ({maps.Count} map(s): {string.Join(", ", maps.Select(m => $"{m.Title} {m.MappedSegments.Count()} segments"))})" : "builtin: FAILED");
    }

    // ---------------------------------------------------------------- compositing

    static readonly uint BackColour = Exact(0xFF808080), DotColour = Exact(0xFFFF0000), FrameColour = Exact(0xFF0000FF);

    /// <summary>The synthetic unit's package: a grey 40 x 20 background (taller than wide would also do), a red 4 x 4 dot, a bar,
    /// glyphs 0-9 each of its own colour, a blue frame corner and a pressed button.</summary>
    internal static byte[] TestPackage(bool withBackground = true, bool brokenDot = false, int backWidth = 40)
    {
        var files = new List<(string, byte[])>();
        if (withBackground) files.Add(("im_background.rle", MakeRle(backWidth, 20, Solid(backWidth, 20, BackColour))));
        var dot = MakeRle(4, 4, Solid(4, 4, DotColour));
        if (brokenDot) dot = dot[..10];
        files.Add(("im_dot.rle", dot));
        files.Add(("im_bar.rle", MakeRle(6, 2, Solid(6, 2, 0xFF00FF00))));
        for (int d = 0; d < 10; d++) files.Add(($"im_number_{d}.rle", MakeRle(3, 5, Solid(3, 5, 0xFF000000u | (uint)(d * 0x18) << 8 | 0x10))));
        files.Add(("im_frame.rle", MakeRle(2, 2, Solid(2, 2, FrameColour))));
        files.Add(("btn_game_a_down.rle", MakeRle(4, 4, Solid(4, 4, 0xFFFFFF00))));
        files.Add(("main.bs", new byte[100]));
        return TestBzip2.Compress(MakeTar(files));
    }

    /// <summary>An .rle picture of <paramref name="w"/> x <paramref name="h"/> that is all transparent: every row points at one
    /// empty row, so it takes 8 + 4h + 4 bytes whatever its size.</summary>
    static byte[] EmptyRle(int w, int h)
    {
        var d = new byte[8 + (4 * h) + 4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(d, (ushort)w);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(2), (ushort)h);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(8 + (4 * h)), 1);
        return d;
    }

    /// <summary>Pictures that are small in the package but huge decoded: one is refused past 4 Mpx, a map's pictures together
    /// past 32 Mpx, before the memory goes.</summary>
    static void SizeCapChecks()
    {
        {
            // a header of 65535 x 65535: refused by Decode, with the size in the message (not counted against the total first)
            var files = new List<(string, byte[])> { ("im_background.rle", MakeRle(40, 20, Solid(40, 20, BackColour))), ("im_huge.rle", EmptyRle(4, 4)) };
            var huge = files[1].Item2;
            huge[0] = huge[1] = huge[2] = huge[3] = 0xFF;
            var pkg = MgwArchive.Parse(TestBzip2.Compress(MakeTar(files)));
            var m = GwArtMap.Parse("mgw h.mgw\nbackground im_background.rle\nrom 1\nseg 5 im_huge.rle 0 0\n", "huge", GwInputLayout.Buttons);
            string? message = null;
            try { GwArtwork.Build(m, pkg, "huge"); }
            catch (InvalidDataException e) { message = e.Message; }
            Check($"caps: a 65535 x 65535 header is refused naming its size ({message})", message != null && message.Contains("65535 x 65535", StringComparison.Ordinal));
        }
        // layers are sized by the background's scale: many items of a small picture must not keep unbounded memory (a narrow
        // background's layers stay small, its HD ones 3 times its size; a wide one runs into MaxLayerPixels)
        foreach (var (backW, picW, items, digits, refused) in new[] { (1, 1, 200, false, false), (1, 1, 40, true, false), (300, 256, 200, false, true) })
        {
            var files = new List<(string, byte[])> { ("im_background.rle", EmptyRle(backW, 240)) };   // transparent: small in the package, resampled all the same
            var map = new StringBuilder("mgw l.mgw\nbackground im_background.rle\nrom 1\n");
            if (digits)
            {
                for (int d = 0; d < 10; d++) files.Add(($"im_n_{d}.rle", EmptyRle(picW, 240)));
                for (int i = 0; i < items; i++) map.Append("digit 0,1,2,3,4,5,6 im_n_#.rle 0 0\n");
            }
            else
            {
                files.Add(("im_p.rle", EmptyRle(picW, 240)));
                for (int i = 0; i < items; i++) map.Append("seg 5 im_p.rle 0 0\n");
            }
            var pkg = MgwArchive.Parse(TestBzip2.Compress(MakeTar(files)));
            var m = GwArtMap.Parse(map.ToString(), "layers", GwInputLayout.Buttons);
            GC.Collect();
            long before = GC.GetTotalAllocatedBytes(precise: true);
            GwArtwork? built = null;
            bool wasRefused = false;
            try { built = GwArtwork.Build(m, pkg, "layers"); }
            catch (InvalidDataException) { wasRefused = true; }
            long used = GC.GetTotalAllocatedBytes(precise: true) - before;
            string what = $"{items} {(digits ? "digits" : "items")} of a {picW} x 240 picture on a {backW} x 240 background";
            Check($"caps: {what} is {(refused ? "refused" : "built")} ({(wasRefused ? "refused" : $"{built!.LayerPixels} layer pixels")}, {used >> 20} MB allocated, under 64 MB)",
                wasRefused == refused && used < (64L << 20) && (built == null || built.LayerPixels <= GwArtwork.MaxLayerPixels));
        }
        Throws<InvalidDataException>("caps: a 4096 x 4096 picture (16 Mpx) is refused", () => RlePicture.Decode(EmptyRle(4096, 4096)));
        Check("caps: a 2048 x 2048 picture (4 Mpx) decodes", RlePicture.Decode(EmptyRle(2048, 2048)).Pixels.Length == 2048 * 2048);
        foreach (int side in new[] { 4096, 2048 })
        {
            const int Count = 40;
            var files = new List<(string, byte[])> { ("im_background.rle", MakeRle(40, 20, Solid(40, 20, BackColour))) };
            var map = new System.Text.StringBuilder("mgw big.mgw\nbackground im_background.rle\nrom 1\n");
            for (int i = 0; i < Count; i++)
            {
                files.Add(($"im_big_{i}.rle", EmptyRle(side, side)));
                map.Append(CultureInfo.InvariantCulture, $"seg 5 im_big_{i}.rle 0 0\n");
            }
            var pkg = MgwArchive.Parse(TestBzip2.Compress(MakeTar(files)));
            var m = GwArtMap.Parse(map.ToString(), "big", GwInputLayout.Buttons);
            GC.Collect();
            long before = GC.GetTotalAllocatedBytes(precise: true);
            Throws<InvalidDataException>($"caps: a map naming {Count} pictures of {side} x {side} is refused", () => GwArtwork.Build(m, pkg, "big"));
            long used = GC.GetTotalAllocatedBytes(precise: true) - before;
            long cap = (GwArtwork.MaxDecodedPixels * 4) + (16L << 20);   // the decoded pixels' cap, and 16 MB for the rest
            Check($"caps: refusing it allocated {used >> 20} MB (under {cap >> 20} MB)", used < cap);
        }
    }

    static void ComposeChecks()
    {
        int before = _fails;
        var art = GwArtwork.Build(TestMap(), MgwArchive.Parse(TestPackage()), "test.mgw");
        // a 40 x 20 background is drawn at its size (at most 240 lines), the HD picture (narrow: 3 times its size) 120 x 60
        Check($"compose: picture {art.Width} x {art.Height} (the background's size), HD {art.HdPictureWidth} x {art.HdHeight}",
            art.Width == 40 && art.Height == 20 && art.HdPictureWidth == 120 && art.HdHeight == 60 && art.HasHd && art.Missing.Count == 0);
        Check("compose: the picture size rule: wide, tall, and too wide", GwArtwork.PictureSize(654, 396) == (396, 240) && GwArtwork.PictureSize(100, 50) == (100, 50)
            && GwArtwork.PictureSize(2000, 300) == (768, 115) && GwArtwork.PictureSize(300, 600).H == 240);
        var low = new uint[art.Width * art.Height];
        var hd = new uint[art.HdPictureWidth * art.HdHeight];
        var levels = new byte[72];
        art.Compose(levels, 8, 0, low, hd);
        // the dot sits at (10, 4)-(14, 8) on the background: (12, 6) is its middle
        uint At(uint[] px, int w, double bx, double by, double sx, double sy) => px[((int)(by * sy) * w) + (int)(bx * sx)];
        Check($"compose: nothing lit: the background ({At(low, 40, 12, 6, 1, 1):X8})", At(low, 40, 12, 6, 1, 1) == BackColour);
        Check($"compose: the 'always' frame corner is drawn ({At(low, 40, 1, 1, 1, 1):X8})", At(low, 40, 1, 1, 1, 1) == FrameColour);
        levels[5] = 8;
        art.Compose(levels, 8, 0, low, hd);
        Check($"compose: segment 5 lit for the whole frame shows the dot ({At(low, 40, 12, 6, 1, 1):X8})", At(low, 40, 12, 6, 1, 1) == DotColour);
        Check($"compose: a picture 256 wide or narrower has an HD picture at 3 times its own size, the dot in it ({At(hd, 120, 12, 6, 3, 3):X8})",
            art.HasHd && At(hd, 120, 12, 6, 3, 3) == DotColour && At(hd, 120, 25, 15, 3, 3) == BackColour);
        {
            // the hosts place a narrow HD picture where the front's columns are, in the 768 x 720 HD buffer of the wide pictures
            // (FrontFrame.SqueezeWide's): 3 HD texels per front pixel across, as the renderers draw it. A picture whose every
            // pixel differs shows each one landing in its place; the buffer starts full of an earlier picture
            const int Stride = NesCore.Display.FrontFrame.MaxWideWidth, Rows = 720, Pw = 120, Ph = 60;
            var src = new uint[Pw * Ph];
            for (int i = 0; i < src.Length; i++) src[i] = (uint)i + 1;
            var buf = new uint[Stride * Rows];
            Array.Fill(buf, 0xFF123456u);
            var placed = NesCore.Display.FrontFrame.PlaceNarrowHd(src, Pw, buf);
            bool body = true, edge = true, rest = true;
            for (int y = 0; y < Ph; y++)
            {
                for (int x = 0; x < Pw; x++) body &= buf[(y * Stride) + x] == src[(y * Pw) + x];
                edge &= buf[(y * Stride) + Pw] == src[(y * Pw) + Pw - 1];
                for (int x = Pw + 1; x < Stride; x++) rest &= buf[(y * Stride) + x] == 0;
            }
            bool lastRow = buf.AsSpan(Ph * Stride, Stride).SequenceEqual(buf.AsSpan((Ph - 1) * Stride, Stride));
            bool below = buf.AsSpan((Ph + 1) * Stride).IndexOfAnyExcept(0u) < 0;
            Check($"compose: a narrow HD picture is placed pixel for pixel at the HD buffer's top-left ({placed.W} x {placed.H})", placed == (Pw, Ph) && body);
            Check("compose: its last column is repeated once beside it, and the rest of each row cleared", edge && rest);
            Check("compose: its last row is repeated once below it, and the rows below that cleared (no earlier picture left)", lastRow && below);
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) NesCore.Display.FrontFrame.PlaceNarrowHd(src, Pw, buf);
            long placeAlloc = GC.GetAllocatedBytesForCurrentThread() - a0;
            Check($"compose: placing it allocates nothing ({placeAlloc} bytes for 20)", placeAlloc == 0);
            var full = new uint[Stride * Rows];
            Array.Fill(buf, 7u);
            Check("compose: a picture as tall as the buffer fills every row (no row repeated past the end)",
                NesCore.Display.FrontFrame.PlaceNarrowHd(new uint[Pw * Rows], Pw, buf) == (Pw, Rows) && buf[((Rows - 1) * Stride) + Pw + 1] == 0);
            Array.Fill(buf, 7u);
            Check("compose: a narrow HD picture wider than the buffer, taller, empty, or a buffer too small is not placed (the buffer untouched)",
                NesCore.Display.FrontFrame.PlaceNarrowHd(new uint[800 * 3], 800, buf) == (0, 0) && NesCore.Display.FrontFrame.PlaceNarrowHd(new uint[Pw * (Rows + 3)], Pw, buf) == (0, 0)
                && NesCore.Display.FrontFrame.PlaceNarrowHd([], Pw, buf) == (0, 0) && NesCore.Display.FrontFrame.PlaceNarrowHd(src, Pw, new uint[Stride * 60]) == (0, 0)
                && buf.AsSpan().IndexOfAnyExcept(7u) < 0);
            // and the core's own narrow HD picture places as it is
            Check("compose: the narrow artwork's HD picture places at its size", NesCore.Display.FrontFrame.PlaceNarrowHd(hd, art.HdPictureWidth, full) == (art.HdPictureWidth, art.HdHeight));
        }
        {
            // a none line draws nothing, lit or not: the same pictures as without it
            var noneArt = GwArtwork.Build(GwArtMap.Parse(TestMapText + "\nnone 9,10\n", "none", GwInputLayout.Buttons), MgwArchive.Parse(TestPackage()), "none");
            var nl = new uint[noneArt.Width * noneArt.Height];
            var nh = new uint[noneArt.HdPictureWidth * noneArt.HdHeight];
            levels[9] = levels[10] = 8;
            noneArt.Compose(levels, 8, 0, nl, nh);
            art.Compose(levels, 8, 0, low, hd);
            levels[9] = levels[10] = 0;
            Check("compose: a none line's lit segments draw nothing (both pictures as without the line), no picture missing",
                noneArt.Missing.Count == 0 && nl.AsSpan().SequenceEqual(low) && nh.AsSpan().SequenceEqual(hd) && noneArt.LayerPixels == art.LayerPixels);
        }
        {
            // a background wider than 256: the HD picture is drawn too
            var wide = GwArtwork.Build(TestMap(), MgwArchive.Parse(TestPackage(backWidth: 300)), "wide");
            var wl = new uint[wide.Width * wide.Height];
            var wh = new uint[wide.HdPictureWidth * wide.HdHeight];
            wide.Compose(levels, 8, 0, wl, wh);
            Check($"compose: a 300-wide picture has an HD picture, the dot in it ({At(wh, 768, 12, 6, 768 / 300.0, 3):X8})",
                wide.HasHd && wide.Width == 300 && wide.HdPictureWidth == GwArtwork.HdWidth && At(wh, 768, 12, 6, 768 / 300.0, 3) == DotColour && At(wl, 300, 12, 6, 1, 1) == DotColour);
        }
        Check("compose: off the dot stays background", At(low, 40, 25, 15, 1, 1) == BackColour);
        levels[5] = 4;
        art.Compose(levels, 8, 0, low, hd);
        uint half = At(low, 40, 12, 6, 1, 1);
        Check($"compose: lit half the frame mixes half and half ({half:X8})", Math.Abs((int)((half >> 16) & 0xFF) - ((0xFF + 0x80) / 2)) <= 2 && Math.Abs((int)(half & 0xFF) - (0x80 / 2)) <= 2);
        levels[5] = 0;
        levels[8] = 8;
        art.Compose(levels, 8, 0, low, hd);
        Check("compose: a two-segment item lights with its second segment", At(low, 40, 32, 2.5, 1, 1) == Exact(0xFF00FF00));
        // the digit at (20, 8): segments 0..6 = a..g; "3" = a, b, c, d, g
        Array.Clear(levels);
        foreach (int s in new[] { 0, 1, 2, 3, 6 }) levels[s] = 8;
        art.Compose(levels, 8, 0, low, hd);
        uint glyph3 = Exact(0xFF000000u | (3 * 0x18) << 8 | 0x10);
        Check($"compose: the digit's segments a, b, c, d, g show the glyph of 3 ({At(low, 40, 21.5, 10.5, 1, 1):X8})", At(low, 40, 21.5, 10.5, 1, 1) == glyph3);
        levels[4] = 8; levels[5] = 8; // + e, f = 8
        art.Compose(levels, 8, 0, low, hd);
        Check("compose: all seven show 8", At(low, 40, 21.5, 10.5, 1, 1) == Exact(0xFF000000u | (8 * 0x18) << 8 | 0x10));
        // a digit's segments on for half the frame count as lit (the glyph shows, half dark); less than half do not
        Array.Clear(levels);
        foreach (int s in new[] { 1, 2 }) levels[s] = 4;
        art.Compose(levels, 8, 0, low, hd);
        Check($"compose: a digit lit for half the frame shows its glyph ({At(low, 40, 21.5, 10.5, 1, 1):X8})", At(low, 40, 21.5, 10.5, 1, 1) != BackColour);
        foreach (int s in new[] { 1, 2 }) levels[s] = 3;
        art.Compose(levels, 8, 0, low, hd);
        Check("compose: a digit lit for less than half the frame draws nothing", At(low, 40, 21.5, 10.5, 1, 1) == BackColour);
        Array.Clear(levels);
        levels[6] = 8; // g alone: a minus, no glyph
        art.Compose(levels, 8, 0, low, hd);
        Check("compose: a pattern that is no digit draws nothing", At(low, 40, 21.5, 10.5, 1, 1) == BackColour);
        art.Compose(levels, 8, GwInputLayout.GameA, low, hd);
        Check("compose: a held button shows its pressed picture", At(low, 40, 38, 18, 1, 1) == Exact(0xFFFFFF00));
        art.Compose(levels, 8, 0, low, default);
        Check("compose: without the HD buffer the picture is still drawn", At(low, 40, 38, 18, 1, 1) == BackColour);
        // missing and damaged pictures
        var noDot = GwArtwork.Build(GwArtMap.Parse(TestMapText.Replace("im_dot.rle", "im_gone.rle", StringComparison.Ordinal), "t", GwInputLayout.Buttons), MgwArchive.Parse(TestPackage()), "t");
        Check("compose: a picture the package lacks is listed and skipped", noDot.Missing.SequenceEqual(["im_gone.rle"]));
        Throws<InvalidDataException>("compose: a package without the background is refused", () => GwArtwork.Build(TestMap(), MgwArchive.Parse(TestPackage(withBackground: false)), "t"));
        Throws<InvalidDataException>("compose: a damaged picture is refused", () => GwArtwork.Build(TestMap(), MgwArchive.Parse(TestPackage(brokenDot: true)), "t"));
        SizeCapChecks();
        // no allocation per frame
        levels[5] = 8;
        art.Compose(levels, 8, 0, low, hd);
        long alloc = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++) { levels[5] = (byte)(i % 9); art.Compose(levels, 8, 0, low, hd); }
        long used = GC.GetAllocatedBytesForCurrentThread() - alloc;
        Check($"compose: 50 frames allocate nothing ({used} bytes)", used == 0);
        Console.WriteLine(_fails == before ? "compose: ok" : "compose: FAILED");
    }

    // ---------------------------------------------------------------- the core: artwork or the grid

    /// <summary>An SM510 program that fills both display files with ones and loops (encodings from Sharp's SM510 table, laid
    /// out along the page counter's step order), so every segment lights.</summary>
    static byte[] AllSegmentsRom()
    {
        var rom = new byte[Gw.Sm510RomSize];
        const int page = (3 * 16) + 7;
        int pl = 0;
        void B(params int[] bytes) { foreach (int v in bytes) { rom[(page * 64) + pl] = (byte)v; pl = GwCpu.NextStep(pl); } }
        foreach (int file in new[] { 0x60, 0x70 })
        {
            B(0x5F, file);
            int loop = pl;
            B(0x2F);
            B(0x14);
            B(0x80 | loop);
        }
        int self = pl;
        B(0x80 | self);
        return rom;
    }

    static void FallbackChecks()
    {
        int before = _fails;
        var rom = AllSegmentsRom();
        uint crc = Cartridge.Crc32Of(rom);
        var map = GwArtMap.Parse(TestMapText.Replace("rom 0BADF00D 1234ABCD", "rom " + crc.ToString("X8", CultureInfo.InvariantCulture), StringComparison.Ordinal), "t", GwInputLayout.Buttons);
        var art = GwArtwork.Build(map, MgwArchive.Parse(TestPackage()), "t");
        IConsoleCore gw = new Gw { DiscardAudio = true };
        ((Gw)gw).Load(rom);
        for (int i = 0; i < 3; i++) gw.RunFrame();
        Check($"fallback: no artwork: the {Gw.FrameWidth} x {Gw.FrameHeight} grid", gw.FrameWidth == Gw.FrameWidth && gw.FrameHeight == Gw.FrameHeight && gw.FrameBuffer.Length == Gw.FrameWidth * Gw.FrameHeight
            && ((Gw)gw).ArtworkHd == null && ((Gw)gw).Artwork == null);
        var g = (Gw)gw;
        g.Load(rom, art);
        for (int i = 0; i < 3; i++) gw.RunFrame();
        Check($"fallback: with artwork for this ROM the picture is the artwork's ({gw.FrameWidth} x {gw.FrameHeight})",
            gw.FrameWidth == art.Width && gw.FrameHeight == art.Height && gw.FrameBuffer.Length == art.Width * art.Height);
        Check($"fallback: a picture 256 wide or narrower has an HD picture 3 times its size ({g.ArtworkHdWidth} x {art.HdHeight})", art.Width <= GwArtwork.NarrowArtwork
            && g.ArtworkHd is { } narrowHd && g.ArtworkHdWidth == art.Width * GwArtwork.HdScale && narrowHd.Length == g.ArtworkHdWidth * art.HdHeight);
        // every segment is lit: the dot (segment 5) shows; the digit's a..g all lit = 8
        Check($"fallback: the core's lit segment 5 shows the dot ({gw.FrameBuffer[(6 * art.Width) + 12]:X8})", gw.FrameBuffer[(6 * art.Width) + 12] == DotColour);
        var state = g.SaveState();
        g.LoadState(state);
        gw.RunFrame();
        Check("fallback: a state save and load keeps the artwork", g.Artwork == art && gw.FrameBuffer[(6 * art.Width) + 12] == DotColour);
        // the core skips drawing while nothing changed: a button change alone, and segments going dark, must still be drawn
        g.Buttons = GwInputLayout.GameA;
        gw.RunFrame();
        Check($"fallback: a held button with no segment change is drawn ({gw.FrameBuffer[(18 * art.Width) + 38]:X8})", gw.FrameBuffer[(18 * art.Width) + 38] == Exact(0xFFFFFF00));
        g.Buttons = 0;
        gw.RunFrame();
        Check("fallback: and its release", gw.FrameBuffer[(18 * art.Width) + 38] == BackColour);
        g.Cpu.Bp = 0;   // the LCD off: every level 0 from the next frame
        gw.RunFrame();
        gw.RunFrame();
        Check($"fallback: segments going dark are drawn: the background at the dot ({gw.FrameBuffer[(6 * art.Width) + 12]:X8})", gw.FrameBuffer[(6 * art.Width) + 12] == BackColour);
        g.Cpu.Bp = 1;
        var other = GwArtwork.Build(TestMap(), MgwArchive.Parse(TestPackage()), "t"); // map for 0BADF00D, not this ROM
        g.Load(rom, other);
        gw.RunFrame();
        Check("fallback: artwork whose map is for another ROM is not used (the grid)", g.Artwork == null && gw.FrameWidth == Gw.FrameWidth);
        // finding: no map, no file, a damaged file
        var none = GwArtwork.Find(0x12345678, GwInputLayout.Buttons, _ => throw new InvalidOperationException("not asked"), out string why);
        Check($"fallback: a game without a map: null, no file asked for ({why})", none == null && why.Contains("No artwork map", StringComparison.Ordinal));
        if (GwArtMap.BuiltIn(GwInputLayout.Buttons) is { Count: > 0 } all && all[0] is { } builtIn)
        {
            var asked = new List<string>();
            var missing = GwArtwork.Find(builtIn.Roms[0], GwInputLayout.Buttons, n => { asked.Add(n); return null; }, out why);
            Check($"fallback: a mapped game whose .mgw is nowhere: null ({why})", missing == null && asked.Contains(builtIn.Mgw) && why.Contains("No ", StringComparison.Ordinal));
            var broken = GwArtwork.Find(builtIn.Roms[0], GwInputLayout.Buttons, n => (new MemoryStream("BZh9 broken"u8.ToArray()), n), out why);
            Check($"fallback: a damaged .mgw: null with the reason ({why})", broken == null && why.Contains("could not be used", StringComparison.Ordinal));
        }
        Console.WriteLine(_fails == before ? "fallback: ok" : "fallback: FAILED");
    }

    // ---------------------------------------------------------------- the user's files (opt-in)

    static int RealCheck(string mgwDir, string romDir, bool romsGiven, string? shots, int frames, List<string> extraMaps)
    {
        if (!Directory.Exists(mgwDir)) { Console.WriteLine($"mgw: {mgwDir} not found"); return 1; }
        if (shots != null) Directory.CreateDirectory(shots);
        var roms = new Dictionary<uint, string>();
        foreach (string z in Directory.Exists(romDir) ? Directory.EnumerateFiles(romDir, "*.zip").Order(StringComparer.Ordinal).ToArray() : [])
        {
            try { roms.TryAdd(Cartridge.Crc32Of(GwTest.ReadRom(z)), z); }
            catch (InvalidDataException) { }
        }
        int bad = 0;
        Console.WriteLine($"{"map",-28} {"rom",-26} {"mgw",-5} {"lit",4} {"mapped",6} {"unmapped (never lit while mapped: dead)",-40}");
        // --map adds draft maps (files being worked on) to the built-in ones
        var maps = GwArtMap.BuiltIn(GwInputLayout.Buttons).Concat(extraMaps.Select(m => GwArtMap.Parse(File.ReadAllText(m), Path.GetFileNameWithoutExtension(m), GwInputLayout.Buttons)));
        foreach (var map in maps)
        {
            string? zip = map.Roms.Select(c => roms.GetValueOrDefault(c)).FirstOrDefault(p => p != null);
            string path = Path.Combine(mgwDir, map.Mgw);
            if (zip == null || !File.Exists(path))
            {
                // with --roms the user's set is given: a map whose dump or package is not found there is not checked, a failure
                if (romsGiven) bad++;
                Console.WriteLine($"{map.Source,-28} {(zip == null ? "(no ROM)" : Path.GetFileNameWithoutExtension(zip)),-26} {(File.Exists(path) ? "yes" : "no"),-5}"
                    + (romsGiven ? "  FAIL: not checked" : ""));
                continue;
            }
            GwArtwork art;
            try
            {
                using var s = File.OpenRead(path);
                art = GwArtwork.Build(map, MgwArchive.Read(s), path);
            }
            catch (InvalidDataException e) { Console.WriteLine($"{map.Source,-28} FAIL {e.Message}"); bad++; continue; }
            var gw = new Gw { DiscardAudio = true };
            gw.Load(GwTest.ReadRom(zip), art);
            var ever = new bool[132];
            var mapped = map.MappedSegments.ToHashSet();
            for (int f = 0; f < frames; f++)
            {
                gw.Buttons = GwTest.ScriptedInput(f);
                gw.RunFrame();
                var lv = gw.SegmentLevels;
                for (int i = 0; i < lv.Length; i++) if (lv[i] * 2 >= Gw.LcdSamplesPerFrame) ever[i] = true;   // on for half a frame or more, as --segments
                // the clock after power on (12:00, the hours' leading 1 lit) and moments of the scripted play
                if (shots != null && (f == 60 || f % 500 == 250))
                {
                    string png = Path.Combine(shots, $"{map.Source}-{f:D5}.png");
                    if (gw.ArtworkHd is { } hdPicture) NesCore.Display.PngWriter.Save(png, hdPicture, art.HdPictureWidth, art.HdHeight);
                    else NesCore.Display.PngWriter.Save(png, gw.FrameBuffer, art.Width, art.Height);
                }
            }
            if (shots != null) ClockShot(GwTest.ReadRom(zip), art, Path.Combine(shots, $"{map.Source}-clock-1058.png"));
            var lit = Enumerable.Range(0, ever.Length).Where(i => ever[i]).ToList();
            var unmapped = lit.Where(i => !mapped.Contains(i)).ToList();
            // every segment the game lights (the lamp test after ACL, then the scripted play) must be mapped, and every picture
            // the map names must be in the package
            if (unmapped.Count > 0 || art.Missing.Count > 0) bad++;
            var dead = mapped.Where(i => i < ever.Length && !ever[i]).Order().ToList();
            Console.WriteLine($"{map.Source,-28} {Path.GetFileNameWithoutExtension(zip),-26} {"yes",-5} {lit.Count,4} {lit.Count - unmapped.Count,6} "
                + (unmapped.Count == 0 ? "-" : string.Join(" ", unmapped.Select(i => i + "=" + gw.SegmentName(i))))
                + (dead.Count == 0 ? "" : "  (mapped, not lit by the script: " + string.Join(" ", dead) + ")")
                + (art.Missing.Count == 0 ? "" : "  missing pictures: " + string.Join(" ", art.Missing))
                + FormattableString.Invariant($"  layers {art.LayerPixels / 1e6:F2} Mpx"));
        }
        Console.WriteLine(bad == 0 ? "mgw: ok" : $"mgw: {bad} map(s) failed (unbuildable or not checked, a lit segment unmapped, or a picture missing)");
        return bad;
    }

    /// <summary>A shot of the clock at 10:58 AM: Time at frame 100 (an SM510 game shows its lamp test until a key), then the clock
    /// left to run from 12:00 AM, 64 frames a second, so the hours' leading 1, both hour digits and the minutes all show.</summary>
    static void ClockShot(byte[] rom, GwArtwork art, string png)
    {
        var gw = new Gw { DiscardAudio = true };
        gw.Load(rom, art);
        const int TimeAt = 100, Frames = TimeAt + (((10 * 60) + 58) * 60 * 64) + 64;
        for (int f = 0; f < Frames; f++)
        {
            gw.Buttons = f is >= TimeAt and < TimeAt + 10 ? GwInputLayout.Time : 0u;
            gw.RunFrame();
        }
        if (gw.ArtworkHd is { } hd) NesCore.Display.PngWriter.Save(png, hd, art.HdPictureWidth, art.HdHeight);
        else NesCore.Display.PngWriter.Save(png, gw.FrameBuffer, art.Width, art.Height);
    }

    // ---------------------------------------------------------------- the black-box tool

    /// <summary>Runs a game and prints each frame where the set of lit segments changes (+n lit, -n off; lit = on for at least
    /// half the frame),
    /// under the held buttons ("Left@200-210", names as <see cref="GwInputLayout.Buttons"/> without spaces).</summary>
    static int Segments(string path, List<string> holds, List<string> lines, int frames, bool raw)
    {
        var gw = new Gw { DiscardAudio = true };
        gw.Load(GwTest.ReadRom(path));
        var spans = new List<(int Bit, int From, int To)>();
        foreach (string h in holds)
        {
            int at = h.IndexOf('@', StringComparison.Ordinal), dash = h.IndexOf('-', at + 1);
            string name = h[..at];
            int bit = Array.FindIndex(GwInputLayout.Buttons, b => string.Equals(b.Replace(" ", "", StringComparison.Ordinal), name, StringComparison.OrdinalIgnoreCase));
            if (bit < 0 || dash < 0) { Console.WriteLine("bad --hold " + h); return 1; }
            spans.Add((1 << bit, int.Parse(h[(at + 1)..dash], CultureInfo.InvariantCulture), int.Parse(h[(dash + 1)..], CultureInfo.InvariantCulture)));
        }
        var raws = new List<(int Line, int From, int To)>();
        foreach (string h in lines)
        {
            int at = h.IndexOf('@', StringComparison.Ordinal), dash = at < 0 ? -1 : h.IndexOf('-', at + 1);
            if (dash < 0 || !int.TryParse(h[..at], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int line) || line is > 31 and not (GwKeyMap.LineBa or GwKeyMap.LineBeta))
            { Console.WriteLine("bad --line " + h); return 1; }
            raws.Add((line, int.Parse(h[(at + 1)..dash], CultureInfo.InvariantCulture), int.Parse(h[(dash + 1)..], CultureInfo.InvariantCulture)));
        }
        if (raws.Count > 0)
        {
            // the core applies its button table every frame: the raw line takes the Action button's place in a copy of it
            if (raws.Any(r => r.Line != raws[0].Line)) { Console.WriteLine("--line: one line per run"); return 1; }
            var table = typeof(Gw).GetField("_keyLines", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (table?.GetValue(gw) is not byte[] keyLines || keyLines.Length < 9) { Console.WriteLine("--line: the core's button table is not found"); return 1; }
            var copy = (byte[])keyLines.Clone();
            copy[8] = (byte)raws[0].Line;
            table.SetValue(gw, copy);
        }
        var was = new bool[132];
        for (int f = 0; f < frames; f++)
        {
            uint b = 0;
            foreach (var (bit, from, to) in spans) if (f >= from && f < to) b |= (uint)bit;
            foreach (var (_, from, to) in raws)
                if (f >= from && f < to) b |= GwInputLayout.Action;
            gw.Buttons = b;
            gw.RunFrame();
            var lv = gw.SegmentLevels;
            var sb = new StringBuilder();
            for (int i = 0; i < lv.Length; i++)
            {
                bool on = lv[i] * 2 >= Gw.LcdSamplesPerFrame; // on for at least half the frame: the W shifts' passing states are not shown
                if (on != was[i]) sb.Append(CultureInfo.InvariantCulture, $" {(on ? '+' : '-')}{i}");
                was[i] = on;
            }
            if (sb.Length > 0) Console.WriteLine($"f{f}{(b != 0 ? $" [{b:X}]" : "")}:{sb}");
            if (raw)
            {
                var row = new StringBuilder(lv.Length);
                foreach (byte v in lv) row.Append((char)('0' + Math.Min((int)v, 9)));
                Console.WriteLine($"  L{f} {row}");
            }
        }
        Console.WriteLine("lit at the end: " + string.Join(" ", Enumerable.Range(0, gw.SegmentLevels.Length).Where(i => gw.SegmentLevels[i] * 2 >= Gw.LcdSamplesPerFrame)));
        return 0;
    }
}

/// <summary>A small bzip2 encoder for the tests' synthetic packages: one block, the 4-byte run stage, a sorted-rotations BWT,
/// MTF with RUNA / RUNB, and two equal-length Huffman tables (every code as long as the alphabet needs). Valid bzip2, not
/// compact.</summary>
static class TestBzip2
{
    /// <param name="crcXor">Changed into the block CRC and the stream CRC alike, so only the block's own check can see it.</param>
    public static byte[] Compress(byte[] data, uint crcXor = 0)
    {
        // the 4-byte run stage
        var rle = new List<byte>();
        for (int i = 0; i < data.Length;)
        {
            int run = 1;
            while (i + run < data.Length && data[i + run] == data[i] && run < 255 + 4) run++;
            if (run >= 4) { for (int k = 0; k < 4; k++) rle.Add(data[i]); rle.Add((byte)(run - 4)); }
            else for (int k = 0; k < run; k++) rle.Add(data[i]);
            i += run;
        }
        var block = rle.ToArray();
        int n = block.Length;
        if (n > 100000) throw new ArgumentException("test data too large for one block");
        var order = Enumerable.Range(0, n).ToArray();
        Array.Sort(order, (x, y) =>
        {
            for (int k = 0; k < n; k++)
            {
                int c = block[(x + k) % n].CompareTo(block[(y + k) % n]);
                if (c != 0) return c;
            }
            return 0;
        });
        int origPtr = Array.IndexOf(order, 0);
        var last = order.Select(s => block[(s + n - 1) % n]).ToArray();
        var used = new bool[256];
        foreach (byte b in block) used[b] = true;
        var unseqToSeq = new int[256];
        int inUse = 0;
        for (int i = 0; i < 256; i++) if (used[i]) unseqToSeq[i] = inUse++;
        int eob = inUse + 1, alpha = inUse + 2;
        var syms = new List<int>();
        var mtf = Enumerable.Range(0, inUse).ToList();
        int zeros = 0;
        void Flush()
        {
            int r = zeros;
            while (r > 0)
            {
                if ((r & 1) == 1) { syms.Add(0); r = (r - 1) / 2; }
                else { syms.Add(1); r = (r - 2) / 2; }
            }
            zeros = 0;
        }
        foreach (byte b in last)
        {
            int j = mtf.IndexOf(unseqToSeq[b]);
            if (j == 0) { zeros++; continue; }
            Flush();
            int v = mtf[j]; mtf.RemoveAt(j); mtf.Insert(0, v);
            syms.Add(j + 1);
        }
        Flush();
        syms.Add(eob);
        int len = 1;
        while ((1 << len) < alpha) len++;
        var w = new BitWriter();
        foreach (char ch in "BZh1") w.Put(8, ch);
        uint crc = Crc(data) ^ crcXor;
        w.Put(24, 0x314159); w.Put(24, 0x265359);
        w.Put(32, (int)crc);
        w.Put(1, 0);
        w.Put(24, origPtr);
        int ranges = 0;
        for (int i = 0; i < 16; i++) for (int j = 0; j < 16; j++) if (used[(i * 16) + j]) ranges |= 0x8000 >> i;
        w.Put(16, ranges);
        for (int i = 0; i < 16; i++)
        {
            if ((ranges & (0x8000 >> i)) == 0) continue;
            int bits = 0;
            for (int j = 0; j < 16; j++) if (used[(i * 16) + j]) bits |= 0x8000 >> j;
            w.Put(16, bits);
        }
        w.Put(3, 2);
        int selectors = (syms.Count + 49) / 50;
        w.Put(15, selectors);
        for (int i = 0; i < selectors; i++) w.Put(1, 0);
        for (int g = 0; g < 2; g++)
        {
            w.Put(5, len);
            for (int s = 0; s < alpha; s++) w.Put(1, 0);
        }
        foreach (int s in syms) w.Put(len, s);
        w.Put(24, 0x177245); w.Put(24, 0x385090);
        w.Put(32, (int)(((0u << 1) | (0u >> 31)) ^ crc));
        return w.ToArray();
    }

    static uint Crc(byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            c ^= (uint)b << 24;
            for (int k = 0; k < 8; k++) c = (c & 0x80000000u) != 0 ? (c << 1) ^ 0x04C11DB7u : c << 1;
        }
        return ~c;
    }

    sealed class BitWriter
    {
        readonly List<byte> _bytes = [];
        int _acc, _n;

        public void Put(int bits, int value)
        {
            for (int i = bits - 1; i >= 0; i--)
            {
                _acc = (_acc << 1) | ((value >> i) & 1);
                if (++_n == 8) { _bytes.Add((byte)_acc); _acc = 0; _n = 0; }
            }
        }

        public byte[] ToArray()
        {
            var b = new List<byte>(_bytes);
            if (_n > 0) b.Add((byte)(_acc << (8 - _n)));
            return [.. b];
        }
    }
}
