using System.Buffers.Binary;
using AtariCore;
using NesCore.Media;
using NesCore.Systems;

/// <summary>The Atari 400/800/XL/XE: the test programs hello8 (a binary load file using CIO, SETVBV and the shadows) and boot8
/// (a boot disk reading a sector through DSKINV), a cassette boot, a cartridge, a track image with a missing sector, and the
/// shared determinism / rewind / run-ahead / netplay / movie checks.</summary>
static partial class CoreTest
{
    static string AtariFixture(string name) => Path.Combine("tools", "NesTest", "fixtures", "atari", name);

    /// <summary>hello8 as a binary load file: one segment at 2000h, then RUNAD.</summary>
    internal static byte[] Hello8()
    {
        var code = new Asm6502().Assemble(AtariFixture("hello8.s"), 0x2000, 0x200);
        var x = new List<byte> { 0xFF, 0xFF, 0x00, 0x20, 0xFF, 0x21 };
        x.AddRange(code);
        x.AddRange([0xE0, 0x02, 0xE1, 0x02, 0x00, 0x20]);
        return [.. x];
    }

    static readonly byte[] SectorFour = [.. "SECTOR FOUR READ OK!".Select(c => (byte)(c - 0x20))];

    /// <summary>A 720-sector single-density .atr with boot8 in sectors 1-3 and a message in sector 4.</summary>
    internal static byte[] Boot8Atr()
    {
        var boot = new Asm6502().Assemble(AtariFixture("boot8.s"), 0x0700, 384);
        var d = new byte[16 + 720 * 128];
        d[0] = 0x96; d[1] = 0x02;
        int para = 720 * 128 / 16;
        d[2] = (byte)para; d[3] = (byte)(para >> 8); d[4] = 128;
        boot.CopyTo(d, 16);
        SectorFour.CopyTo(d, 16 + 3 * 128);
        return d;
    }

    /// <summary>The same disk as a track image (.atx), with sector 5 missing (record not found).</summary>
    internal static byte[] Boot8Atx(byte[] atr)
    {
        var o = new List<byte>();
        void U16(int v) { o.Add((byte)v); o.Add((byte)(v >> 8)); }
        void U32(int v) { U16(v & 0xFFFF); U16(v >> 16); }
        o.AddRange("AT8X"u8.ToArray()); U16(1); U16(1); U16(0); U16(0); U32(0); U16(0); o.Add(0); o.Add(0); U32(0); U16(0); U16(0);
        U32(48); U32(0); o.AddRange(new byte[12]);
        for (int t = 0; t < 40; t++)
        {
            var secs = Enumerable.Range(1, 18).Where(s => t * 18 + s != 5).ToList();
            int listLen = 8 + secs.Count * 8, dataLen = 8 + secs.Count * 128;
            int recLen = 32 + listLen + dataLen + 8;
            U32(recLen); U16(0); U16(0);
            o.Add((byte)t); o.Add(0); U16(secs.Count); U16(0); U16(0); U32(0); U32(32); o.AddRange(new byte[8]);
            U32(listLen); o.Add(1); o.Add(0); U16(0);
            for (int i = 0; i < secs.Count; i++) { o.Add((byte)secs[i]); o.Add(0); U16(i * 1400); U32(32 + listLen + 8 + i * 128); }
            U32(dataLen); o.Add(0); o.Add(0); U16(0);
            foreach (int s in secs) o.AddRange(atr.AsSpan(16 + (t * 18 + s - 1) * 128, 128).ToArray());
            U32(0); U32(0);
        }
        var b = o.ToArray();
        b[32] = (byte)b.Length; b[33] = (byte)(b.Length >> 8); b[34] = (byte)(b.Length >> 16);
        return b;
    }

    /// <summary>A one-record boot tape: its code (at load + 6) sets 0682h to 42h and returns with carry clear.</summary>
    static byte[] BootCas()
    {
        var o = new List<byte>();
        void Chunk(string name, int aux, byte[] data)
        {
            o.AddRange(System.Text.Encoding.ASCII.GetBytes(name));
            o.Add((byte)data.Length); o.Add((byte)(data.Length >> 8)); o.Add((byte)aux); o.Add((byte)(aux >> 8));
            o.AddRange(data);
        }
        Chunk("FUJI", 0, []);
        var rec = new byte[132];
        rec[0] = 0x55; rec[1] = 0x55; rec[2] = 0xFC;
        byte[] code = [0, 1, 0x00, 0x07, 0x0C, 0x07, 0xA9, 0x42, 0x8D, 0x82, 0x06, 0x18, 0x60];
        code.CopyTo(rec, 3);
        Chunk("data", 20000, rec);
        return [.. o];
    }

    static Atari8 MakeAtari8(byte[] content, string name, Atari8Model model = Atari8Model.Xl)
    {
        var m = new Atari8(model) { SampleRate = 48000 };
        m.Load(name, content);
        return m;
    }

    static InputFrame Key8(int bit)
    {
        var f = new InputFrame();
        f[Atari8Keyboard.Offset + (bit >> 3)] |= (byte)(1 << (bit & 7));
        return f;
    }

    static void Run8(IConsoleCore c, int frames, InputFrame f = default)
    {
        for (int k = 0; k < frames; k++) { c.ApplyInput(f); c.RunFrame(); }
    }

    /// <summary>A refused state that names the other operating system leaves it alone (the switch is made only after the load has
    /// gone through), a good one switches, and a state with a brotli body that inflates to 64 MB is refused with a bounded allocation.</summary>
    static void Atari8Firmware()
    {
        const string sys = "Atari 8-bit";
        byte[] xex = Hello8();
        var fromBuiltIn = MakeAtari8(xex, "hello8.xex");
        Run8(fromBuiltIn, 20);
        byte[] good = fromBuiltIn.SaveState();
        var on = new Atari8(Atari8Model.Xl) { SampleRate = 48000, PreferOriginal = true };
        on.SetOriginals(Enumerable.Repeat((byte)0xEA, 0x4000).ToArray(), null); // a stand-in: never the real OS
        on.Load("hello8.xex", xex);
        Run8(on, 20);
        uint? want = on.BiosId;
        string got;
        try { on.LoadState(good[..^16]); got = "loaded"; } // cut short in its body: refused after the switch would have been made
        catch (InvalidDataException) { got = "refused"; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        Check(got == "refused" && on.BiosId == want && want != BiosIds.BuiltIn,
            $"{sys}: a refused state naming the built-in operating system leaves the original in use ({got}, BiosId {on.BiosId:X8} before {want:X8})");
        try { on.LoadState(good); Check(on.BiosId == BiosIds.BuiltIn, $"{sys}: a good state from the built-in operating system loads and switches to it"); }
        catch (Exception e) { Check(false, $"{sys}: a good state from the built-in operating system loads ({e.GetType().Name}: {e.Message})"); }

        using var bomb = new MemoryStream();
        bomb.Write(good, 0, 28);
        using (var z = new System.IO.Compression.BrotliStream(bomb, System.IO.Compression.CompressionLevel.Fastest, true))
        {
            var zeros = new byte[1 << 20];
            for (int i = 0; i < 64; i++) z.Write(zeros);
        }
        byte[] evil = bomb.ToArray();
        long before = GC.GetAllocatedBytesForCurrentThread();
        try { on.LoadState(evil); got = "loaded"; }
        catch (InvalidDataException) { got = "refused"; }
        catch (Exception e) { got = "threw " + e.GetType().Name; }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(got == "refused" && allocated < 64L << 20, $"{sys}: a 64 MB Brotli bomb in a {evil.Length >> 10} KB state is refused ({got}, {allocated >> 20} MB allocated)");
    }

    /// <summary>A disk the program has written all over (a 12 MB .atr, every block changed) is saved and loaded back: the state's limit is
    /// the console's own state plus the disk's overlay at worst, so the load takes what the save wrote, and the disk comes back as it was.</summary>
    static void Atari8LargeDisk()
    {
        const string sys = "Atari 8-bit";
        var atr = new byte[16 + (12 << 20)];
        atr[0] = 0x96; atr[1] = 0x02; atr[4] = 0x80; atr[6] = 0x0C; // an .atr header: 0xC0000 paragraphs (12 MB), 128-byte sectors
        var src = MakeAtari8(atr, "big.atr");
        var img = src.Media!.Set.Images[0];
        var pattern = new byte[MediaImage.BlockSize];
        for (int off = 0; off < img.Length; off += MediaImage.BlockSize)
        {
            Array.Fill(pattern, (byte)(off >> 8));
            img.Write(off, pattern.AsSpan(0, Math.Min(MediaImage.BlockSize, img.Length - off))); // the last block may be shorter
        }
        byte[] file;
        try { file = src.SaveState(); }
        catch (Exception e) { Check(false, $"{sys}: a state of a 12 MB disk written all over is saved ({e.GetType().Name}: {e.Message})"); return; }
        var dst = MakeAtari8(atr, "big.atr");
        string got;
        try { dst.LoadState(file); got = "loaded"; }
        catch (Exception e) { got = e.GetType().Name + ": " + e.Message; }
        bool same = got == "loaded" && dst.Media!.Set.Images[0].Data.AsSpan().SequenceEqual(img.Data);
        Check(same, $"{sys}: a state of a 12 MB disk written all over loads and the disk comes back as saved ({file.Length >> 10} KB compressed, {got})");
    }

    static void Atari8Core()
    {
        const string sys = "Atari 8-bit";
        byte[] xex = Hello8();
        Check(RomFiles.Detect(xex, "hello8.xex") == ConsoleSystem.Atari8Bit && RomFiles.Detect(Boot8Atr(), "boot8.atr") == ConsoleSystem.Atari8Bit,
            $"{sys}: .xex and .atr files are the computers'");

        IConsoleCore c = MakeAtari8(xex, "hello8.xex");
        var m = (Atari8)c;
        Run8(c, 120);
        Check(c.FrameWidth == 320 && c.FrameHeight == 240 && Math.Abs(c.FrameRate - 59.92) < 0.02, $"{sys}: {c.FrameWidth}x{c.FrameHeight}, {c.FrameRate:F3} fps");
        Check(m.Ram[0x604] == 1 && m.Ram[0x605] == 1, $"{sys}: CIO put a record to E: and opened K: (status {m.Ram[0x604]}, {m.Ram[0x605]})");
        int scr = m.Ram[0x58] | m.Ram[0x59] << 8;
        string screen = new([.. Enumerable.Range(0, 24 * 40).Select(i => (char)((m.Ram[scr + i] & 0x7F) is var v && v < 0x40 ? v + 0x20 : v - 0x40 + 0x40))]);
        Check(screen.Contains("BEAMRACER 8-BIT TEST", StringComparison.Ordinal), $"{sys}: the editor shows the program's line (screen at {scr:X4})");
        Check(m.Ram[0x601] >= 80, $"{sys}: the deferred vertical blank (SETVBV) runs every frame once the program is loaded ({m.Ram[0x601]} of 120)");
        var fb = c.FrameBuffer.Take(320 * 240).ToArray();
        int boxPixels = fb.Count(p => p == AtariPalettes.Ntsc16[0x46]);
        Check(boxPixels == 16 * 16, $"{sys}: GTIA draws player 0 ({boxPixels} pixels)");
        int x0 = m.Ram[0x600];
        var right = new InputFrame(); right[0] = 0x80;
        Run8(c, 10, right);
        Check(x0 == 100 && m.Ram[0x600] is >= 108 and <= 110, $"{sys}: the joystick (STICK0) moves the box ({x0} -> {m.Ram[0x600]})");
        Run8(c, 3, Key8(0x3F)); // A
        Run8(c, 3);
        Check(m.Ram[0x602] == 'A' && m.Ram[0x603] == 1, $"{sys}: the A key reaches K: as ATASCII 'A' with Caps on ({m.Ram[0x602]:X2}, {m.Ram[0x603]} keys)");
        var shiftOne = Key8(0x1F); shiftOne[Atari8Keyboard.Offset + 8] |= 1; // Shift + 1
        Run8(c, 3, shiftOne);
        Run8(c, 3);
        Check(m.Ram[0x602] == '!', $"{sys}: Shift+1 is '!' ({m.Ram[0x602]:X2})");
        var audio = new float[16384];
        c.ReadSamples(audio);
        float peak = 0;
        var fire = new InputFrame(); fire[0] = 1;
        for (int k = 0; k < 20; k++)
        {
            c.ApplyInput(fire); c.RunFrame();
            int got;
            while ((got = c.ReadSamples(audio)) > 0) for (int i = 0; i < got; i++) peak = Math.Max(peak, Math.Abs(audio[i]));
        }
        Check(peak > 0.03f, $"{sys}: the fire button sounds POKEY (peak {peak:F2})");
        var st = c.SaveState();
        uint h = c.StateHash();
        Run8(c, 30, right);
        c.LoadState(st);
        Check(c.StateHash() == h, $"{sys}: state file round trip");

        // a boot disk: sectors 1-3 at 0700h, then the program reads sector 4 through DSKINV
        var atr = Boot8Atr();
        var d = MakeAtari8(atr, "boot8.atr");
        Run8(d, 300);
        int dscr = d.Ram[0x58] | d.Ram[0x59] << 8;
        Check(d.Ram[0x681] == 1 && d.Ram[0x680] == 1 && d.Ram.AsSpan(dscr, 20).SequenceEqual(SectorFour),
            $"{sys}: an .atr boots and reads sector 4 through DSKINV (status {d.Ram[0x680]}, runs {d.Ram[0x681]})");
        var atx = Boot8Atx(atr);
        var dx = MakeAtari8(atx, "boot8.atx");
        Run8(dx, 300);
        Check(dx.Ram[0x681] == 1 && dx.Ram[0x680] == 1, $"{sys}: the same disk as an .atx boots (status {dx.Ram[0x680]})");
        var t = new AtxDiskProbe(atx);
        Check(t.Missing5 && t.Has4, $"{sys}: an .atx sector the track lacks reads as record not found (10h)");
        // two copies of sector 2 on track 0 at the same place: the first in the track's list is the copy the head reads (the copies'
        // bytes differ, so the choice shows; a read that takes the last of equals gives sector 3's bytes instead)
        var tie = Boot8Atx(atr);
        const int recT0 = 48, entry1 = recT0 + 40 + 1 * 8, entry2 = recT0 + 40 + 2 * 8; // the list: 40 bytes in, 8 a sector
        const int entry3 = recT0 + 40 + 3 * 8;
        tie[entry2] = 2;                                  // the third entry becomes a second copy of sector 2 ...
        Array.Copy(tie, entry3 + 4, tie, entry2 + 4, 4);  // ... with sector 4's bytes (the boot disk's sectors 2 and 3 are alike)
        tie[entry2 + 2] = tie[entry1 + 2]; tie[entry2 + 3] = tie[entry1 + 3]; // ... at the first copy's position
        var tieDisk = AtariDisk.Open(new NesCore.Media.MediaImage("tie", "tie.atx", tie))!;
        var tieBuf = new byte[128];
        var tieRead = tieDisk.Read(2, tieBuf, 0);
        Check(tieRead.Ok && tieBuf.AsSpan().SequenceEqual(atr.AsSpan(16 + 128, 128)),
            $"{sys}: of two copies of a sector at the same place, the first in the track's list is read");
        // a sector offset of FFFFFFC0h (-64 in 32 bits) is a record not found, not an exception out of RunFrame; a bounded
        // mutation loop over the track image (random 32-bit fields, anywhere) reads every sector without a throw
        var evil = Boot8Atx(atr);
        BinaryPrimitives.WriteUInt32LittleEndian(evil.AsSpan(112 + 4), 0xFFFFFFC0u);
        bool evilThrew = false;
        try { Run8(MakeAtari8(evil, "evil.atx"), 300); } catch (ArgumentOutOfRangeException) { evilThrew = true; }
        var evilDisk = AtariDisk.Open(new NesCore.Media.MediaImage("e", "e.atx", evil))!;
        Check(!evilThrew && !evilDisk.Read(4, new byte[128], 0).Ok, $"{sys}: an .atx sector offset of FFFFFFC0h is record not found");
        var rng = new Random(0x0A7C);
        int mutantFailures = 0;
        for (int k = 0; k < 300; k++)
        {
            var mut = (byte[])atx.Clone();
            for (int j = rng.Next(1, 5); j > 0; j--)
                BinaryPrimitives.WriteUInt32LittleEndian(mut.AsSpan(rng.Next(48, mut.Length - 4)), rng.Next(3) switch { 0 => 0xFFFFFFC0u, 1 => 0x80000000u, _ => (uint)rng.Next() });
            var md = AtariDisk.Open(new NesCore.Media.MediaImage("m", "m.atx", mut));
            if (md == null) continue;
            var buf = new byte[256];
            try { for (int s = 1; s <= md.SectorCount; s++) md.Read(s, buf.AsSpan(0, md.SizeOf(s)), k * 1000L); }
            catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException) { mutantFailures++; }
        }
        Check(mutantFailures == 0, $"{sys}: 300 mutated .atx track images read every sector without an exception ({mutantFailures} threw)");
        // the 130XE's banks and the 800's model boot the disk too
        var xe = MakeAtari8(atr, "boot8.atr", Atari8Model.Xe);
        Run8(xe, 300);
        var a800 = MakeAtari8(atr, "boot8.atr", Atari8Model.Atari800);
        Run8(a800, 300);
        Check(xe.Ram[0x681] == 1 && a800.Ram[0x681] == 1, $"{sys}: the 130XE and the 800 boot the disk ({xe.Ram[0x681]}, {a800.Ram[0x681]})");

        // a cassette boot
        var cas = MakeAtari8(BootCas(), "boot8.cas");
        Run8(cas, 200);
        Check(cas.Ram[0x682] == 0x42, $"{sys}: a .cas boot record loads and runs ({cas.Ram[0x682]:X2})");

        // an 8 KB cartridge (also when a set names it .atx): run at A000h
        var cart = new byte[0x2000];
        Array.Fill(cart, (byte)0xFF);
        byte[] cc = [0xA9, 0x55, 0x8D, 0x83, 0x06, 0x4C, 0x05, 0xA0, 0x60];
        cc.CopyTo(cart, 0);
        cart[0x1FFA] = 0x00; cart[0x1FFB] = 0xA0; cart[0x1FFC] = 0; cart[0x1FFD] = 4; cart[0x1FFE] = 0x08; cart[0x1FFF] = 0xA0;
        var cm = MakeAtari8(cart, "cart (Europe).atx");
        Run8(cm, 60);
        Check(cm.Cart?.Type == Atari8CartType.Standard8 && cm.Ram[0x683] == 0x55, $"{sys}: an 8 KB cartridge (named .atx) starts at A000h");

        // the media layer: the disk is the bay's
        Check(d.Media?.Image(Atari8.SlotDisk) != null, $"{sys}: the disk is in the media bay's drive 1");

        Func<IConsoleCore?> make = () => MakeAtari8(xex, "hello8.xex");
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
        Func<IConsoleCore?> makeDisk = () => MakeAtari8(atr, "boot8.atr");
        GbDeterminism(makeDisk, sys + " disk");
        GbRewind(makeDisk, sys + " disk");
    }

    /// <summary>Reads two sectors of a track image directly.</summary>
    sealed class AtxDiskProbe
    {
        public readonly bool Missing5, Has4;

        public AtxDiskProbe(byte[] atx)
        {
            var disk = AtariDisk.Open(new NesCore.Media.MediaImage("t", "t.atx", atx))!;
            var buf = new byte[128];
            var r5 = disk.Read(5, buf, 0);
            Missing5 = !r5.Ok && r5.Fdc == 0x10;
            var r4 = disk.Read(4, buf, 0);
            Has4 = r4.Ok && buf.AsSpan(0, 20).SequenceEqual(SectorFour);
        }
    }
}
