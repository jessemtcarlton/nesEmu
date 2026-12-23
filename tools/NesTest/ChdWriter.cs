using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using NesCore.Media;

/// <summary>
/// A small CHD v5 writer for tests only: CD CHDs from frames and track lines, written the way chdman's output was found to be
/// laid out (docs/cleanroom/CHD.md), so mediatest needs no chdman. It exercises every part of the reader: the compressed map
/// (a fixed 4-bit prefix code, runs, self references by number, "same" and "next"), uncompressed hunks, cdzl (deflate),
/// cdlz (a plain LZMA encoder of literals and one-byte repeats), cdfl (FLAC frames with verbatim, constant and fixed-predictor
/// subframes and Rice residuals), the sync / parity left out of mode 1 sectors, metadata and both SHA-1s; or an uncompressed
/// CHD with the plain map. During development its files were checked with "chdman verify" and "chdman extractcd".
/// </summary>
static class ChdWriter
{
    /// <summary>How a hunk is stored.</summary>
    public enum Store { Auto, None, CdZlib, CdLzma, CdFlac }

    const int Frame = ChdFile.CdFrameBytes, FramesPerHunk = 8, HunkBytes = Frame * FramesPerHunk;

    /// <summary>
    /// Writes a CD CHD of <paramref name="frames"/> (2448 bytes each, tracks already padded to four frames) and the CHT2 lines.
    /// <paramref name="store"/> picks each hunk's codec (by hunk number); identical hunks become self references unless
    /// <paramref name="uncompressed"/>, which writes the plain map and no codecs.
    /// </summary>
    public static byte[] Write(byte[] frames, string[] trackLines, Func<int, Store> store, bool uncompressed = false)
    {
        int hunks = (frames.Length + HunkBytes - 1) / HunkBytes;
        var logical = new byte[(long)hunks * HunkBytes];
        frames.CopyTo(logical, 0);
        long logicalBytes = frames.Length;
        using var o = new MemoryStream();
        o.Write(new byte[ChdFile.HeaderSize]);
        // metadata first, chained
        long metaStart = o.Position;
        var metaHashes = new List<byte[]>();
        for (int i = 0; i < trackLines.Length; i++)
        {
            var data = Encoding.ASCII.GetBytes(trackLines[i] + "\0");
            long next = i + 1 < trackLines.Length ? o.Position + 16 + data.Length : 0;
            var h = new byte[16];
            "CHT2"u8.CopyTo(h);
            h[4] = 1;
            h[5] = (byte)(data.Length >> 16); h[6] = (byte)(data.Length >> 8); h[7] = (byte)data.Length;
            BinaryPrimitives.WriteInt64BigEndian(h.AsSpan(8), next);
            o.Write(h); o.Write(data);
            var r = new byte[24];
            "CHT2"u8.CopyTo(r);
            SHA1.HashData(data, r.AsSpan(4));
            metaHashes.Add(r);
        }
        long mapOffset;
        if (uncompressed)
        {
            // the plain map: hunk offsets in hunks, so the hunks start on a hunk boundary
            mapOffset = o.Position;
            long first = (mapOffset + 4L * hunks + HunkBytes - 1) / HunkBytes;
            var map = new byte[4 * hunks];
            for (int i = 0; i < hunks; i++) BinaryPrimitives.WriteUInt32BigEndian(map.AsSpan(4 * i), (uint)(first + i));
            o.Write(map);
            o.SetLength(first * HunkBytes);
            o.Position = o.Length;
            o.Write(logical);
        }
        else
        {
            var kind = new int[hunks];
            var length = new int[hunks];
            var offset = new long[hunks];
            var crc = new ushort[hunks];
            long firstOffset = o.Position;
            for (int i = 0; i < hunks; i++)
            {
                var hunk = logical.AsSpan(i * HunkBytes, HunkBytes);
                crc[i] = ChdFile.Crc16(hunk);
                int same = -1;
                for (int j = 0; j < i && same < 0; j++) if (kind[j] != 5 && logical.AsSpan(j * HunkBytes, HunkBytes).SequenceEqual(hunk)) same = j;
                if (same >= 0) { kind[i] = 5; offset[i] = same; continue; }
                var s = store(i);
                if (s == Store.Auto) s = (Store)(1 + i % 4);
                byte[] packed = s switch
                {
                    Store.CdZlib => PackCd(hunk, lzma: false),
                    Store.CdLzma => PackCd(hunk, lzma: true),
                    Store.CdFlac => PackFlac(hunk),
                    _ => hunk.ToArray(),
                };
                kind[i] = s switch { Store.CdLzma => 0, Store.CdZlib => 1, Store.CdFlac => 2, _ => 4 };
                offset[i] = o.Position;
                length[i] = packed.Length;
                o.Write(packed);
            }
            mapOffset = o.Position;
            o.Write(Map(kind, length, offset, crc, firstOffset));
        }
        var dataSha = SHA1.HashData(logical.AsSpan(0, (int)logicalBytes));
        metaHashes.Sort((a, b) => a.AsSpan().SequenceCompareTo(b));
        var all = new byte[20 + 24 * metaHashes.Count];
        dataSha.CopyTo(all, 0);
        for (int i = 0; i < metaHashes.Count; i++) metaHashes[i].CopyTo(all, 20 + 24 * i);
        var file = o.ToArray();
        var hd = file.AsSpan(0, ChdFile.HeaderSize);
        "MComprHD"u8.CopyTo(hd);
        BinaryPrimitives.WriteUInt32BigEndian(hd[8..], ChdFile.HeaderSize);
        BinaryPrimitives.WriteUInt32BigEndian(hd[12..], 5);
        if (!uncompressed) { "cdlz"u8.CopyTo(hd[16..]); "cdzl"u8.CopyTo(hd[20..]); "cdfl"u8.CopyTo(hd[24..]); }
        BinaryPrimitives.WriteInt64BigEndian(hd[32..], logicalBytes);
        BinaryPrimitives.WriteInt64BigEndian(hd[40..], mapOffset);
        BinaryPrimitives.WriteInt64BigEndian(hd[48..], trackLines.Length > 0 ? metaStart : 0);
        BinaryPrimitives.WriteInt32BigEndian(hd[56..], HunkBytes);
        BinaryPrimitives.WriteInt32BigEndian(hd[60..], Frame);
        if (!uncompressed) { dataSha.CopyTo(hd[64..]); SHA1.HashData(all).CopyTo(hd[84..]); }
        return file;
    }

    /// <summary>
    /// The frames and track lines of a disc read from a cue sheet whose pregaps are all in its file (INDEX 00) and that has no
    /// POSTGAP, as chdman's createcd lays such a disc out: raw sectors, audio big-endian, tracks padded to four frames.
    /// </summary>
    public static (byte[] Frames, string[] Lines) FromDisc(CdImage disc)
    {
        var frames = new List<byte>();
        var lines = new List<string>();
        var sector = new byte[2352];
        foreach (var t in disc.Tracks)
        {
            int first = t.Start - t.Pregap, count = t.Pregap + t.Length;
            string type = t.Type == CdTrackType.Audio ? "AUDIO" : t.Type == CdTrackType.Mode1 ? "MODE1_RAW" : "MODE2_RAW";
            string pgType = t.Pregap > 0 ? "V" + (t.Type == CdTrackType.Audio ? "AUDIO" : type) : "MODE1";
            lines.Add($"TRACK:{t.Number} TYPE:{type} SUBTYPE:NONE FRAMES:{count} PREGAP:{t.Pregap} PGTYPE:{pgType} PGSUB:NONE POSTGAP:0");
            for (int i = 0; i < (count + 3) / 4 * 4; i++)
            {
                var f = new byte[Frame];
                if (i < count)
                {
                    disc.ReadRaw(first + i, sector);
                    sector.CopyTo(f, 0);
                    if (t.Type == CdTrackType.Audio) for (int j = 0; j < 2352; j += 2) (f[j], f[j + 1]) = (f[j + 1], f[j]);
                }
                frames.AddRange(f);
            }
        }
        return ([.. frames], [.. lines]);
    }

    /// <summary>The compressed map of the given hunks (kind, length, offset, CRC), with its CRC; the fuzzers splice such maps into
    /// a CHD to reach the reader's checks past the CRC.</summary>
    internal static byte[] Map(int[] kind, int[] length, long[] offset, ushort[] crc, long firstOffset)
    {
        int hunks = kind.Length;
        int lengthBits = Bits(length.Max()), selfBits = Bits((int)Math.Max(0, offset.Where((_, i) => kind[i] == 5).DefaultIfEmpty(0).Max()));
        var w = new BitWriter();
        // a complete code of sixteen 4-bit codes: symbol s is code s
        for (int s = 0; s < 16; s++) w.Write(4, 4);
        // the kinds, with "self" coded as "same as the last" or "the next one" where it can be; runs of three or more as a run
        var coded = new int[hunks];
        long lastSelf = 0;
        for (int i = 0; i < hunks; i++)
        {
            coded[i] = kind[i];
            if (kind[i] == 5)
            {
                if (offset[i] == lastSelf) coded[i] = 9;
                else if (offset[i] == lastSelf + 1) coded[i] = 10;
                lastSelf = offset[i];
            }
        }
        int last = 0;
        for (int i = 0; i < hunks;)
        {
            int run = 0;
            while (i + run < hunks && coded[i + run] == last && coded[i + run] < 5) run++;
            if (run >= 3)
            {
                run = Math.Min(run, 3 + 15);
                w.Write(7, 4); w.Write(run - 3, 4);
                i += run;
                continue;
            }
            w.Write(coded[i], 4);
            if (coded[i] < 5) last = coded[i];
            else last = coded[i]; // the run repeats whatever kind came last
            i++;
        }
        uint all = 0xFFFF;
        var e = new byte[12];
        for (int i = 0; i < hunks; i++)
        {
            int k = kind[i];
            if (k <= 3) { w.Write(length[i], lengthBits); w.Write(crc[i], 16); }
            else if (k == 4) w.Write(crc[i], 16);
            else if (coded[i] == 5) w.Write((int)offset[i], selfBits);
            Array.Clear(e);
            e[0] = (byte)k;
            int len = k <= 4 ? length[i] : 0;
            e[1] = (byte)(len >> 16); e[2] = (byte)(len >> 8); e[3] = (byte)len;
            for (int b = 0; b < 6; b++) e[4 + b] = (byte)(offset[i] >> (40 - 8 * b));
            if (k <= 4) { e[10] = (byte)(crc[i] >> 8); e[11] = (byte)crc[i]; }
            foreach (byte x in e) all = (all << 8 ^ Crc16Step((all >> 8 ^ x) & 0xFF)) & 0xFFFF;
        }
        var bits = w.ToArray();
        var m = new byte[16 + bits.Length];
        BinaryPrimitives.WriteUInt32BigEndian(m, (uint)bits.Length);
        BinaryPrimitives.WriteUInt16BigEndian(m.AsSpan(4), (ushort)(firstOffset >> 32));
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(6), (uint)firstOffset);
        BinaryPrimitives.WriteUInt16BigEndian(m.AsSpan(10), (ushort)all);
        m[12] = (byte)lengthBits; m[13] = (byte)selfBits; m[14] = 0;
        bits.CopyTo(m, 16);
        return m;
    }

    static uint Crc16Step(uint i)
    {
        uint c = i << 8;
        for (int k = 0; k < 8; k++) c = (c & 0x8000) != 0 ? c << 1 ^ 0x1021 : c << 1;
        return c & 0xFFFF;
    }

    static int Bits(int max)
    {
        int b = 0;
        while (max >> b != 0) b++;
        return b;
    }

    sealed class BitWriter
    {
        readonly List<bool> _bits = [];
        public int Count => _bits.Count;
        public void Write(int value, int bits)
        {
            for (int i = bits - 1; i >= 0; i--) _bits.Add((value >> i & 1) != 0);
        }
        public void Append(BitWriter other) => _bits.AddRange(other._bits);
        public byte[] ToArray()
        {
            var r = new byte[(_bits.Count + 7) / 8];
            for (int i = 0; i < _bits.Count; i++) if (_bits[i]) r[i >> 3] |= (byte)(0x80 >> (i & 7));
            return r;
        }
    }

    // a mode 1 sector whose sync and parity can be made again is stored without them, its bit set in the bitmap
    static byte[] PackCd(ReadOnlySpan<byte> hunk, bool lzma)
    {
        var sectors = new byte[FramesPerHunk * 2352];
        var sub = new byte[FramesPerHunk * 96];
        byte bitmap = 0;
        var test = new byte[2352];
        for (int f = 0; f < FramesPerHunk; f++)
        {
            var frame = hunk.Slice(f * Frame, Frame);
            frame[..2352].CopyTo(sectors.AsSpan(f * 2352));
            frame[2352..].CopyTo(sub.AsSpan(f * 96));
            if (frame[15] == 1)
            {
                frame[..2352].CopyTo(test);
                CdSectorEcc.Regenerate(test);
                if (test.AsSpan().SequenceEqual(frame[..2352]))
                {
                    bitmap |= (byte)(1 << f);
                    sectors.AsSpan(f * 2352, 12).Clear();
                    sectors.AsSpan(f * 2352 + 2076, 276).Clear();
                }
            }
        }
        var baseData = lzma ? Lzma(sectors) : Deflate(sectors);
        var subData = Deflate(sub);
        var r = new byte[3 + baseData.Length + subData.Length];
        r[0] = bitmap;
        r[1] = (byte)(baseData.Length >> 8); r[2] = (byte)baseData.Length;
        baseData.CopyTo(r, 3);
        subData.CopyTo(r, 3 + baseData.Length);
        return r;
    }

    static byte[] Deflate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true)) z.Write(data);
        return ms.ToArray();
    }

    // LZMA with lc 3, lp 0, pb 2: literals, and "short rep" (the byte one back again) for runs of a byte
    static byte[] Lzma(byte[] data)
    {
        var rc = new RangeEncoder();
        var isMatch = Probs(12 * 16);
        var isRep = Probs(12);
        var isRepG0 = Probs(12);
        var isRep0Long = Probs(12 * 16);
        var lit = Probs(0x300 << 3);
        int state = 0;
        for (int pos = 0; pos < data.Length; pos++)
        {
            int posState = pos & 3;
            if (pos > 0 && data[pos] == data[pos - 1])
            {
                rc.Bit(isMatch, (state << 4) + posState, 1);
                rc.Bit(isRep, state, 1);
                rc.Bit(isRepG0, state, 0);
                rc.Bit(isRep0Long, (state << 4) + posState, 0);
                state = state < 7 ? 9 : 11;
                continue;
            }
            rc.Bit(isMatch, (state << 4) + posState, 0);
            int prev = pos > 0 ? data[pos - 1] : 0;
            int litBase = 0x300 * (prev >> 5);
            int sym = 1, b = data[pos];
            if (state >= 7)
            {
                int match = data[pos - 1];
                int i = 7;
                for (; i >= 0; i--)
                {
                    int matchBit = match >> i & 1, bit = b >> i & 1;
                    rc.Bit(lit, litBase + ((1 + matchBit) << 8) + sym, bit);
                    sym = sym << 1 | bit;
                    if (matchBit != bit) { i--; break; }
                }
                for (; i >= 0; i--) { int bit = b >> i & 1; rc.Bit(lit, litBase + sym, bit); sym = sym << 1 | bit; }
            }
            else
            {
                for (int i = 7; i >= 0; i--) { int bit = b >> i & 1; rc.Bit(lit, litBase + sym, bit); sym = sym << 1 | bit; }
            }
            state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
        }
        return rc.Finish();
    }

    static ushort[] Probs(int n)
    {
        var p = new ushort[n];
        Array.Fill(p, (ushort)1024);
        return p;
    }

    sealed class RangeEncoder
    {
        readonly List<byte> _out = [];
        ulong _low;
        uint _range = 0xFFFFFFFF;
        byte _cache;
        long _cacheSize = 1;

        public void Bit(ushort[] probs, int i, int bit)
        {
            uint bound = (_range >> 11) * probs[i];
            if (bit == 0) { _range = bound; probs[i] += (ushort)((2048 - probs[i]) >> 5); }
            else { _low += bound; _range -= bound; probs[i] -= (ushort)(probs[i] >> 5); }
            while (_range < 1u << 24) { _range <<= 8; ShiftLow(); }
        }

        void ShiftLow()
        {
            if ((uint)_low < 0xFF000000u || (int)(_low >> 32) != 0)
            {
                byte carry = (byte)(_low >> 32);
                byte temp = _cache;
                do
                {
                    _out.Add((byte)(temp + carry));
                    temp = 0xFF;
                } while (--_cacheSize != 0);
                _cache = (byte)(_low >> 24);
            }
            _cacheSize++;
            _low = (_low & 0x00FFFFFF) << 8;
        }

        public byte[] Finish()
        {
            for (int i = 0; i < 5; i++) ShiftLow();
            return [.. _out];
        }
    }

    // FLAC: one frame per hunk (4704 samples of 16-bit stereo, read big-endian); per channel a constant subframe when every
    // sample is the same, else a fixed order 2 predictor with Rice residuals in 4 partitions, else verbatim if that is smaller
    static byte[] PackFlac(ReadOnlySpan<byte> hunk)
    {
        int samples = FramesPerHunk * 588;
        var ch = new int[2][];
        for (int c = 0; c < 2; c++) ch[c] = new int[samples];
        for (int i = 0; i < samples; i++)
        {
            int f = i / 588, o = f * Frame + (i % 588) * 4;
            ch[0][i] = (short)(hunk[o] << 8 | hunk[o + 1]);
            ch[1][i] = (short)(hunk[o + 2] << 8 | hunk[o + 3]);
        }
        var w = new BitWriter();
        w.Write(0x3FFE, 14); w.Write(0, 1); w.Write(0, 1); // sync, reserved, fixed block size
        w.Write(7, 4); w.Write(9, 4);                     // block size in 16 bits after the header, 44.1 kHz
        w.Write(1, 4); w.Write(4, 3); w.Write(0, 1);      // two independent channels, 16 bits
        w.Write(0, 8);                                    // frame number 0
        w.Write(samples - 1, 16);
        var head = w.ToArray();
        w.Write(Crc8(head), 8);
        for (int c = 0; c < 2; c++) Subframe(w, ch[c]);
        var bytes = w.ToArray();
        ushort crc = Crc16Flac(bytes);
        var frame = new byte[bytes.Length + 2];
        bytes.CopyTo(frame, 0);
        frame[^2] = (byte)(crc >> 8); frame[^1] = (byte)crc;
        var sub = new byte[FramesPerHunk * 96];
        for (int f = 0; f < FramesPerHunk; f++) hunk.Slice(f * Frame + 2352, 96).CopyTo(sub.AsSpan(f * 96));
        return [.. frame, .. Deflate(sub)];
    }

    static void Subframe(BitWriter w, int[] s)
    {
        if (s.All(v => v == s[0])) { w.Write(0, 1); w.Write(0, 6); w.Write(0, 1); w.Write(s[0] & 0xFFFF, 16); return; }
        int n = s.Length, parts = 4, per = n / parts;
        var res = new int[n];
        for (int i = 2; i < n; i++) res[i] = s[i] - (2 * s[i - 1] - s[i - 2]);
        var trial = new BitWriter();
        trial.Write(0, 1); trial.Write(8 + 2, 6); trial.Write(0, 1);
        trial.Write(s[0] & 0xFFFF, 16); trial.Write(s[1] & 0xFFFF, 16);
        trial.Write(1, 2); trial.Write(2, 4); // 5-bit parameters, partition order 2
        bool fits = true;
        for (int p = 0; p < parts && fits; p++)
        {
            int from = p == 0 ? 2 : p * per, to = (p + 1) * per;
            long sum = 0;
            for (int i = from; i < to; i++) sum += Zig(res[i]);
            int k = 0;
            while (k < 30 && (long)(to - from) << (k + 1) < sum) k++;
            trial.Write(k, 5);
            for (int i = from; i < to; i++)
            {
                uint v = Zig(res[i]);
                uint q = v >> k;
                if (q > 4000) { fits = false; break; }
                for (uint j = 0; j < q; j++) trial.Write(0, 1);
                trial.Write(1, 1);
                if (k > 0) trial.Write((int)(v & ((1u << k) - 1)), k);
            }
        }
        if (fits && trial.Count < 16 * n + 8) { w.Append(trial); return; }
        w.Write(0, 1); w.Write(1, 6); w.Write(0, 1);
        foreach (int v in s) w.Write(v & 0xFFFF, 16);
    }

    static uint Zig(int v) => (uint)(v << 1 ^ v >> 31);

    static int Crc8(byte[] d)
    {
        int c = 0;
        foreach (byte x in d)
        {
            c ^= x;
            for (int k = 0; k < 8; k++) c = (c & 0x80) != 0 ? (c << 1 ^ 7) & 0xFF : c << 1 & 0xFF;
        }
        return c;
    }

    static ushort Crc16Flac(byte[] d)
    {
        int c = 0;
        foreach (byte x in d)
        {
            c ^= x << 8;
            for (int k = 0; k < 8; k++) c = (c & 0x8000) != 0 ? (c << 1 ^ 0x8005) & 0xFFFF : c << 1 & 0xFFFF;
        }
        return (ushort)c;
    }
}
