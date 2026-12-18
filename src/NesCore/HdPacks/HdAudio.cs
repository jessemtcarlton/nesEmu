namespace NesCore.HdPacks;

/// <summary>
/// HD pack audio replacement (&lt;bgm&gt; / &lt;sfx&gt;): the MSU-1-like register interface from the Mesen HD pack documentation.
///   write $4100 bit 0: BGM loop flag            read $4100: bit 0 BGM playing, bit 1 SFX playing, bit 2 error
///   write $4101: bit 0 pause/resume BGM (toggle), bit 1 stop BGM, bit 2 stop all SFX
///   write $4102 / $4103: BGM / SFX volume (0-255)                 read $4101: revision (1)
///   write $4104: album; $4105: play BGM track; $4106: play SFX track    read $4102-$4104: "NEA"
/// With the pack option alternateRegisterRange the write registers are at $3002 + $10 * n (n = 0-6, PPU register mirrors
/// whose writes are harmless) and status / revision are read at $4018 / $4019 (not documented by Mesen 0.9.9 itself;
/// best-effort). Tracks are OGG Vorbis (NVorbis, MIT) or, as an extension, PCM WAV; they are decoded while playing,
/// down-mixed to mono, resampled linearly and added to the APU output in <see cref="Apu.ReadSamples"/>.
/// Not part of save states (a loaded state keeps the current music). Writes during run-ahead speculation are ignored.
/// </summary>
public sealed class HdAudio : IDisposable
{
    readonly HdPack _pack;
    readonly Nes _nes;
    readonly bool _alt;
    readonly object _lock = new();
    byte _album, _bgmVol = 255, _sfxVol = 255;
    bool _loop, _paused, _error;
    Track? _bgm;
    readonly List<Track> _sfx = new();
    public const int Revision = 1;
    /// <summary>Master gain of replacement audio relative to the APU's full scale.</summary>
    public float Gain = 0.6f;

    public HdAudio(HdPack pack, Nes nes)
    {
        _pack = pack; _nes = nes;
        _alt = (pack.Options & HdPackOptions.AlternateRegisterRange) != 0;
    }

    public bool BgmPlaying { get { lock (_lock) return _bgm != null && !_paused; } }
    public int SfxPlaying { get { lock (_lock) return _sfx.Count; } }
    /// <summary>Last play request failed (unknown track or undecodable file).</summary>
    public bool Error => _error;
    public string? LastError { get; private set; }

    /// <summary>Register index 0-6 for a CPU write address, or -1.</summary>
    int WriteReg(ushort addr)
    {
        if (_alt) return addr >= 0x3002 && addr <= 0x3062 && (addr & 0x0F) == 2 ? (addr - 0x3002) >> 4 : -1;
        return addr >= 0x4100 && addr <= 0x4106 ? addr - 0x4100 : -1;
    }

    /// <summary>Called for CPU writes the device may own; returns true if it consumed the write (the default range is not passed to the mapper; PPU mirrors in the alternate range are).</summary>
    public bool Write(ushort addr, byte v)
    {
        int r = WriteReg(addr);
        if (r < 0) return false;
        if (!_nes.Speculating)
        {
            lock (_lock)
            {
                switch (r)
                {
                    case 0: _loop = (v & 1) != 0; break;
                    case 1:
                        if ((v & 1) != 0 && _bgm != null) _paused = !_paused;
                        if ((v & 2) != 0) { _bgm?.Dispose(); _bgm = null; _paused = false; }
                        if ((v & 4) != 0) { foreach (var t in _sfx) t.Dispose(); _sfx.Clear(); }
                        break;
                    case 2: _bgmVol = v; break;
                    case 3: _sfxVol = v; break;
                    case 4: _album = v; break;
                    case 5: PlayLocked(true, v); break;
                    case 6: PlayLocked(false, v); break;
                }
            }
        }
        return !_alt;
    }

    /// <summary>CPU read the device answers (status / revision / signature), or -1.</summary>
    public int Read(ushort addr)
    {
        if (_alt)
        {
            if (addr == 0x4018) return Status();
            if (addr == 0x4019) return Revision;
            return -1;
        }
        return addr switch
        {
            0x4100 => Status(),
            0x4101 => Revision,
            0x4102 => 'N', 0x4103 => 'E', 0x4104 => 'A',
            _ => -1,
        };
    }

    int Status()
    {
        lock (_lock) return (_bgm != null && !_paused ? 1 : 0) | (_sfx.Count > 0 ? 2 : 0) | (_error ? 4 : 0);
    }

    void PlayLocked(bool bgm, byte track)
    {
        int id = _album << 8 | track;
        var map = bgm ? _pack.Bgm : _pack.Sfx;
        _error = false;
        if (!map.TryGetValue(id, out var file)) { _error = true; LastError = $"no {(bgm ? "bgm" : "sfx")} {_album},{track}"; return; }
        Track? t;
        try { t = Track.Open(_pack.Source?.Read(file), bgm && _pack.BgmLoop.TryGetValue(id, out long lp) ? lp : 0); }
        catch (Exception ex) { t = null; LastError = file + ": " + ex.Message; }
        if (t == null) { _error = true; LastError ??= file + ": not found"; return; }
        if (bgm) { _bgm?.Dispose(); _bgm = t; _paused = false; }
        else _sfx.Add(t);
    }

    readonly float[] _tmp = new float[4096];

    /// <summary>Adds <paramref name="n"/> samples of replacement audio at <paramref name="rate"/> Hz to <paramref name="dest"/>.</summary>
    public void MixInto(float[] dest, int n, int rate)
    {
        lock (_lock)
        {
            if (_bgm == null && _sfx.Count == 0) return;
            for (int off = 0; off < n; off += _tmp.Length)
            {
                int m = Math.Min(_tmp.Length, n - off);
                if (_bgm != null && !_paused)
                {
                    if (!_bgm.Render(_tmp, m, rate, _loop)) { _bgm.Dispose(); _bgm = null; }
                    float g = Gain * _bgmVol / 255f;
                    for (int i = 0; i < m; i++) dest[off + i] += _tmp[i] * g;
                }
                for (int k = _sfx.Count - 1; k >= 0; k--)
                {
                    bool more = _sfx[k].Render(_tmp, m, rate, false);
                    float g = Gain * _sfxVol / 255f;
                    for (int i = 0; i < m; i++) dest[off + i] += _tmp[i] * g;
                    if (!more) { _sfx[k].Dispose(); _sfx.RemoveAt(k); }
                }
            }
            for (int i = 0; i < n; i++) dest[i] = Math.Clamp(dest[i], -1f, 1f);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _bgm?.Dispose(); _bgm = null;
            foreach (var t in _sfx) t.Dispose();
            _sfx.Clear();
        }
    }

    /// <summary>A playing track: a mono sample source at its own rate, linearly resampled to the output rate.</summary>
    abstract class Track : IDisposable
    {
        protected int Rate;
        long _loopStart;
        double _pos;           // fractional read position between _a and _b
        float _a, _b;
        bool _primed, _ended, _eof;
        readonly float[] _one = new float[1];

        public static Track? Open(byte[]? data, long loopStart)
        {
            if (data == null || data.Length < 12) return null;
            Track t;
            if (data[0] == 'O' && data[1] == 'g' && data[2] == 'g' && data[3] == 'S') t = new OggTrack(data);
            else if (data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F') t = new WavTrack(data);
            else throw new InvalidDataException("unsupported audio format (OGG Vorbis or WAV expected)");
            t._loopStart = loopStart;
            return t;
        }

        /// <summary>Reads up to count mono samples; returns how many (0 = end).</summary>
        protected abstract int ReadMono(float[] buf, int count);
        protected abstract void Seek(long sample);

        bool Next(bool loop, out float s)
        {
            if (ReadMono(_one, 1) == 1) { s = _one[0]; return true; }
            if (loop) { Seek(_loopStart); if (ReadMono(_one, 1) == 1) { s = _one[0]; return true; } }
            s = 0; return false;
        }

        /// <summary>Fills count samples at outRate; false once the track ended (rest of buf zero).</summary>
        public bool Render(float[] buf, int count, int outRate, bool loop)
        {
            double step = (double)Rate / outRate;
            if (!_primed) { _primed = true; if (!Next(loop, out _a)) _ended = true; if (!Next(loop, out _b)) { _b = 0; _eof = true; } }
            for (int i = 0; i < count; i++)
            {
                if (_ended) { buf[i] = 0; continue; }
                buf[i] = (float)(_a + (_b - _a) * _pos);
                _pos += step;
                while (_pos >= 1)
                {
                    _pos -= 1;
                    if (_eof) { _ended = true; break; }
                    _a = _b;
                    if (!Next(loop, out _b)) { _b = 0; _eof = true; }
                }
            }
            return !_ended;
        }

        public virtual void Dispose() { }
    }

    sealed class OggTrack : Track
    {
        readonly NVorbis.VorbisReader _r;
        readonly int _ch;
        float[] _buf = new float[2];
        public OggTrack(byte[] data)
        {
            _r = new NVorbis.VorbisReader(new MemoryStream(data), true);
            Rate = _r.SampleRate; _ch = Math.Max(1, _r.Channels);
        }
        protected override int ReadMono(float[] buf, int count)
        {
            int need = count * _ch;
            if (_buf.Length < need) _buf = new float[need];
            int got = _r.ReadSamples(_buf, 0, need) / _ch;
            for (int i = 0; i < got; i++)
            {
                float s = 0;
                for (int c = 0; c < _ch; c++) s += _buf[i * _ch + c];
                buf[i] = s / _ch;
            }
            return got;
        }
        protected override void Seek(long sample) => _r.SamplePosition = Math.Clamp(sample, 0, Math.Max(0, _r.TotalSamples - 1));
        public override void Dispose() { _r.Dispose(); base.Dispose(); }
    }

    /// <summary>PCM WAV (8/16-bit integer or 32-bit float), any channel count.</summary>
    sealed class WavTrack : Track
    {
        readonly byte[] _d;
        readonly int _dataStart, _dataLen, _ch, _bits;
        readonly bool _float;
        long _frame;
        public WavTrack(byte[] d)
        {
            _d = d;
            int p = 12, fmtCh = 0, bits = 0, fmt = 0;
            while (p + 8 <= d.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(d, p, 4);
                int len = BitConverter.ToInt32(d, p + 4);
                if (id == "fmt ")
                {
                    fmt = BitConverter.ToUInt16(d, p + 8); fmtCh = BitConverter.ToUInt16(d, p + 10);
                    Rate = BitConverter.ToInt32(d, p + 12); bits = BitConverter.ToUInt16(d, p + 22);
                }
                else if (id == "data") { _dataStart = p + 8; _dataLen = Math.Min(len, d.Length - p - 8); break; }
                p += 8 + len + (len & 1);
            }
            if (_dataStart == 0 || fmtCh == 0 || Rate <= 0 || !(bits is 8 or 16 or 32)) throw new InvalidDataException("unsupported WAV");
            _ch = fmtCh; _bits = bits; _float = fmt == 3;
        }
        long Frames => _dataLen / (_ch * _bits / 8);
        float SampleAt(long frame, int c)
        {
            int o = _dataStart + (int)((frame * _ch + c) * (_bits / 8));
            return _bits switch
            {
                8 => (_d[o] - 128) / 128f,
                16 => BitConverter.ToInt16(_d, o) / 32768f,
                _ => _float ? BitConverter.ToSingle(_d, o) : BitConverter.ToInt32(_d, o) / 2147483648f,
            };
        }
        protected override int ReadMono(float[] buf, int count)
        {
            int got = 0;
            while (got < count && _frame < Frames)
            {
                float s = 0;
                for (int c = 0; c < _ch; c++) s += SampleAt(_frame, c);
                buf[got++] = s / _ch;
                _frame++;
            }
            return got;
        }
        protected override void Seek(long sample) => _frame = Math.Clamp(sample, 0, Frames);
    }
}
