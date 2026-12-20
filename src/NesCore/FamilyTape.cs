using System.Buffers.Binary;
using System.IO.Compression;

namespace NesCore;

/// <summary>
/// The Family BASIC Data Recorder (clean room: docs/cleanroom/FAMILYBASIC.md). It is wired through the keyboard
/// (<see cref="ExpansionDevice.FamilyBasicKeyboard"/>): the tape's sound, squared up, reads on $4016 bit 1 (0 while the
/// keyboard's enable bit, $4016 bit 2, is clear), and $4016 bit 0 is the 1-bit signal written to tape.
///
/// A tape is a stream of 1-bit levels at <see cref="Rate"/> samples a second, decoded from a WAV recording (<see cref="LoadWav"/>).
/// No Family BASIC tape image format is publicly documented, so WAV is the only tape file. The position advances with CPU
/// cycles while playing, so playback is deterministic: the position, the play state and the CRC of the tape it belongs to are
/// save-state data; the levels themselves are host data. A state whose tape CRC is not the inserted tape's reads silence (no
/// tape, or another tape: <see cref="Mismatch"/> says so), so loading a state never fails because of the tape.
/// Recording (<see cref="StartRecording"/>) is a host action like a video recording: it captures $4016 bit 0 into a new level
/// stream that <see cref="SaveWav"/> writes as a 32 kHz 8-bit mono WAV.
/// </summary>
public sealed class FamilyTape
{
    /// <summary>Level samples per second of a decoded tape and of a recording.</summary>
    public const int Rate = 32000;
    /// <summary>Longest tape kept (2 hours); longer recordings are cut there.</summary>
    public const long MaxSamples = 2L * 60 * 60 * Rate;
    /// <summary>Largest WAV file read.</summary>
    public const long MaxWavBytes = 1L << 30;

    readonly Nes _nes;
    bool _playing;
    /// <summary>Tape position (samples) at CPU cycle <see cref="_cycleBase"/>.</summary>
    long _pos;
    /// <summary>The CPU cycle <see cref="_pos"/> was taken at while playing; 0 while stopped, so two consoles that differ only
    /// in when the stopped deck was last touched have equal states (movie checks, netplay hashes).</summary>
    long _cycleBase;
    /// <summary>CRC of the tape this position belongs to (0 = none).</summary>
    uint _tapeCrc;

    [NonState] byte[]? _bits;
    [NonState] long _length;
    [NonState] uint _crc;
    [NonState] string _name = "";

    [NonState] byte[]? _rec;
    [NonState] long _recLength, _recBase, _recCycle;
    [NonState] bool _recording, _recLevel;

    public FamilyTape(Nes nes) { _nes = nes; }

    /// <summary>A tape is inserted.</summary>
    public bool HasTape => _bits != null;
    /// <summary>Name given when the tape was inserted ("" without a tape).</summary>
    public string Name => _name;
    /// <summary>CRC-32 of the inserted tape's packed levels (0 without a tape).</summary>
    public uint Crc => _crc;
    /// <summary>The deck is playing (the position advances).</summary>
    public bool Playing => _playing;
    /// <summary>The position belongs to another tape than the inserted one (a state saved with another tape, or with none):
    /// the tape input reads silence until a tape is inserted or rewound.</summary>
    public bool Mismatch => _tapeCrc != _crc;
    /// <summary>Length of the inserted tape in seconds.</summary>
    public double LengthSeconds => (double)_length / Rate;
    /// <summary>The position in seconds.</summary>
    public double PositionSeconds => Math.Max(0, PositionAt(_nes.CycleCount)) / Rate;
    /// <summary>A recording is running.</summary>
    public bool Recording => _recording;
    /// <summary>Length of the recording so far, in seconds.</summary>
    public double RecordedSeconds => (double)_recLength / Rate;

    double CpuHz => Nsf.NsfPlayer.CpuHzOf(_nes.Region);

    /// <summary>The position in samples at a CPU cycle (negative or past the end means no signal).</summary>
    double PositionAt(long cycle) => _playing ? _pos + (cycle - _cycleBase) * (double)Rate / CpuHz : _pos;

    /// <summary>Called by <see cref="Nes.PowerOn"/> before it clears the cycle counter.</summary>
    internal void BeforePowerOn()
    {
        if (_playing) _cycleBase -= _nes.CycleCount; // the same elapsed time once the counter restarts at 0
        if (_recording) RecordTo(_nes.CycleCount);
        _recCycle = 0; _recBase = _recLength;
    }

    /// <summary>Tape level on $4016 bit 1 at the current cycle (false = no tape, stopped, past the end or another tape).</summary>
    internal bool Level()
    {
        if (!_playing || _bits == null || _tapeCrc != _crc) return false;
        double p = PositionAt(_nes.CycleCount);
        if (!(p >= 0 && p < _length)) return false;
        long i = (long)p;
        return (_bits[i >> 3] >> (int)(i & 7) & 1) != 0;
    }

    /// <summary>$4016 bit 0 as it reaches the expansion port; recorded while <see cref="Recording"/>.</summary>
    internal void Output(bool level)
    {
        if (!_recording || level == _recLevel) return;
        RecordTo(_nes.CycleCount);
        _recLevel = level;
    }

    /// <summary>Inserts a tape of levels (bit i of byte i/8 = sample i, 1 = high). Stops and rewinds the deck.</summary>
    public void Insert(byte[] bits, long length, string name)
    {
        ArgumentNullException.ThrowIfNull(bits);
        if (length < 0 || length > (long)bits.Length * 8 || length > MaxSamples) throw new ArgumentOutOfRangeException(nameof(length));
        _bits = bits; _length = length; _name = name;
        _crc = CrcOf(bits, length);
        _tapeCrc = _crc;
        _playing = false; _pos = 0; _cycleBase = 0;
    }

    /// <summary>Decodes a WAV file (see <see cref="DecodeWav"/>) and inserts it.</summary>
    public void LoadWav(Stream wav, string name)
    {
        var (bits, length) = DecodeWav(wav);
        Insert(bits, length, name);
    }

    /// <summary>
    /// Decodes a tape file for <see cref="Insert"/>: a .wav, or a .zip holding one (the first .wav in it). Call outside the
    /// emulation lock (a long tape takes a moment), then insert the result under it. Throws <see cref="InvalidDataException"/>
    /// for anything else.
    /// </summary>
    public static (byte[] Bits, long Length, string Name) DecodeFile(Stream file, string fileName)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(fileName);
        Stream s = file;
        if (!s.CanSeek)
        {
            var ms = new MemoryStream();
            var buf = new byte[81920];
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0)
            {
                if (ms.Length + n > MaxWavBytes) throw new InvalidDataException(fileName + ": too large");
                ms.Write(buf, 0, n);
            }
            ms.Position = 0;
            s = ms;
        }
        Span<byte> magic = stackalloc byte[4];
        long start = s.Position;
        int got = s.Read(magic);
        s.Position = start;
        if (got == 4 && magic[0] == (byte)'P' && magic[1] == (byte)'K')
        {
            try
            {
                using var zip = new ZipArchive(s, ZipArchiveMode.Read, leaveOpen: true);
                var e = zip.Entries.FirstOrDefault(x => x.Name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException(fileName + ": the zip holds no .wav tape");
                if (e.Length > MaxWavBytes) throw new InvalidDataException(e.Name + ": too large");
                using var es = e.Open();
                var (b, l) = DecodeWav(es);
                return (b, l, e.Name);
            }
            catch (IOException ex) { throw new InvalidDataException(fileName + ": " + ex.Message, ex); }
        }
        var (bits, len) = DecodeWav(s);
        return (bits, len, fileName);
    }

    /// <summary>Takes the tape out (the deck stops).</summary>
    public void Eject()
    {
        _bits = null; _length = 0; _crc = 0; _name = "";
        _tapeCrc = 0; _playing = false; _pos = 0; _cycleBase = 0;
    }

    /// <summary>Starts the deck at the current position.</summary>
    public void Play()
    {
        if (_playing) return;
        _cycleBase = _nes.CycleCount;
        _playing = true;
    }

    /// <summary>Stops the deck, keeping the position.</summary>
    public void Stop()
    {
        if (!_playing) return;
        double p = PositionAt(_nes.CycleCount);
        _pos = p <= 0 ? 0 : p >= MaxSamples ? MaxSamples : (long)p;
        _cycleBase = 0;
        _playing = false;
    }

    /// <summary>Back to the start of the inserted tape (also clears a <see cref="Mismatch"/>).</summary>
    public void Rewind()
    {
        _pos = 0; _cycleBase = _playing ? _nes.CycleCount : 0;
        _tapeCrc = _crc;
    }

    /// <summary>Starts a new recording of $4016 bit 0 (a running one is thrown away).</summary>
    public void StartRecording()
    {
        _rec = new byte[1 << 16];
        _recLength = _recBase = 0;
        _recCycle = _nes.CycleCount;
        _recLevel = false;
        _recording = true;
    }

    /// <summary>Ends the recording; it stays available to <see cref="SaveWav"/> and <see cref="TakeRecording"/>.</summary>
    public void StopRecording()
    {
        if (!_recording) return;
        RecordTo(_nes.CycleCount);
        _recording = false;
    }

    /// <summary>The recorded levels (packed as for <see cref="Insert"/>) and their length; a copy.</summary>
    public (byte[] Bits, long Length) TakeRecording()
    {
        if (_recording) RecordTo(_nes.CycleCount);
        var b = new byte[(_recLength + 7) >> 3];
        if (_rec != null) Array.Copy(_rec, b, b.Length);
        return (b, _recLength);
    }

    /// <summary>Writes the recording as a <see cref="Rate"/> Hz 8-bit mono WAV (high = $C0, low = $40).</summary>
    public void SaveWav(Stream output)
    {
        var (bits, length) = TakeRecording();
        WriteWav(output, bits, length);
    }

    /// <summary>Writes packed levels as a <see cref="Rate"/> Hz 8-bit mono WAV (high = $C0, low = $40).</summary>
    public static void WriteWav(Stream output, byte[] bits, long length)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(bits);
        if (length < 0 || length > (long)bits.Length * 8 || length > MaxSamples) throw new ArgumentOutOfRangeException(nameof(length));
        Span<byte> h = stackalloc byte[44];
        "RIFF"u8.CopyTo(h);
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..], (uint)(36 + length));
        "WAVEfmt "u8.CopyTo(h[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(h[20..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(h[22..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(h[24..], Rate);
        BinaryPrimitives.WriteUInt32LittleEndian(h[28..], Rate);
        BinaryPrimitives.WriteUInt16LittleEndian(h[32..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(h[34..], 8);
        "data"u8.CopyTo(h[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(h[40..], (uint)length);
        output.Write(h);
        var buf = new byte[8192];
        for (long i = 0; i < length;)
        {
            int n = (int)Math.Min(buf.Length, length - i);
            for (int k = 0; k < n; k++, i++) buf[k] = (byte)((bits[i >> 3] >> (int)(i & 7) & 1) != 0 ? 0xC0 : 0x40);
            output.Write(buf, 0, n);
        }
        if ((length & 1) != 0) output.WriteByte(0); // RIFF chunks are padded to an even size
    }

    /// <summary>Extends the recording with the current level up to a CPU cycle.</summary>
    void RecordTo(long cycle)
    {
        if (cycle < _recCycle) { _recCycle = cycle; _recBase = _recLength; } // a state load or power-on moved the clock back
        long target = _recBase + (long)((cycle - _recCycle) * (double)Rate / CpuHz);
        if (target > MaxSamples) target = MaxSamples;
        if (target <= _recLength) return;
        long need = (target + 7) >> 3;
        if (_rec == null || need > _rec.Length) Array.Resize(ref _rec, (int)Math.Max(need, Math.Min((long)(_rec?.Length ?? 0) * 2, (MaxSamples + 7) >> 3)));
        if (_recLevel)
            for (long i = _recLength; i < target; i++) _rec[i >> 3] |= (byte)(1 << (int)(i & 7));
        _recLength = target;
    }

    static uint CrcOf(byte[] bits, long length)
    {
        int bytes = (int)((length + 7) >> 3);
        uint crc = Cartridge.Crc32Of(bits.AsSpan(0, bytes));
        return crc == 0 ? 1u : crc; // 0 means "no tape"
    }

    /// <summary>
    /// Decodes a WAV file (RIFF WAVE: integer PCM of 8, 16, 24 or 32 bits or 32-bit float, any number of channels, any rate) to
    /// levels at <see cref="Rate"/> Hz: the channels are mixed, the DC is removed, and a Schmitt trigger squares the signal up
    /// (a level changes only when the signal crosses the opposite threshold, 20% of the recent peak, so hiss doesn't toggle it).
    /// Streams the samples, so a long tape needs only its 1-bit result in memory. Throws <see cref="InvalidDataException"/> for
    /// a file that is not such a WAV.
    /// </summary>
    public static (byte[] Bits, long Length) DecodeWav(Stream wav)
    {
        ArgumentNullException.ThrowIfNull(wav);
        Span<byte> h = stackalloc byte[12];
        if (!ReadFull(wav, h) || !h[..4].SequenceEqual("RIFF"u8) || !h[8..12].SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Not a WAV file (no RIFF WAVE header)");
        long read = 12;
        int format = 0, channels = 0, bitsPer = 0, blockAlign = 0;
        uint rate = 0;
        Span<byte> ch = stackalloc byte[8];
        while (true)
        {
            if (!ReadFull(wav, ch)) throw new InvalidDataException("WAV file has no data chunk");
            read += 8;
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(ch[4..]);
            if (ch[..4].SequenceEqual("fmt "u8))
            {
                if (size < 16 || size > 1024) throw new InvalidDataException("WAV format chunk has a bad size");
                var f = new byte[size + (size & 1)];
                if (!ReadFull(wav, f)) throw new InvalidDataException("WAV format chunk is cut short");
                read += f.Length;
                format = BinaryPrimitives.ReadUInt16LittleEndian(f);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(2));
                rate = BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(4));
                blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(12));
                bitsPer = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(14));
                if (format == 0xFFFE && size >= 40) format = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(24)); // extensible: sub-format GUID
            }
            else if (ch[..4].SequenceEqual("data"u8))
            {
                if (channels == 0) throw new InvalidDataException("WAV data comes before its format chunk");
                return DecodeData(wav, size, format, channels, rate, bitsPer, blockAlign);
            }
            else
            {
                long skip = size + (size & 1L);
                read += skip;
                if (read > MaxWavBytes) throw new InvalidDataException("WAV file is too large");
                Skip(wav, skip);
            }
        }
    }

    static (byte[] Bits, long Length) DecodeData(Stream wav, uint size, int format, int channels, uint rate, int bitsPer, int blockAlign)
    {
        bool pcm = format == 1 && bitsPer is 8 or 16 or 24 or 32, flt = format == 3 && bitsPer == 32;
        if (!pcm && !flt) throw new InvalidDataException($"Unsupported WAV encoding (format {format}, {bitsPer} bits): use PCM or 32-bit float");
        if (channels is < 1 or > 16) throw new InvalidDataException($"WAV file has {channels} channels");
        if (rate is < 1000 or > 768000) throw new InvalidDataException($"WAV sample rate {rate} Hz is out of range");
        int bytesPer = bitsPer / 8;
        if (blockAlign != bytesPer * channels) throw new InvalidDataException("WAV block alignment does not match its format");

        // size 0 or 0xFFFFFFFF: written by a recorder that never went back to fill it in; read to the end of the file
        long remaining = size is 0 or uint.MaxValue ? MaxWavBytes : size;
        var bits = new byte[1 << 16];
        long outLen = 0, inIndex = 0;
        double dc = 0, env = 0;
        bool level = false;
        double dcK = 1 - Math.Exp(-2 * Math.PI * 20 / rate), envK = Math.Exp(-1.0 / (rate * 0.02));
        var buf = new byte[blockAlign * 4096];
        while (remaining > 0)
        {
            int want = (int)Math.Min(buf.Length, remaining - remaining % blockAlign);
            if (want == 0) break;
            int got = ReadSome(wav, buf.AsSpan(0, want));
            got -= got % blockAlign;
            if (got == 0) break;
            remaining -= got;
            for (int off = 0; off < got; off += blockAlign)
            {
                double x = 0;
                for (int c = 0; c < channels; c++) x += SampleAt(buf, off + c * bytesPer, bitsPer, flt);
                x /= channels;
                dc += (x - dc) * dcK;
                double y = x - dc;
                env = Math.Max(Math.Abs(y), env * envK);
                double thr = Math.Max(0.01, env * 0.2);
                if (level ? y < -thr : y > thr) level = !level;
                // emit every output sample whose time has been reached: output j at j / Rate <= input i at i / rate
                while (outLen * rate <= inIndex * Rate)
                {
                    if (outLen >= MaxSamples) return (bits, outLen);
                    if ((outLen >> 3) >= bits.Length) Array.Resize(ref bits, bits.Length * 2);
                    if (level) bits[outLen >> 3] |= (byte)(1 << (int)(outLen & 7));
                    outLen++;
                }
                inIndex++;
            }
        }
        if (inIndex == 0) throw new InvalidDataException("WAV file holds no samples");
        return (bits, outLen);
    }

    /// <summary>One sample scaled to -1..1.</summary>
    static double SampleAt(byte[] b, int o, int bitsPer, bool flt)
    {
        if (flt)
        {
            float f = BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(o));
            return float.IsFinite(f) ? Math.Clamp(f, -1, 1) : 0;
        }
        return bitsPer switch
        {
            8 => (b[o] - 128) / 128.0,
            16 => BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(o)) / 32768.0,
            24 => (b[o] | b[o + 1] << 8 | (sbyte)b[o + 2] << 16) / 8388608.0,
            _ => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(o)) / 2147483648.0,
        };
    }

    static bool ReadFull(Stream s, Span<byte> b) => ReadSome(s, b) == b.Length;

    static int ReadSome(Stream s, Span<byte> b)
    {
        int n = 0;
        while (n < b.Length)
        {
            int r = s.Read(b[n..]);
            if (r <= 0) break;
            n += r;
        }
        return n;
    }

    static void Skip(Stream s, long n)
    {
        if (s.CanSeek) { s.Seek(n, SeekOrigin.Current); return; }
        var b = new byte[4096];
        while (n > 0)
        {
            int r = s.Read(b, 0, (int)Math.Min(b.Length, n));
            if (r <= 0) throw new InvalidDataException("WAV file is cut short");
            n -= r;
        }
    }
}
