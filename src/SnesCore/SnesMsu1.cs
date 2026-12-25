using NesCore;

namespace SnesCore;

/// <summary>
/// The MSU-1 add-on: a cartridge chip at $2000-$2007 (banks 00-3F and 80-BF) that plays a data file (<c>game.msu</c>, read
/// through a data pointer) and PCM tracks (<c>game-n.pcm</c>, 44.1 kHz 16-bit stereo, looped) mixed into the sound output. The
/// register map and file formats are the published MSU-1 specification (docs/cleanroom/SNESCORE.md, "MSU-1"); the busy times
/// and the volume curve are estimates, marked there.
/// <para>Time: the chip advances once per 32 kHz sound sample (<see cref="Advance"/>, called by the sound module), so the busy
/// times and the playback position are emulated state: the same frames give the same audio in any run, and a discarded
/// (speculative) frame loses nothing. The track is read at the position the sound module asks for (<see cref="Mix"/>).</para>
/// <para>Only the register side is saved, as a section of the console's save state (the files are the host's, and are reopened
/// after a state load); see <see cref="AfterStateLoad"/>. The register map and file formats follow the published "Programming the
/// MSU1" page (docs/cleanroom/SNESCORE.md, "MSU-1"); the items that page does not state are marked "(unverified)" there and below.</para>
/// </summary>
public sealed partial class SnesMsu1 : IDisposable
{
    /// <summary>Address range of the chip's registers in each bank.</summary>
    public const int FirstRegister = 0x2000, RegisterCount = 8;

    /// <summary>Sound samples (32 kHz) a data seek keeps the data-busy bit set: 3 ms, an estimate of a seek on a slow medium
    /// (unverified: the spec gives no figure).</summary>
    public const int DataBusySamples = 96;

    /// <summary>Sound samples the audio-busy bit is set while a track opens: 10 ms, an estimate (unverified).</summary>
    public const int AudioBusySamples = 320;

    /// <summary>Status revision of the specification this chip follows.</summary>
    const byte Revision = 1;

    [NonState] readonly SnesMsuMedia _media;
    [NonState] readonly Stream _data;
    [NonState] readonly long _dataLength; // read once at open: a stream's Length can cost a system call per read

    // ---- registers and playback (saved with the console)
    uint _seek;
    long _dataPointer;
    int _dataBusy, _audioBusy;
    byte _trackLow, _volume;
    ushort _track;
    bool _play, _repeat, _error, _trackOpen, _openPending;
    /// <summary>The playback position on the track's own time line (not wrapped at the loop: see <see cref="MapUnits"/>): a frame is
    /// <see cref="DspRate"/> units, and each 32 kHz sample adds <see cref="PcmRate"/>, so it never rounds.</summary>
    long _playFixed;
    /// <summary>The gain the sound module mixes at: the volume register is reached over a few milliseconds, so a change of volume
    /// does not click (0-1).</summary>
    float _level;

    /// <summary>The MSU-1 chip for a game whose data file is in <paramref name="media"/>, or null when there is no "&lt;base&gt;.msu"
    /// beside it (then the game sees open bus at $2000 and no MSU-1).</summary>
    public static SnesMsu1? Open(SnesMsuMedia media)
    {
        ArgumentNullException.ThrowIfNull(media);
        var data = media.Open(media.BaseName + ".msu");
        return data == null ? null : new SnesMsu1(media, data);
    }

    SnesMsu1(SnesMsuMedia media, Stream data)
    {
        _media = media;
        _data = data;
        _dataLength = data.Length;
    }

    /// <summary>How often the game read and wrote each register since power on (diagnostics: a run shows which registers a game uses).</summary>
    [NonState] public readonly int[] ReadCount = new int[RegisterCount], WriteCount = new int[RegisterCount];

    /// <summary>Reads register <paramref name="reg"/> (0-7, the address minus $2000).</summary>
    public byte Read(int reg)
    {
        ReadCount[reg]++;
        switch (reg)
        {
            case 0: return Status();
            case 1: return ReadData();
            default: return (byte)"S-MSU1"[reg - 2]; // $2002-$2007: the chip's ID
        }
    }

    /// <summary>Writes register <paramref name="reg"/> (0-7). Reads and writes of $2000-$2007 have different meanings: $2000 reads the
    /// status, and the writes set the data seek address, track, volume and control.</summary>
    public void Write(int reg, byte v)
    {
        WriteCount[reg]++;
        switch (reg)
        {
            case 0: case 1: case 2:
                _seek = (_seek & ~(0xFFu << (reg * 8))) | (uint)v << (reg * 8);
                break;
            case 3: // the seek starts with the top byte
                _seek = (_seek & 0x00FFFFFF) | (uint)v << 24;
                _dataPointer = _seek;
                _dataBusy = DataBusySamples;
                break;
            case 4:
                _trackLow = v;
                break;
            case 5:
                _track = (ushort)(_trackLow | v << 8);
                SelectTrack();
                break;
            case 6:
                _volume = v;
                break;
            case 7:
                // bit 0 plays, bit 1 repeats; clearing bit 0 pauses at the current position. The page says writes are ignored
                // while the audio-busy bit is set (the audio-busy bit is set while a track opens). No resume bit is stated, so
                // none is implemented. The position is taken on the track before the repeat setting changes, so a track that has
                // looped keeps its place.
                if (_audioBusy > 0) break;
                _playFixed = MapUnits(_playFixed);
                _play = (v & 1) != 0;
                _repeat = (v & 2) != 0;
                break;
        }
    }

    byte Status() =>
        (byte)((_dataBusy > 0 ? 0x80 : 0) | (_audioBusy > 0 ? 0x40 : 0) | (_repeat ? 0x20 : 0) | (_play ? 0x10 : 0) | (_error ? 0x08 : 0) | Revision);

    /// <summary>The data port ($2001): the byte at the data pointer, which then moves on. Past the end of the file, 0.</summary>
    byte ReadData()
    {
        // The page says a read has no effect while the data-busy bit is set; the value such a read returns is not stated (unverified: 0).
        if (_dataBusy > 0) return 0;
        byte v = DataByte(_dataPointer);
        _dataPointer = (_dataPointer + 1) & 0xFFFFFFFF; // the address is 32 bits (the page's seek address); unverified where it wraps
        return v;
    }

    /// <summary>Starts opening the selected track; the audio-busy bit is set until the track is open.</summary>
    void SelectTrack()
    {
        ClosePcm();
        _play = false; // the page: the currently playing track is stopped
        _error = false;
        _trackOpen = false;
        _openPending = true;
        _audioBusy = AudioBusySamples;
        _playFixed = 0;
    }

    /// <summary>One 32 kHz sound sample: the busy bits run down, a track opens when its busy time ends, and the playback position
    /// moves on (looping at the loop point, or stopping at the end of a track that does not repeat).</summary>
    public void Advance()
    {
        float target = _volume / 255f;
        _level = _level < target ? MathF.Min(target, _level + LevelStep) : MathF.Max(target, _level - LevelStep);
        if (_dataBusy > 0) _dataBusy--;
        if (_audioBusy > 0)
        {
            if (--_audioBusy == 0 && _openPending) OpenTrack();
            return;
        }
        if (!_play || !_trackOpen) return;
        _playFixed += PcmRate;
        long end = _frames * DspRate;
        if (!_repeat && _playFixed >= end)
        {
            _playFixed = end;
            _play = false;
        }
    }

    /// <summary>The chip's own clock state is restored by the console; the power-on state is the same as a reset's.</summary>
    public void Reset()
    {
        ClosePcm();
        _seek = 0; _dataPointer = 0; _dataBusy = 0; _audioBusy = 0;
        _trackLow = 0; _volume = 0; _track = 0; _level = 0; // the level ramps from silence, as it does after power-on // the page does not state the power-on volume: 0 (silent) is unverified
        _play = _repeat = _error = _trackOpen = _openPending = false;
        _playFixed = 0;
    }

    /// <summary>After a state is loaded, the track it had open is opened again at the position it had (the file itself is not in
    /// the state). A track that is now missing sets the error bit.</summary>
    public void AfterStateLoad()
    {
        if (_openPending || !_trackOpen)
        {
            ClosePcm();
            return;
        }
        if (_pcm != null && _pcmTrack == _track) return;
        OpenTrack();
    }

    internal bool StateIsConsistent() =>
        _dataBusy is >= 0 and <= DataBusySamples && _audioBusy is >= 0 and <= AudioBusySamples && _playFixed >= 0 && _level is >= 0 and <= 1
        && (!_trackOpen || !_openPending);

    /// <summary>Every saved register and the playback position, folded into one value for the state hash (<see cref="Snes"/>).</summary>
    internal long HashKey
    {
        get
        {
            long h = _playFixed;
            h = h * 31 + _dataPointer;
            h = h * 31 + _seek;
            h = h * 31 + _track;
            h = h * 31 + _trackLow;
            h = h * 31 + _volume;
            h = h * 31 + BitConverter.SingleToInt32Bits(_level);
            h = h * 31 + _dataBusy;
            h = h * 31 + _audioBusy;
            h = h * 31 + ((_play ? 1 : 0) | (_repeat ? 2 : 0) | (_error ? 4 : 0) | (_trackOpen ? 8 : 0) | (_openPending ? 16 : 0));
            return h;
        }
    }

    /// <summary>The status register as the game reads it at $2000.</summary>
    public byte StatusByte => Status();

    /// <summary>The playback position in track units (a frame is <see cref="DspRate"/> units; see the field), after the loop.</summary>
    public long PlayPosition => MapUnits(_playFixed);

    /// <summary>The data pointer (the address the next $2001 read returns).</summary>
    public long DataPointer => _dataPointer;

    /// <summary>The track selected by the last $2004/$2005 writes.</summary>
    public int SelectedTrack => _track;

    /// <summary>Whether the selected track is open and its file was read.</summary>
    public bool TrackOpen => _trackOpen;

    /// <summary>Whether the play bit is set.</summary>
    public bool PlayBit => _play;

    /// <summary>Whether the sound module should mix the track in (playing, open and not busy).</summary>
    public bool Audible => _play && _trackOpen && _audioBusy == 0;

    public void Dispose()
    {
        ClosePcm();
        _data.Dispose();
    }

    // ---- the data file (read in windows: the game reads it a byte at a time)

    const int DataWindow = 4096;
    /// <summary>The gain moves this much per sound sample: the full volume range in 5 ms (an estimate, unverified).</summary>
    const float LevelStep = 1f / (0.005f * DspRate);

    [NonState] readonly byte[] _dataWin = new byte[DataWindow];
    [NonState] long _dataWinStart = -1;
    [NonState] int _dataWinLen;

    byte DataByte(long at)
    {
        if (at < 0 || at >= _dataLength) return 0;
        if (at < _dataWinStart || at >= _dataWinStart + _dataWinLen)
        {
            long start = at / DataWindow * DataWindow;
            try
            {
                _data.Position = start;
                _dataWinLen = 0;
                while (_dataWinLen < DataWindow)
                {
                    int n = _data.Read(_dataWin, _dataWinLen, DataWindow - _dataWinLen);
                    if (n <= 0) break;
                    _dataWinLen += n;
                }
                _dataWinStart = start;
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                _dataWinStart = -1; _dataWinLen = 0; // a file that can't be read reads as 0 (the game sees no data)
                return 0;
            }
        }
        return _dataWin[at - _dataWinStart];
    }
}
