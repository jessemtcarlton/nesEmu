using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using NesCore;

// familybasictest [--part unit|real] [--cart <rom|zip>] [--tape <wav|zip>] [--seconds n] [--shots dir] [--invert]
//   The Family BASIC keyboard and Data Recorder (FamilyKeyboard.cs, FamilyTape.cs): every key through the $4016/$4017 bus, the
//   PortInput key encoding, WAV parsing (each sample format, bad files refused), FSK decoding, record -> WAV -> play back, save
//   states with a tape. "real" boots the Family BASIC cartridge, types LOAD, plays a real tape (both read in memory, never
//   copied), types RUN and saves PNGs of the screen along the way.
static class FamilyBasicTest
{
    const string DefaultCart = @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Family BASIC (Japan) (v3.0).zip";
    const string DefaultTape = @"X:\Emulators\Roms\Nintendo - Family BASIC (Tapes)\Shounen Media 2 - Lode Runner World - Cassette Media (Japan) (Tape 1, Green) (Side A).zip";

    static int _fail;
    static void Check(string name, bool ok, string extra = "")
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} {extra}");
        if (!ok) _fail++;
    }

    public static int Run(string[] a)
    {
        string? part = null, shots = null;
        string cart = DefaultCart, tape = DefaultTape;
        int seconds = 240;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--part": part = a[++i]; break;
                case "--cart": cart = a[++i]; break;
                case "--tape": tape = a[++i]; break;
                case "--shots": shots = a[++i]; break;
                case "--seconds": seconds = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
            }
        }
        _fail = 0;
        if (part is null or "unit")
        {
            MatrixChecks();
            EncodingChecks();
            WavChecks();
            FskChecks();
            RecordChecks();
            StateChecks();
        }
        if (part is "real") RealTape(cart, tape, seconds, shots);
        Console.WriteLine(_fail == 0 ? "familybasictest: all passed" : $"familybasictest: {_fail} failure(s)");
        return _fail == 0 ? 0 : 1;
    }

    static Nes Build()
    {
        var rom = new byte[16 + 0x8000 + 0x2000];
        rom[0] = (byte)'N'; rom[1] = (byte)'E'; rom[2] = (byte)'S'; rom[3] = 0x1A; rom[4] = 2; rom[5] = 1;
        rom[16] = 0x4C; rom[17] = 0x00; rom[18] = 0x80; // JMP $8000
        for (int v = 0x7FFA; v <= 0x7FFF; v += 2) { rom[16 + v] = 0x00; rom[16 + v + 1] = 0x80; }
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, rom));
        nes.InputConfig = new InputConfig { Expansion = ExpansionDevice.FamilyBasicKeyboard };
        return nes;
    }

    // $4016 writes reach the expansion port at the next put cycle: keep each value for 2 cycles
    static void W(Nes n, byte v) { n.CpuWrite(0x4016, v); n.CpuRead(0); n.CpuRead(0); }
    static void Idle(Nes n, long cycles) { for (long i = 0; i < cycles; i++) n.CpuRead(0); }

    static PortInput Keys(params int[] codes)
    {
        var p = new PortInput();
        FamilyKeyboard.SetKeys(ref p, codes);
        return p;
    }

    /// <summary>Scans the whole matrix the way the wiki describes: $05 (first row), then per row $04 / read / $06 / read.
    /// Returns the 20 reads ($4017 bits 1-4) of rows 0-9.</summary>
    static byte[] Scan(Nes n)
    {
        var r = new byte[20];
        W(n, 0x05);
        for (int row = 0; row < 10; row++)
        {
            W(n, 0x04); r[row * 2] = (byte)(n.CpuRead(0x4017) & 0x1E);
            W(n, 0x06); r[row * 2 + 1] = (byte)(n.CpuRead(0x4017) & 0x1E);
        }
        return r;
    }

    static void MatrixChecks()
    {
        var nes = Build();
        nes.ApplyInput(default);
        var idle = Scan(nes);
        bool allUp = true;
        for (int i = 0; i < 20; i++) allUp &= idle[i] == 0x1E;
        Check("matrix: no key held reads $1E everywhere, the tenth row too", allUp);

        int bad = 0;
        string first = "";
        for (int code = 1; code <= FamilyKeyboard.KeyCount; code++)
        {
            nes.ApplyInput(Keys(code));
            var r = Scan(nes);
            var (row, col, bit) = FamilyKeyboard.Position(code);
            for (int i = 0; i < 20; i++)
            {
                byte want = i == row * 2 + col ? (byte)(0x1E & ~(1 << bit)) : (byte)0x1E;
                if (r[i] != want) { bad++; if (first.Length == 0) first = $"{FamilyKeyboard.KeyName(code)}: read {i} = {r[i]:X2}, want {want:X2}"; }
            }
        }
        Check("matrix: each of the 72 keys reads 0 on exactly its row, column and bit", bad == 0, first);

        // the wiki's table, spot checks by name: row, column, bit
        (string Key, int Row, int Col, int Bit)[] table =
        {
            ("]", 0, 0, 4), ("RETURN", 0, 0, 2), ("STOP", 0, 1, 4), ("KANA", 0, 1, 1), ("@", 1, 0, 2), ("_", 1, 1, 1),
            ("K", 2, 0, 4), ("0", 2, 1, 4), ("M", 3, 1, 1), ("H", 4, 0, 4), ("F", 5, 1, 1), ("A", 6, 0, 4), ("X", 6, 1, 1),
            ("CTR", 7, 0, 4), ("ESC", 7, 0, 2), ("LSHIFT", 7, 1, 1), ("GRPH", 7, 1, 2), ("LEFT", 8, 0, 4), ("CLR HOME", 8, 0, 1),
            ("INS", 8, 1, 4), ("SPACE", 8, 1, 2), ("DOWN", 8, 1, 1), ("¥", 0, 1, 3), ("F1", 7, 0, 1),
        };
        bool tableOk = true;
        foreach (var t in table) tableOk &= FamilyKeyboard.Position(FamilyKeyboard.Code(t.Key)) == (t.Row, t.Col, t.Bit);
        Check("matrix: key positions match the wiki's table", tableOk);

        // several keys at once, including two on one row and column
        nes.ApplyInput(Keys(FamilyKeyboard.Code("A"), FamilyKeyboard.Code("S"), FamilyKeyboard.Code("3"), FamilyKeyboard.Return));
        var m = Scan(nes);
        Check("matrix: A+S on row 6 column 0, 3 on column 1, RETURN on row 0", m[12] == (0x1E & ~0x10 & ~0x08) && m[13] == (0x1E & ~0x10) && m[0] == (0x1E & ~0x04));

        // after the tenth row the next advance wraps to the first row
        nes.ApplyInput(Keys(FamilyKeyboard.Code("]")));
        Scan(nes); // leaves the matrix on row 9, column 1
        W(nes, 0x04);
        Check("matrix: advancing from the tenth row wraps to row 0", (nes.CpuRead(0x4017) & 0x1E) == (0x1E & ~0x10));
        // $04 right after the reset ($05) does not advance; bit 0 resets even from the middle
        W(nes, 0x06); W(nes, 0x04); W(nes, 0x06); W(nes, 0x05); W(nes, 0x04);
        Check("matrix: reset returns to row 0 and the following $04 stays there", (nes.CpuRead(0x4017) & 0x1E) == (0x1E & ~0x10));
        // disabled: every bit reads 0
        W(nes, 0x00);
        Check("matrix: disabled ($4016 bit 2 = 0) reads 0", (nes.CpuRead(0x4017) & 0x1E) == 0);
        // only while the keyboard is plugged in
        nes.InputConfig = new InputConfig();
        nes.ApplyInput(Keys(FamilyKeyboard.Code("]")));
        W(nes, 0x05); W(nes, 0x04);
        Check("matrix: unplugged keyboard leaves $4017 D1-D4 alone", (nes.CpuRead(0x4017) & 0x1E) == 0);
    }

    static void EncodingChecks()
    {
        int[] seven = { 30, 1, 72, 59, 5, 44, 12 };
        var p = Keys(seven);
        p.Pad1 = 0x81; p.Pad2 = 0x42; p.Turbo = 0x05; p.Flags = PortInput.FlagMic;
        var q = PortInput.ReadFrom(p.ToBytes());
        Span<int> got = stackalloc int[FamilyKeyboard.MaxHeld];
        int n = FamilyKeyboard.ReadKeys(q, got);
        var set = got[..n].ToArray();
        Array.Sort(set);
        var want = (int[])seven.Clone();
        Array.Sort(want);
        Check("encoding: 7 keys survive the 12-byte round trip", set.AsSpan().SequenceEqual(want), string.Join(",", set));
        Check("encoding: pads 1/2, turbo and flags untouched", q.Pad1 == 0x81 && q.Pad2 == 0x42 && q.Turbo == 0x05 && q.Flags == PortInput.FlagMic);

        int[] many = { 70, 3, 9, FamilyKeyboard.LeftShift, 40, 2, 66, FamilyKeyboard.Ctr, 50, 1, 2 };
        var r1 = Keys(many);
        var shuffled = many.Reverse().ToArray();
        var r2 = Keys(shuffled);
        n = FamilyKeyboard.ReadKeys(r1, got);
        var kept = got[..n].ToArray();
        int[] expect = { FamilyKeyboard.Ctr, FamilyKeyboard.LeftShift, 1, 2, 3, 9, 40 };
        Check("encoding: past 7 keys the modifiers then the lowest codes are kept, in any order given",
            r1 == r2 && kept.AsSpan().SequenceEqual(expect), string.Join(",", kept));
        var bad = Keys(0, 73, 255, -1, 5, 5);
        n = FamilyKeyboard.ReadKeys(bad, got);
        Check("encoding: invalid and repeated codes are dropped", n == 1 && got[0] == 5);

        Check("key names: code <-> name for all 72", Enumerable.Range(1, 72).All(c => FamilyKeyboard.Code(FamilyKeyboard.KeyName(c)) == c)
            && FamilyKeyboard.Code("yen") == FamilyKeyboard.Yen && FamilyKeyboard.KeyName(0).Length == 0 && FamilyKeyboard.KeyName(73).Length == 0);
        Check("typing: letters, digits, shifted symbols", FamilyKeyboard.KeyForChar('l') == (FamilyKeyboard.Code("L"), false)
            && FamilyKeyboard.KeyForChar('"') == (FamilyKeyboard.Code("2"), true) && FamilyKeyboard.KeyForChar('\r') == (FamilyKeyboard.Return, false));

        // the hosts' sampler: with the keyboard plugged in, the key bytes come from SetFamilyKeys, not pads 3/4 or the devices
        var sampler = new InputSampler { Pad1 = 0x11, Pad3 = 0x44, Pad4 = 0x55, Paddle = 200, PowerPad = 0x123, AimX = 10, AimY = 20 };
        sampler.SetFamilyKeys([FamilyKeyboard.Code("B"), FamilyKeyboard.Return]);
        var off = sampler.Sample();
        sampler.FamilyKeyboard = true;
        var on = sampler.Sample();
        n = FamilyKeyboard.ReadKeys(on, got);
        var onKeys = got[..n].ToArray();
        Array.Sort(onKeys);
        Check("sampler: keyboard plugged in = the keys in their bytes, nothing else there", on.Pad1 == 0x11 && !on.Has(PortInput.FlagZapperAim)
            && onKeys.AsSpan().SequenceEqual(new[] { FamilyKeyboard.Return, FamilyKeyboard.Code("B") }.Order().ToArray()) && on.Pad3 == 0 && on.Pad4 == 0);
        Check("sampler: keyboard unplugged = the usual devices", off.Pad3 == 0x44 && off.Paddle == 200 && off.Has(PortInput.FlagZapperAim));

        // auto-select: the Family BASIC cartridges get the keyboard
        var fbNes = Build();
        var cart = fbNes.Cart!;
        cart.Crc = 0xB2530AFC;
        Check("auto-select: Family BASIC v3.0's CRC plugs the keyboard in", InputDb.Suggest(cart) is { Expansion: ExpansionDevice.FamilyBasicKeyboard });
        cart.Crc = 0x12345678; cart.PrgChrCrc = 0x12345678; cart.Path = "Family BASIC (Japan) (v9).nes";
        Check("auto-select: so does the name", InputDb.Suggest(cart) is { Expansion: ExpansionDevice.FamilyBasicKeyboard });
        Check("header: NES 2.0 expansion devices $20 / $23 = the keyboard", InputConfig.FromHeader(0x23) is { Expansion: ExpansionDevice.FamilyBasicKeyboard }
            && InputConfig.FromHeader(0x20) is { Expansion: ExpansionDevice.FamilyBasicKeyboard });

        // keys don't leak into the devices that normally own those bytes; pads 1/2 keep working
        var nes = Build();
        var k = Keys(FamilyKeyboard.Code("Q"), FamilyKeyboard.Code("W"), 3, 4, 5, 6, 7);
        k.Pad1 = 0xA5;
        nes.ApplyInput(k);
        nes.CpuWrite(0x4016, 1); nes.CpuRead(0); nes.CpuWrite(0x4016, 0); nes.CpuRead(0);
        uint pad = 0;
        for (int i = 0; i < 8; i++) pad |= (uint)(nes.CpuRead(0x4016) & 1) << i;
        Check("encoding: pad 1 reads normally with keys held; pads 3/4 stay empty", pad == 0xA5 && nes.Pads[2].Buttons == 0 && nes.Pads[3].Buttons == 0);
    }

    // ---- WAV ----

    static byte[] Wav(int format, int channels, int rate, int bits, Func<int, int, double> sample, int frames, bool extraChunk = false, bool extensible = false)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int bytesPer = bits / 8, block = bytesPer * channels;
        w.Write("RIFF"u8); w.Write(0); w.Write("WAVE"u8);
        if (extraChunk) { w.Write("LIST"u8); w.Write(5); w.Write("abcde"u8); w.Write((byte)0); } // odd size: padded
        w.Write("fmt "u8);
        w.Write(extensible ? 40 : 16);
        w.Write((short)(extensible ? 0xFFFE : format)); w.Write((short)channels); w.Write(rate); w.Write(rate * block); w.Write((short)block); w.Write((short)bits);
        if (extensible) { w.Write((short)22); w.Write((short)bits); w.Write(0); w.Write((short)format); w.Write(new byte[14]); }
        w.Write("data"u8); w.Write(frames * block);
        for (int f = 0; f < frames; f++)
            for (int c = 0; c < channels; c++)
            {
                double x = Math.Clamp(sample(f, c), -1, 1);
                switch (bits)
                {
                    case 8: w.Write((byte)Math.Round(128 + x * 127)); break;
                    case 16: w.Write((short)Math.Round(x * 32767)); break;
                    case 24: { int v = (int)Math.Round(x * 8388607); w.Write((byte)v); w.Write((byte)(v >> 8)); w.Write((byte)(v >> 16)); break; }
                    default: if (format == 3) w.Write((float)x); else w.Write((int)Math.Round(x * 2147483647.0)); break;
                }
            }
        w.Flush();
        var b = ms.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), b.Length - 8);
        return b;
    }

    static bool Bit(byte[] bits, long i) => (bits[i >> 3] >> (int)(i & 7) & 1) != 0;

    /// <summary>Lengths of the runs of equal levels (the first and last runs are cut by the ends, so callers skip them).</summary>
    static List<int> Runs(byte[] bits, long length)
    {
        var runs = new List<int>();
        if (length == 0) return runs;
        bool cur = Bit(bits, 0);
        int run = 0;
        for (long i = 0; i < length; i++)
        {
            bool b = Bit(bits, i);
            if (b != cur) { runs.Add(run); run = 0; cur = b; }
            run++;
        }
        runs.Add(run);
        return runs;
    }

    static void WavChecks()
    {
        // a 1 kHz square wave in every supported shape: decoded at 32 kHz the half periods are 16 samples (+-1)
        (string Name, int Format, int Ch, int Rate, int Bits, bool Extra, bool Ext)[] kinds =
        {
            ("8-bit mono 32 kHz", 1, 1, 32000, 8, false, false), ("16-bit stereo 44.1 kHz", 1, 2, 44100, 16, true, false),
            ("24-bit mono 22.05 kHz", 1, 1, 22050, 24, false, false), ("32-bit int mono 48 kHz", 1, 1, 48000, 32, false, false),
            ("float stereo 48 kHz", 3, 2, 48000, 32, false, false), ("extensible 16-bit mono 96 kHz", 1, 1, 96000, 16, false, true),
        };
        foreach (var k in kinds)
        {
            int rate = k.Rate;
            var wav = Wav(k.Format, k.Ch, rate, k.Bits, (f, _) => (f * 2000L / rate & 1) == 0 ? 0.6 : -0.6, rate / 2, k.Extra, k.Ext);
            var (bits, len) = FamilyTape.DecodeWav(new MemoryStream(wav));
            var runs = Runs(bits, len);
            bool ok = Math.Abs(len - 16000) <= 1 && runs.Count > 900 && runs.Skip(1).SkipLast(1).All(r => r is >= 15 and <= 17);
            Check($"wav: {k.Name}", ok, $"(len {len}, {runs.Count} runs)");
        }
        // a non-seekable stream decodes the same
        var plain = Wav(1, 1, 32000, 8, (f, _) => (f / 7 & 1) == 0 ? 0.5 : -0.5, 4000, extraChunk: true);
        var a1 = FamilyTape.DecodeWav(new MemoryStream(plain));
        var a2 = FamilyTape.DecodeWav(new ForwardOnly(plain));
        Check("wav: forward-only stream decodes identically", a1.Length == a2.Length && a1.Bits.AsSpan().SequenceEqual(a2.Bits));

        var good = Wav(1, 1, 32000, 16, (f, _) => 0, 100);
        byte[] Mod(Action<byte[]> m) { var b = (byte[])good.Clone(); m(b); return b; }
        (string Name, byte[] Data)[] bad =
        {
            ("empty", []),
            ("not RIFF", Mod(b => b[0] = (byte)'X')),
            ("not WAVE", Mod(b => b[8] = (byte)'X')),
            ("ADPCM", Mod(b => b[20] = 2)),
            ("16-bit float", Mod(b => b[20] = 3)),
            ("zero channels", Mod(b => b[22] = 0)),
            ("rate 0", Mod(b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(24), 0))),
            ("block align mismatch", Mod(b => b[32] = 7)),
            ("no data chunk", good[..36]),
            ("fmt cut short", good[..30]),
            ("fmt size huge", Mod(b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), 1 << 30))),
            ("no samples", Mod(b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(40), 1))),
            ("data before fmt", [.. "RIFF"u8, 0, 0, 0, 0, .. "WAVE"u8, .. "data"u8, 4, 0, 0, 0, 1, 2, 3, 4]),
        };
        foreach (var (name, data) in bad)
        {
            string how;
            try { FamilyTape.DecodeWav(new MemoryStream(data)); how = "accepted"; }
            catch (InvalidDataException) { how = "refused"; }
            catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException or EndOfStreamException) { how = e.GetType().Name; }
            Check($"wav: bad file refused ({name})", how == "refused", how);
        }
    }

    /// <summary>A stream that can't seek (as a zip entry's).</summary>
    sealed class ForwardOnly(byte[] data) : Stream
    {
        int _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = Math.Min(Math.Min(count, 333), data.Length - _pos);
            Array.Copy(data, _pos, buffer, offset, n);
            _pos += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    static void FskChecks()
    {
        // Kansas City style FSK as a cassette would give it back: 0 = one cycle of 1200 Hz, 1 = two cycles of 2400 Hz, as
        // sine waves with a DC offset, some hiss and a fading level, at 44.1 kHz 16-bit
        var rng = new Random(1234);
        var data = new bool[400];
        for (int i = 0; i < data.Length; i++) data[i] = rng.Next(2) == 1;
        const int rate = 44100;
        var samples = new List<double>();
        for (int i = 0; i < 2000; i++) samples.Add(0); // lead-in silence
        const int n = 37; // samples per bit: one cycle of the low tone (~1192 Hz) or two of the high one
        foreach (bool b in data)
        {
            int cycles = b ? 2 : 1;
            for (int k = 0; k < n; k++)
            {
                double phase = 2 * Math.PI * cycles * (k + 0.5) / n;
                double amp = 0.4 - 0.25 * samples.Count / (rate * 0.4);
                samples.Add(Math.Sin(phase) * Math.Max(amp, 0.08) + 0.05 + (rng.NextDouble() - 0.5) * 0.01);
            }
        }
        var noise = new Random(99);
        var wav = Wav(1, 1, rate, 16, (f, _) => f < samples.Count ? samples[f] : (noise.NextDouble() - 0.5) * 0.004, samples.Count + 2000);
        var (bits, len) = FamilyTape.DecodeWav(new MemoryStream(wav));
        // demodulate: half periods of 1200 Hz are ~13.3 samples at 32 kHz, of 2400 Hz ~6.7; two short = a 1, one long = a 0
        var runs = Runs(bits, len);
        var outBits = new List<bool>();
        int r = 1; // skip the lead-in run
        while (r + 1 < runs.Count && outBits.Count < data.Length)
        {
            int a = runs[r] + runs[r + 1];
            if (a > 20) { outBits.Add(false); r += 2; }
            else if (r + 3 < runs.Count) { outBits.Add(true); r += 4; }
            else break;
        }
        int errors = 0;
        for (int i = 0; i < data.Length; i++) if (i >= outBits.Count || outBits[i] != data[i]) errors++;
        Check("fsk: a synthetic 1200/2400 Hz tape decodes to the same bits", errors == 0, $"({errors} errors in {data.Length})");
        // silence after the data must not toggle the level
        long tail = (long)(samples.Count * 32000.0 / rate) + 100;
        int toggles = 0;
        for (long i = tail + 1; i < len; i++) if (Bit(bits, i) != Bit(bits, i - 1)) toggles++;
        Check("fsk: hiss in the silence after the data doesn't toggle the level", toggles == 0, $"({toggles})");
    }

    static void RecordChecks()
    {
        var nes = Build();
        nes.ApplyInput(default);
        var rng = new Random(7);
        var durations = new int[200];
        for (int i = 0; i < durations.Length; i++) durations[i] = 600 + rng.Next(3000);
        nes.Tape.StartRecording();
        long start = nes.CycleCount;
        var levels = new List<(long At, bool Level)>();
        bool lvl = false;
        foreach (int d in durations)
        {
            lvl = !lvl;
            nes.CpuWrite(0x4016, (byte)(0x04 | (lvl ? 1 : 0))); // keyboard enabled, OUT0 = the bit to tape
            levels.Add((nes.CycleCount - start, lvl));
            Idle(nes, d);
        }
        nes.Tape.StopRecording();
        var (rec, recLen) = nes.Tape.TakeRecording();
        int edges = Runs(rec, recLen).Count - 1;
        Check("record: each $4016 bit 0 change is an edge", edges == durations.Length - 1 || edges == durations.Length, $"({edges} edges)");

        var ms = new MemoryStream();
        nes.Tape.SaveWav(ms);
        var wav = ms.ToArray();
        Check("record: WAV is 32 kHz 8-bit mono", wav.Length >= 44 && BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)) == 32000
            && BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34)) == 8 && BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)) == 1);
        var (back, backLen) = FamilyTape.DecodeWav(new MemoryStream(wav));
        bool same = backLen == recLen;
        for (long i = 0; same && i < recLen; i++) same = Bit(back, i) == Bit(rec, i);
        Check("record: SaveWav -> DecodeWav gives the same level stream", same, $"({recLen} / {backLen} samples)");

        // play it back: the level read at each segment's middle is the level written then
        var nes2 = Build();
        nes2.ApplyInput(default);
        nes2.Tape.LoadWav(new MemoryStream(wav), "recorded");
        W(nes2, 0x04);
        nes2.Tape.Play();
        long t0 = nes2.CycleCount;
        int wrong = 0;
        for (int i = 0; i < levels.Count; i++)
        {
            long mid = levels[i].At + durations[i] / 2;
            Idle(nes2, mid - (nes2.CycleCount - t0));
            bool got = (nes2.CpuRead(0x4016) & 0x02) != 0;
            if (got != levels[i].Level) wrong++;
        }
        Check("play: $4016 bit 1 gives back what $4016 bit 0 recorded", wrong == 0, $"({wrong} of {levels.Count} wrong)");

        // with the keyboard disabled the tape reads 0
        nes2.Tape.Rewind();
        W(nes2, 0x00);
        int ones = 0;
        for (int i = 0; i < 2000; i++) { ones += nes2.CpuRead(0x4016) >> 1 & 1; Idle(nes2, 20); }
        Check("play: $4016 bit 2 = 0 forces the tape input to 0", ones == 0);
        nes2.Tape.Stop();
        W(nes2, 0x04);
        double p1 = nes2.Tape.PositionSeconds;
        Idle(nes2, 50000);
        Check("play: Stop holds the position", nes2.Tape.PositionSeconds == p1 && (nes2.CpuRead(0x4016) & 2) == 0);
    }

    static void StateChecks()
    {
        var bits = new byte[32000 / 8 * 3];
        new Random(3).NextBytes(bits);
        var nes = Build();
        nes.ApplyInput(default);
        nes.Tape.Insert(bits, bits.Length * 8L, "random");
        W(nes, 0x04);
        nes.Tape.Play();
        Idle(nes, 300000);
        var st = nes.SaveState();
        string Sample(Nes n)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 400; i++) { sb.Append((n.CpuRead(0x4016) & 2) != 0 ? '1' : '0'); Idle(n, 37); }
            return sb.ToString();
        }
        string a = Sample(nes);
        double pos = nes.Tape.PositionSeconds;
        Idle(nes, 200000);
        nes.LoadState(st);
        string b = Sample(nes);
        Check("state: the tape position and play state come back with a state", a == b && a.Contains('1') && a.Contains('0') && nes.Tape.Playing);
        Check("state: position continues from the state", Math.Abs(nes.Tape.PositionSeconds - pos) < 1e-9);

        // a state saved with this tape on a console with another tape: silence, flagged
        var other = Build();
        other.ApplyInput(default);
        var bits2 = (byte[])bits.Clone(); bits2[5] ^= 1;
        other.Tape.Insert(bits2, bits2.Length * 8L, "other");
        other.LoadState(st);
        W(other, 0x04);
        string c = Sample(other);
        Check("state: another tape inserted reads silence and reports the mismatch", other.Tape.Mismatch && !c.Contains('1'));
        other.Tape.Insert(bits, bits.Length * 8L, "random");
        other.LoadState(st);
        Check("state: the same tape inserted plays on", !other.Tape.Mismatch && Sample(other) == a);
        var none = Build();
        none.ApplyInput(default);
        none.LoadState(st);
        W(none, 0x04);
        Check("state: no tape inserted reads silence", none.Tape.Mismatch && !Sample(none).Contains('1'));

        // power cycling keeps the deck running from the same place
        double before = nes.Tape.PositionSeconds;
        nes.PowerOn();
        Check("power: the position survives the cycle counter reset", nes.Tape.PositionSeconds - before is >= 0 and < 1e-3 && nes.Tape.Playing);
        // determinism: the same state twice gives the same bytes
        var s1 = nes.SaveState(); nes.LoadState(s1); var s2 = nes.SaveState();
        Check("state: save -> load -> save is identical", s1.AsSpan().SequenceEqual(s2));
        // the keyboard row/column/enable are state too
        nes.ApplyInput(Keys(FamilyKeyboard.Code("K")));
        W(nes, 0x05); W(nes, 0x04); W(nes, 0x06); W(nes, 0x04); W(nes, 0x06); W(nes, 0x04); // row 2, column 0
        var ks = nes.SaveState();
        W(nes, 0x05);
        nes.LoadState(ks);
        Check("state: keyboard row and column restored", (nes.CpuRead(0x4017) & 0x1E) == (0x1E & ~0x10));
    }

    // ---- black-box run with the real cartridge and a real tape ----

    static byte[] ReadZipEntry(string path, Func<string, bool> pick, out string entryName)
    {
        entryName = Path.GetFileName(path);
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return File.ReadAllBytes(path);
        using var zip = ZipFile.OpenRead(path);
        var e = zip.Entries.First(x => pick(x.Name));
        entryName = e.Name;
        return ZipLimits.ReadAll(e, 1 << 30);
    }

    static void RealTape(string cartPath, string tapePath, int seconds, string? shots)
    {
        if (!File.Exists(cartPath) || !File.Exists(tapePath)) { Console.WriteLine($"skip real: {cartPath} or {tapePath} not found"); return; }
        if (shots != null) Directory.CreateDirectory(shots);
        var rom = ReadZipEntry(cartPath, n => n.EndsWith(".nes", StringComparison.OrdinalIgnoreCase), out string romName);
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, rom));
        nes.InputConfig = new InputConfig { Expansion = ExpansionDevice.FamilyBasicKeyboard };
        Console.WriteLine($"cart {romName} CRC {Cartridge.Crc32Of(rom.AsSpan(16)):X8} (whole file {Cartridge.Crc32Of(rom):X8})");

        var wavBytes = ReadZipEntry(tapePath, n => n.EndsWith(".wav", StringComparison.OrdinalIgnoreCase), out string tapeName);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        nes.Tape.LoadWav(new MemoryStream(wavBytes), tapeName);
        var (tb, tl) = FamilyTape.DecodeWav(new MemoryStream(wavBytes));
        wavBytes = [];
        Console.WriteLine($"tape {tapeName}: {nes.Tape.LengthSeconds:F1} s, {Runs(tb, tl).Count} runs, decoded in {sw.ElapsedMilliseconds} ms, CRC {nes.Tape.Crc:X8}");

        int frame = 0;
        void Frames(int n, PortInput p) { for (int i = 0; i < n; i++) { nes.ApplyInput(p); nes.RunFrame(); frame++; } }
        void Shot(string name)
        {
            if (shots == null) return;
            string f = Path.Combine(shots, name + ".png");
            PaletteTest.WritePng(nes.Ppu.FrameBuffer, 256, 240, f);
            Console.WriteLine($"  shot {f} (frame {frame}, tape {nes.Tape.PositionSeconds:F1} s)");
        }
        void Type(string text)
        {
            foreach (char ch in text)
            {
                var (code, shift) = FamilyKeyboard.KeyForChar(ch);
                if (code == 0) continue;
                Frames(4, shift ? Keys(code, FamilyKeyboard.LeftShift) : Keys(code));
                Frames(4, default);
            }
        }

        Frames(240, default);
        Shot("01-boot");
        // V3 starts on a title screen; RETURN (twice, harmless at the BASIC prompt) gets to BASIC
        Type("\r");
        Frames(120, default);
        Shot("02-after-return");
        Type("\r");
        Frames(60, default);
        Shot("03-prompt");
        Type("LOAD\r");
        Frames(30, default);
        nes.Tape.Play();
        Shot("04-load-typed");
        int fps = 60;
        for (int s = 0; s < seconds; s += 15)
        {
            Frames(15 * fps, default);
            Shot($"05-loading-{s + 15:D3}s");
            if (nes.Tape.PositionSeconds >= nes.Tape.LengthSeconds) break;
        }
        nes.Tape.Stop();
        Frames(60, default);
        Shot("06-loaded");
        Type("RUN\r");
        Frames(fps * 10, default);
        Shot("07-run");
        Frames(fps * 10, default);
        Shot("08-run-later");
    }
}
