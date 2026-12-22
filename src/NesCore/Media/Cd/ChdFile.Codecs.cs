using System.IO.Compression;

namespace NesCore.Media;

/// <summary>
/// The codecs. zlib: the hunk as raw deflate. lzma: the hunk as raw LZMA (lc 3, lp 0, pb 2, no header). The CD codecs work on a
/// hunk of 2448-byte frames: cdzl and cdlz start with a bitmap (a bit a frame, least significant first: the frame's sync and
/// P / Q parity were left out and are made again), the compressed length of the sector part (2 bytes, 3 when a hunk is 64 KB
/// or more), the sectors' 2352 bytes each compressed with deflate or LZMA, then the frames' 96 subcode bytes each with deflate.
/// cdfl has no header: FLAC frames of 16-bit stereo for the sector part (the samples big-endian, as a CHD keeps CD audio), then
/// the subcode with deflate. Found by decoding chdman's output (docs/cleanroom/CHD.md, "Codecs").
/// </summary>
public sealed partial class ChdFile
{
    const uint CodecZlib = 0x7A6C6962, CodecLzma = 0x6C7A6D61, CodecCdZlib = 0x63647A6C, CodecCdLzma = 0x63646C7A, CodecCdFlac = 0x6364666C;
    /// <summary>A CD frame in a CHD: the 2352-byte sector and 96 bytes of subcode.</summary>
    public const int CdFrameBytes = 2448;
    const int SectorBytes = 2352, SubcodeBytes = 96;

    byte[] _compressed = [];
    byte[] _sectors = [];
    byte[] _subcode = [];
    LzmaDecoder? _lzma;
    FlacDecoder? _flac;

    static bool IsKnownCodec(uint c) => c is CodecZlib or CodecLzma or CodecCdZlib or CodecCdLzma or CodecCdFlac;

    void Decode(int index, byte[] dest)
    {
        int kind = _kind[index];
        switch (kind)
        {
            case KindZero: Array.Clear(dest); return;
            case KindSelf:
            {
                // follow the references back (each points to an earlier hunk) and decode the hunk that holds the data here
                int from = index;
                while (_kind[from] == KindSelf) from = (int)_offset[from];
                int slot = Array.IndexOf(_cacheHunk, from);
                if (slot >= 0) _cache[slot].CopyTo(dest, 0);
                else Decode(from, dest);
                return;
            }
            case KindParent: throw new InvalidDataException("This CHD needs its parent CHD; parent CHDs are not supported.");
        }
        int length = _length[index];
        if (_compressed.Length < length) _compressed = new byte[length];
        _s.Position = _offset[index];
        _s.ReadExactly(_compressed, 0, length);
        if (kind == KindNone) Buffer.BlockCopy(_compressed, 0, dest, 0, HunkBytes);
        else
        {
            bool ok = _codecs[kind] switch
            {
                CodecZlib => Inflate(_compressed, 0, length, dest),
                CodecLzma => (_lzma ??= new LzmaDecoder()).Decode(_compressed, 0, length, dest),
                CodecCdZlib or CodecCdLzma => DecodeCd(_codecs[kind] == CodecCdLzma, length, dest),
                CodecCdFlac => DecodeCdFlac(length, dest),
                _ => false,
            };
            if (!ok) throw new InvalidDataException($"Hunk {index} of the CHD is damaged (it does not decode).");
        }
        if (_hasCrc && Crc16(dest) != _crc[index]) throw new InvalidDataException($"Hunk {index} of the CHD is damaged (its CRC does not match).");
    }

    static bool Inflate(byte[] src, int offset, int count, Span<byte> dest)
    {
        if (count < 0 || offset < 0 || offset + count > src.Length) return false;
        try
        {
            using var z = new DeflateStream(new MemoryStream(src, offset, count, false), CompressionMode.Decompress);
            z.ReadExactly(dest);
            return true;
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { return false; }
    }

    int Frames => HunkBytes / CdFrameBytes;

    bool PrepareCd()
    {
        if (UnitBytes != CdFrameBytes || HunkBytes % CdFrameBytes != 0) return false;
        int frames = Frames;
        if (_sectors.Length < frames * SectorBytes) { _sectors = new byte[frames * SectorBytes]; _subcode = new byte[frames * SubcodeBytes]; }
        return true;
    }

    bool DecodeCd(bool lzma, int length, byte[] dest)
    {
        if (!PrepareCd()) return false;
        int frames = Frames;
        int bitmapBytes = (frames + 7) / 8, lengthBytes = HunkBytes < 65536 ? 2 : 3, header = bitmapBytes + lengthBytes;
        if (length < header) return false;
        int baseLength = 0;
        for (int i = 0; i < lengthBytes; i++) baseLength = baseLength << 8 | _compressed[bitmapBytes + i];
        if (baseLength > length - header) return false;
        var sectors = _sectors.AsSpan(0, frames * SectorBytes);
        bool ok = lzma ? (_lzma ??= new LzmaDecoder()).Decode(_compressed, header, baseLength, sectors) : Inflate(_compressed, header, baseLength, sectors);
        if (!ok || !Inflate(_compressed, header + baseLength, length - header - baseLength, _subcode.AsSpan(0, frames * SubcodeBytes))) return false;
        for (int f = 0; f < frames; f++)
        {
            var frame = dest.AsSpan(f * CdFrameBytes, CdFrameBytes);
            _sectors.AsSpan(f * SectorBytes, SectorBytes).CopyTo(frame);
            _subcode.AsSpan(f * SubcodeBytes, SubcodeBytes).CopyTo(frame[SectorBytes..]);
            if ((_compressed[f >> 3] >> (f & 7) & 1) != 0) CdSectorEcc.Regenerate(frame);
        }
        return true;
    }

    bool DecodeCdFlac(int length, byte[] dest)
    {
        if (!PrepareCd()) return false;
        int frames = Frames, samples = frames * SectorBytes / 4, done = 0, at = 0;
        var flac = _flac ??= new FlacDecoder();
        while (done < samples)
        {
            if (!flac.DecodeFrame(_compressed, at, length, out int next) || flac.Channels != 2 || flac.BitsPerSample != 16) return false;
            var l = flac.Samples(0);
            var r = flac.Samples(1);
            int n = Math.Min(l.Length, samples - done);
            for (int i = 0; i < n; i++)
            {
                int o = (done + i) * 4;
                _sectors[o] = (byte)(l[i] >> 8); _sectors[o + 1] = (byte)l[i];
                _sectors[o + 2] = (byte)(r[i] >> 8); _sectors[o + 3] = (byte)r[i];
            }
            done += n;
            at = next;
        }
        if (!Inflate(_compressed, at, length - at, _subcode.AsSpan(0, frames * SubcodeBytes))) return false;
        for (int f = 0; f < frames; f++)
        {
            _sectors.AsSpan(f * SectorBytes, SectorBytes).CopyTo(dest.AsSpan(f * CdFrameBytes));
            _subcode.AsSpan(f * SubcodeBytes, SubcodeBytes).CopyTo(dest.AsSpan(f * CdFrameBytes + SectorBytes));
        }
        return true;
    }
}
