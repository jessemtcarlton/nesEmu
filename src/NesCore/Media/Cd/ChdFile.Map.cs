using System.Buffers.Binary;

namespace NesCore.Media;

/// <summary>
/// The hunk map. Uncompressed CHDs (no codecs) have four big-endian bytes a hunk: its offset in hunks, 0 for a hunk of zeros.
/// Compressed CHDs have a 16-byte header (the coded map's length, the first hunk's file offset in 48 bits, the CRC-16 of the
/// decoded map, the bit widths of the length, self-reference and parent fields) and a bit stream: a prefix code for the 16 hunk
/// kinds (code lengths of 4 bits, with a run escape), the kinds of all hunks (runs of the last kind coded by a count), then each
/// hunk's fields in order. How each part was found: docs/cleanroom/CHD.md, "The map".
/// </summary>
public sealed partial class ChdFile
{
    // the kinds a hunk can be, as the map's prefix code numbers them
    const int KindCodec0 = 0, KindNone = 4, KindSelf = 5, KindParent = 6, KindRunShort = 7, KindRunLong = 8, KindSelfSame = 9,
        KindSelfNext = 10, KindParentNext = 13, KindZero = 255;
    // 11-13: a parent's hunk at this hunk's place, at the last parent offset, or the one after it (parents are refused)
    // a compressed hunk's length may exceed the hunk by this much (the CD codecs' headers), no more
    const int MaxCodedSlack = 1024;

    // per hunk: the kind after decoding (codec 0-3, none, self, parent, or zero), the compressed length, the file offset (for a
    // self reference the hunk it repeats), the CRC-16 of the decoded hunk (and whether the map gave one)
    byte[] _kind = [];
    int[] _length = [];
    long[] _offset = [];
    ushort[] _crc = [];
    bool _hasCrc;

    void ReadMap()
    {
        int n = HunkCount;
        // nothing sized by the hunk count is allocated until the map that describes the hunks is known to fit the file: a
        // header can claim 16M hunks in a file of a few hundred bytes
        if (_codecs[0] == 0)
        {
            if (_mapOffset + 4L * n > _fileLength) throw new InvalidDataException("The CHD's hunk map is damaged.");
            _kind = new byte[n]; _length = new int[n]; _offset = new long[n]; _crc = new ushort[n];
            ReadPlainMap();
            return;
        }
        _hasCrc = true;
        var head = new byte[16];
        _s.Position = _mapOffset;
        _s.ReadExactly(head);
        long mapBytes = BinaryPrimitives.ReadUInt32BigEndian(head);
        long offset = (long)BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(4)) << 32 | BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(6));
        ushort mapCrc = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(10));
        int lengthBits = head[12], selfBits = head[13], parentBits = head[14];
        if (_mapOffset + 16 + mapBytes > _fileLength || mapBytes > 64L * n + 1024 || lengthBits > 31 || selfBits > 31 || parentBits > 47)
            throw new InvalidDataException("The CHD's hunk map is damaged.");
        // a hunk takes at least one bit of the map, and a run of up to 274 hunks at least three bits (the kind and two counts):
        // a map of mapBytes bytes describes at most about 731 hunks a byte. Refused before the hunk arrays are made.
        if (n > 736L * mapBytes) throw new InvalidDataException("The CHD's hunk map is damaged (more hunks than its map can hold).");
        var map = new byte[mapBytes];
        _s.ReadExactly(map);
        var bits = new BitReader(map);
        var code = PrefixCode.Read(bits, 16, 8);
        _kind = new byte[n];
        int last = KindCodec0;
        for (int h = 0; h < n;)
        {
            int kind = code.Next(bits);
            int run = kind switch
            {
                KindRunShort => 3 + code.Next(bits),
                KindRunLong => 3 + 16 + (code.Next(bits) << 4) + code.Next(bits),
                _ => 0,
            };
            if (kind is KindRunShort or KindRunLong)
            {
                if (run > n - h) throw new InvalidDataException("The CHD's hunk map is damaged.");
                _kind.AsSpan(h, run).Fill((byte)last);
                h += run;
            }
            else
            {
                // a parent's hunk (6, 11-13) needs the parent CHD, which is refused; nothing is read from a file that is not there
                if (kind is KindParent or 11 or 12 or KindParentNext)
                    throw new InvalidDataException("This CHD takes hunks from a parent CHD, which is not supported. Make a stand-alone CHD with \"chdman copy\".");
                if (kind > KindParentNext) throw new InvalidDataException("The CHD's hunk map is damaged.");
                _kind[h++] = (byte)kind;
                last = kind;
            }
        }
        _length = new int[n]; _offset = new long[n]; _crc = new ushort[n];
        long lastSelf = 0;
        var entry = new byte[12];
        uint crcAll = 0xFFFF;
        for (int h = 0; h < n; h++)
        {
            int kind = _kind[h];
            switch (kind)
            {
                case <= 3:
                    _length[h] = (int)bits.Read(lengthBits);
                    _crc[h] = (ushort)bits.Read(16);
                    _offset[h] = offset;
                    offset += _length[h];
                    // a hunk the codec could not make smaller is stored raw, so a compressed hunk is no bigger than a hunk: a longer
                    // length is a damaged map, and the codec's buffer is never made from it
                    if (_length[h] <= 0 || _length[h] > HunkBytes + MaxCodedSlack || _offset[h] + _length[h] > _fileLength || _codecs[kind] == 0)
                        throw new InvalidDataException($"The CHD's hunk map is damaged (hunk {h}).");
                    break;
                case KindNone:
                    _crc[h] = (ushort)bits.Read(16);
                    _length[h] = HunkBytes;
                    _offset[h] = offset;
                    offset += HunkBytes;
                    if (_offset[h] + HunkBytes > _fileLength) throw new InvalidDataException($"The CHD's hunk map is damaged (hunk {h}).");
                    break;
                case KindSelf or KindSelfSame or KindSelfNext:
                    lastSelf = kind == KindSelf ? bits.Read(selfBits) : kind == KindSelfNext ? lastSelf + 1 : lastSelf;
                    // a hunk repeats one before it: that keeps a damaged map from looping
                    if (lastSelf >= h) throw new InvalidDataException($"The CHD's hunk map is damaged (hunk {h}).");
                    _kind[h] = KindSelf;
                    _offset[h] = lastSelf;
                    break;
                default:
                    throw new InvalidDataException($"The CHD's hunk map is damaged (hunk {h}).");
            }
            // the CRC of the map covers each hunk as 12 bytes: kind, 24-bit length, 48-bit offset, CRC
            entry[0] = _kind[h];
            entry[1] = (byte)(_length[h] >> 16); entry[2] = (byte)(_length[h] >> 8); entry[3] = (byte)_length[h];
            if (_kind[h] == KindSelf || _kind[h] <= KindNone)
            {
                if (_kind[h] == KindSelf) entry.AsSpan(1, 3).Clear();
                for (int i = 0; i < 6; i++) entry[4 + i] = (byte)(_offset[h] >> (40 - 8 * i));
            }
            entry[10] = (byte)(_crc[h] >> 8); entry[11] = (byte)_crc[h];
            foreach (byte b in entry) crcAll = (crcAll << 8 ^ Crc16Table[(crcAll >> 8 ^ b) & 0xFF]) & 0xFFFF;
        }
        if (bits.Overrun || crcAll != mapCrc) throw new InvalidDataException("The CHD's hunk map is damaged (its CRC does not match).");
    }

    void ReadPlainMap()
    {
        var raw = new byte[4L * HunkCount];
        if (_mapOffset + raw.Length > _fileLength) throw new InvalidDataException("The CHD's hunk map is damaged.");
        _s.Position = _mapOffset;
        _s.ReadExactly(raw);
        for (int h = 0; h < HunkCount; h++)
        {
            long at = (long)BinaryPrimitives.ReadUInt32BigEndian(raw.AsSpan(4 * h)) * HunkBytes;
            if (at == 0) { _kind[h] = KindZero; continue; }
            if (at + HunkBytes > _fileLength) throw new InvalidDataException($"The CHD's hunk map is damaged (hunk {h}).");
            _kind[h] = KindNone;
            _offset[h] = at;
            _length[h] = HunkBytes;
        }
    }

    /// <summary>Reads bits most significant first; past the end it reads zeros and remembers that it did.</summary>
    sealed class BitReader(byte[] data)
    {
        long _bit;
        public bool Overrun { get; private set; }
        public long Read(int count)
        {
            long v = 0;
            for (int i = 0; i < count; i++)
            {
                long at = _bit >> 3;
                int b = 0;
                if (at < data.Length) b = data[at] >> (7 - (int)(_bit & 7)) & 1;
                else Overrun = true;
                v = v << 1 | (uint)b;
                _bit++;
            }
            return v;
        }
    }

    /// <summary>
    /// The map's prefix code: one code length per symbol, written in a fixed number of bits with an escape (a 1, then either 1
    /// for a literal length 1, or a length and a run count less 3), then codes given longest first: the longest codes are the
    /// lowest numbers, each shorter length starting where half the previous length's codes end.
    /// </summary>
    sealed class PrefixCode
    {
        readonly int _maxLength;
        readonly short[] _table; // indexed by the next maxLength bits: symbol << 5 | length, or -1

        PrefixCode(int maxLength, short[] table) { _maxLength = maxLength; _table = table; }

        public static PrefixCode Read(BitReader bits, int symbols, int maxLength)
        {
            int fieldBits = maxLength >= 16 ? 5 : maxLength >= 8 ? 4 : 3;
            var len = new int[symbols];
            for (int s = 0; s < symbols;)
            {
                int v = (int)bits.Read(fieldBits);
                if (v != 1) { len[s++] = v; continue; }
                v = (int)bits.Read(fieldBits);
                if (v == 1) { len[s++] = 1; continue; }
                int count = (int)bits.Read(fieldBits) + 3;
                if (count > symbols - s) throw new InvalidDataException("The CHD's hunk map is damaged (prefix code).");
                for (int i = 0; i < count; i++) len[s++] = v;
            }
            var counts = new int[33];
            foreach (int l in len)
            {
                if (l > maxLength) throw new InvalidDataException("The CHD's hunk map is damaged (prefix code).");
                counts[l]++;
            }
            var next = new int[33];
            int start = 0;
            for (int l = 32; l > 0; l--)
            {
                int after = (start + counts[l]) >> 1;
                next[l] = start;
                start = after;
            }
            var table = new short[1 << maxLength];
            Array.Fill(table, (short)-1);
            for (int s = 0; s < symbols; s++)
            {
                int l = len[s];
                if (l == 0) continue;
                int c = next[l]++;
                if (c >= 1 << l) throw new InvalidDataException("The CHD's hunk map is damaged (prefix code).");
                int first = c << (maxLength - l), span = 1 << (maxLength - l);
                for (int i = 0; i < span; i++)
                {
                    if (table[first + i] != -1) throw new InvalidDataException("The CHD's hunk map is damaged (prefix code).");
                    table[first + i] = (short)(s << 5 | l);
                }
            }
            return new PrefixCode(maxLength, table);
        }

        public int Next(BitReader bits)
        {
            // read bit by bit: codes are short and the map is read once
            int c = 0;
            for (int l = 1; l <= _maxLength; l++)
            {
                c = c << 1 | (int)bits.Read(1);
                short e = _table[c << (_maxLength - l)];
                if (e >= 0 && (e & 31) == l) return e >> 5;
                if (bits.Overrun) break;
            }
            throw new InvalidDataException("The CHD's hunk map is damaged (bad code).");
        }
    }
}
