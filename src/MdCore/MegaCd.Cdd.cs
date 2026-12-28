using NesCore;
using NesCore.Media;

namespace MdCore;

/// <summary>What the CD drive is doing.</summary>
public enum CddState : byte
{
    Stopped,
    Playing,
    Seeking,
    Scanning,
    Paused,
    TrayOpen,
    NoDisc,
    ReadingToc,
    /// <summary>Stopped with the table of contents read, spinning: the mechanism controller reports 9 and answers reports (the drive
    /// Sega's BIOS boots from; docs/cleanroom/SEGACD.md). Only the original BIOS's command nibbles lead here.</summary>
    TocReady,
}

// The CD drive. It runs on its own 75 Hz clock (one sector each tick at single speed): each tick it seeks on, delivers the
// sector under the head (a data sector to the decoder, an audio sector's 588 stereo samples to the CD-DA output through the
// fader), and reports its status to the sub CPU in ten nibbles at FF8038h-FF8041h with the level 4 interrupt (when the host
// clock HOCK of FF8036h is on). Commands arrive as ten nibbles at FF8042h-FF804Bh (the write of FF804Bh sends them). Seeks take
// time by distance (about 60 ms for a short hop to about half a second across the disc, plus a second to spin up from a stop).
// The command and status nibble codes follow the drive protocol as docs/cleanroom/SEGACD.md writes it down (partly assumed:
// marked there). The built-in BIOS drives the same model through the methods below rather than through the nibbles.
public sealed partial class MegaCd
{
    /// <summary>Sub-CPU clocks per drive tick, times 3 (12.5 MHz / 75 = 166666.67).</summary>
    const long TickClocks3 = SubClock * 3L / 75;

    CddState _cddState;
    /// <summary>The head's position (LBA): the next sector to be read or played.</summary>
    int _cddLba;
    int _cddTarget;
    CddState _cddAfterSeek;
    int _cddSeekTicks;
    long _cddTick;
    long _cddNext = TickClocks3 / 3;
    int _cddScanDir;
    /// <summary>Where playing stops (exclusive) and whether it then starts again at <see cref="_playStart"/>.</summary>
    int _playEnd, _playStart;
    bool _playRepeat;
    readonly byte[] _cddStatus = new byte[10], _cddCommand = new byte[10];
    int _cddControl;
    int _cddReport;
    /// <summary>Ticks left of a tray movement or table-of-contents read.</summary>
    int _cddBusy;
    /// <summary>The mechanism controller was reset and has not moved the head since: its position reports (absolute time,
    /// relative time, track) are all zero.</summary>
    bool _cddNoPosition;
    /// <summary>The state the drive goes to when its table-of-contents read ends: stop, or play when asked to during the read.</summary>
    CddState _cddAfterToc = CddState.Stopped;
    /// <summary>After the next status the drive reads the table of contents again (after a stop or a periphery reset).</summary>
    bool _cddReread;
    /// <summary>Ticks a table-of-contents read takes after a stop or a reset (the disc already spinning; an assumption).</summary>
    const int RereadTicks = 13;

    // CD-DA output: a ring of stereo samples the drive fills a sector at a time and the mixer empties at 44.1 kHz
    const int CddaRing = 2352 * 2;
    readonly short[] _cdda = new short[CddaRing];
    int _cddaHead, _cddaCount;

    // the fader: volume 0-400h toward a target, by a step each sample; the master volume caps it
    int _volume = 0x400, _volumeTarget = 0x400, _volumeStep = 0x400, _masterVolume = 0x400;
    int _deemphasis;

    // subcode buffer (FF8100h) and its address
    readonly byte[] _subcode = new byte[0x80];
    ushort _subcodeAddr;

    [NonState] readonly byte[] _sector = new byte[CdImage.RawSectorSize];

    void PowerOnCdd()
    {
        _cddState = _disc == null ? CddState.NoDisc : CddState.ReadingToc;
        _cddBusy = _disc == null ? 0 : 75;
        _cddLba = -Msf.LeadInOffset;
        _cddTarget = 0;
        _cddAfterSeek = CddState.Paused;
        _cddSeekTicks = 0;
        _cddTick = 0;
        _cddNext = TickClocks3 / 3;
        _cddScanDir = 0;
        _playEnd = _disc?.LeadOut ?? 0; _playStart = 0; _playRepeat = false;
        Array.Clear(_cddStatus); Array.Clear(_cddCommand);
        _cddControl = 0; _cddReport = 0; _cddNoPosition = false; _cddAfterToc = CddState.Stopped; _cddReread = false;
        Array.Clear(_cdda); _cddaHead = _cddaCount = 0;
        Array.Clear(_subcode); _subcodeAddr = 0;
    }

    /// <summary>The periphery reset (ERES) resets the mechanism controller: it stops, and its first status reports stop with
    /// every position nibble zero (Sega's BIOS takes any other first status after a reset as a failed drive and starts again).
    /// The table of contents it read when the disc went in is kept: with it zeroed Sega's BIOS says there is no disc
    /// (docs/cleanroom/SEGACD.md).</summary>
    void ResetDrive()
    {
        _cddaCount = 0;
        _cddReport = 0;
        _playRepeat = false;
        if (_disc == null) { _cddState = CddState.NoDisc; return; }
        if (_cddState == CddState.TrayOpen) return;
        if (_cddState == CddState.ReadingToc) { _cddAfterToc = CddState.Stopped; return; }
        _cddState = CddState.Stopped;
        _cddNoPosition = true;
        _cddReread = true;
    }

    /// <summary>The stop command: the drive reports stop once, then reads the table of contents again (status 9, report F) and
    /// waits in <see cref="CddState.TocReady"/>.</summary>
    void CddStopCommand()
    {
        if (_disc == null || _cddState is CddState.TrayOpen or CddState.NoDisc) return; // during a table-of-contents read too: it starts again
        _cddState = CddState.Stopped;
        _cddaCount = 0;
        _cddReport = 0xF;
        _cddReread = true;
    }

    /// <summary>The pause command: also after a stop, where Sega's BIOS sends it before the seek of a read (MSCSTOP, then
    /// ROMREADN) and waits for status 4: the drive pauses where the head is (an assumption; docs/cleanroom/SEGACD.md).</summary>
    void CddPauseCommand()
    {
        switch (_cddState)
        {
            case CddState.TocReady: _cddState = CddState.Paused; _cddaCount = 0; break;
            case CddState.Stopped: SeekTo(_cddLba, CddState.Paused); break;
            case CddState.ReadingToc: _cddAfterToc = CddState.Paused; break;
            default: DrivePause(); break;
        }
    }

    void ResetFader()
    {
        _volume = _volumeTarget = 0x400; _volumeStep = 0x400; _masterVolume = 0x400; _deemphasis = 0;
    }

    /// <summary>The drive's state.</summary>
    public CddState DriveState => _cddState;
    /// <summary>The head's position (LBA).</summary>
    public int DriveLba => _cddLba;

    void DiscChanged()
    {
        _cddState = CddState.TrayOpen;
        _cddBusy = 75;
        _cddaCount = 0;
        _bios.DiscChanged(this);
    }

    /// <summary>One 1/75 s drive tick.</summary>
    void CddTick()
    {
        _cddTick++;
        _cddNext = (_cddTick + 1) * TickClocks3 / 3;
        switch (_cddState)
        {
            case CddState.TrayOpen:
                if (--_cddBusy <= 0)
                {
                    _cddState = _disc == null ? CddState.NoDisc : CddState.ReadingToc;
                    _cddBusy = 75;
                }
                break;
            case CddState.ReadingToc:
                if (--_cddBusy <= 0)
                {
                    _cddLba = 0;
                    _playEnd = _disc?.LeadOut ?? 0;
                    if (_cddAfterToc == CddState.Playing) SeekTo(0, CddState.Playing);
                    else _cddState = _cddAfterToc is CddState.TocReady or CddState.Paused ? _cddAfterToc : CddState.Stopped;
                    _cddAfterToc = CddState.Stopped;
                }
                break;
            case CddState.Seeking:
                if (--_cddSeekTicks <= 0)
                {
                    _cddLba = _cddTarget;
                    _cddState = _cddAfterSeek;
                }
                break;
            case CddState.Playing:
                PlaySector();
                break;
            case CddState.Scanning:
                _cddLba = Math.Clamp(_cddLba + _cddScanDir * 15, 0, Math.Max(0, (_disc?.LeadOut ?? 1) - 1));
                break;
        }
        _bios.DriveTick(this);
        UpdateCddStatus();
        if ((_cddControl & 4) != 0)
        {
            Raise(4);
            // the stop has been reported: the drive reads the table of contents again
            if (_cddReread && _cddState == CddState.Stopped)
            {
                _cddState = CddState.ReadingToc;
                _cddBusy = RereadTicks;
                _cddAfterToc = CddState.TocReady;
            }
            _cddReread = false;
        }
    }

    void PlaySector()
    {
        var disc = _disc;
        if (disc == null) { _cddState = CddState.NoDisc; return; }
        if (_cddLba >= _playEnd || _cddLba >= disc.LeadOut)
        {
            if (_playRepeat) { SeekTo(_playStart, CddState.Playing); return; }
            _cddState = _cddLba >= disc.LeadOut ? CddState.Stopped : CddState.Paused;
            return;
        }
        var track = disc.TrackAt(_cddLba);
        if (!disc.ReadRaw(_cddLba, _sector)) Array.Clear(_sector);
        if (track is { IsData: true })
        {
            CdcDecode(_sector);
            _bios.SectorDecoded(this, _cddLba);
            if (_rereadSector) { _rereadSector = false; return; } // the BIOS's queue was full: this sector is read again
        }
        else if (track != null) QueueAudio(_sector);
        _cddLba++;
    }

    void QueueAudio(ReadOnlySpan<byte> raw)
    {
        for (int i = 0; i < 1176; i++)
        {
            short s = (short)(raw[i * 2] | raw[i * 2 + 1] << 8);
            if (_cddaCount == CddaRing) { _cddaHead = (_cddaHead + 1) % CddaRing; _cddaCount--; }
            _cdda[(_cddaHead + _cddaCount) % CddaRing] = s;
            _cddaCount++;
        }
    }

    /// <summary>One 44.1 kHz CD-DA sample through the fader (silence when the drive delivers none).</summary>
    internal void CddaSample(out int l, out int r)
    {
        if (_volume != _volumeTarget)
            _volume = _volume < _volumeTarget ? Math.Min(_volumeTarget, _volume + _volumeStep) : Math.Max(_volumeTarget, _volume - _volumeStep);
        if (_cddaCount < 2) { l = r = 0; return; }
        int v = Math.Min(_volume, _masterVolume);
        l = _cdda[_cddaHead] * v >> 10;
        r = _cdda[(_cddaHead + 1) % CddaRing] * v >> 10;
        _cddaHead = (_cddaHead + 2) % CddaRing;
        _cddaCount -= 2;
    }

    // ---------------------------------------------------------------- drive operations (the BIOS and the command nibbles)

    static int SeekTicks(int from, int to, bool spinUp)
    {
        int d = Math.Abs(to - from);
        int t = 11 + (int)(30 * Math.Sqrt(d / 270000.0));
        return spinUp ? t + 75 : t;
    }

    void SeekTo(int lba, CddState after)
    {
        if (_disc == null) { _cddState = CddState.NoDisc; return; }
        lba = Math.Clamp(lba, -Msf.LeadInOffset, Math.Max(0, _disc.LeadOut - 1)); // a seek may aim into the lead-in (Sega's BIOS seeks 5 frames before a track)
        bool spin = _cddState is CddState.Stopped; // during and after a table-of-contents read the disc spins
        _cddSeekTicks = SeekTicks(_cddLba, lba, spin);
        _cddTarget = lba;
        _cddAfterSeek = after;
        _cddNoPosition = false;
        _cddState = CddState.Seeking;
        _cddaCount = 0;
    }

    /// <summary>Plays (audio) or reads (data) from <paramref name="lba"/> up to <paramref name="end"/>, again from the start when
    /// <paramref name="repeat"/>.</summary>
    internal void DrivePlay(int lba, int end, bool repeat)
    {
        if (!DriveReady()) return;
        _playStart = lba; _playEnd = end; _playRepeat = repeat;
        SeekTo(lba, CddState.Playing);
    }

    internal void DriveSeek(int lba)
    {
        if (!DriveReady()) return;
        _playEnd = _disc!.LeadOut; _playRepeat = false;
        SeekTo(lba, CddState.Paused);
    }

    internal void DrivePause()
    {
        if (_cddState == CddState.Playing || _cddState == CddState.Scanning) _cddState = CddState.Paused;
        else if (_cddState == CddState.Seeking) _cddAfterSeek = CddState.Paused;
        _cddaCount = 0;
    }

    internal void DriveResume()
    {
        if (_cddState is CddState.Paused or CddState.Scanning) _cddState = CddState.Playing;
        else if (_cddState == CddState.Seeking) _cddAfterSeek = CddState.Playing;
        else if (_cddState == CddState.ReadingToc) _cddAfterToc = CddState.Playing; // plays from the disc's start (X'Eye manual)
        else if (_cddState is CddState.Stopped or CddState.TocReady && _disc != null) SeekTo(_cddLba, CddState.Playing);
    }

    internal void DriveStop()
    {
        if (_cddState is CddState.TrayOpen or CddState.NoDisc or CddState.ReadingToc) return;
        _cddState = CddState.Stopped;
        _cddaCount = 0;
    }

    internal void DriveScan(int dir)
    {
        if (_cddState is CddState.Playing or CddState.Paused) { _cddScanDir = dir; _cddState = CddState.Scanning; }
    }

    internal void DriveOpen()
    {
        _cddState = CddState.TrayOpen;
        _cddBusy = int.MaxValue; // stays open until closed
        _cddaCount = 0;
    }

    internal void DriveClose()
    {
        if (_cddState != CddState.TrayOpen) return;
        _cddState = _disc == null ? CddState.NoDisc : CddState.ReadingToc;
        _cddBusy = 75;
    }

    bool DriveReady() => _disc != null && _cddState is not (CddState.TrayOpen or CddState.NoDisc or CddState.ReadingToc);

    internal bool DriveBusy => _cddState is CddState.Seeking or CddState.ReadingToc or CddState.TrayOpen;

    // ---------------------------------------------------------------- the command and status nibbles

    // D/M (bit 8): 1 = ROM data, including stop and pause; 0 = music (Hardware Manual, FF8036h)
    ushort CddControl() => (ushort)(_cddControl & 0x0004 | (_cddState == CddState.Playing && _disc?.TrackAt(_cddLba) is { IsData: false } ? 0 : 0x100));

    void WriteCddControl(ushort v, int byteMask)
    {
        if ((byteMask & 1) != 0) _cddControl = v & 0x07;
    }

    static int Nib(byte[] n, int i) => n[i] & 0x0F;
    static int MsfLba(byte[] n, int at) =>
        Msf.ToLba(Nib(n, at) * 10 + Nib(n, at + 1), Nib(n, at + 2) * 10 + Nib(n, at + 3), Nib(n, at + 4) * 10 + Nib(n, at + 5));

    void CddCommandWritten()
    {
        var c = _cddCommand;
        int sum = 0;
        for (int i = 0; i < 9; i++) sum += c[i];
        if ((~sum & 0x0F) != (c[9] & 0x0F)) return; // a bad checksum is ignored
        CddCommandTrace?.Invoke(c, _cddStatus);
        switch (c[0])
        {
            case 0x0: break; // status
            case 0x1: CddStopCommand(); break;
            case 0x2: _cddReport = c[3] & 0x0F; if (_cddReport == 5) _cddReportTrack = Nib(c, 4) * 10 + Nib(c, 5); break;
            case 0x3:
                if (_disc != null) DrivePlay(MsfLba(c, 2), _disc.LeadOut, false);
                break;
            case 0x4: if (_disc != null) DriveSeek(MsfLba(c, 2)); break;
            case 0x6: CddPauseCommand(); break;
            case 0x7: DriveResume(); break;
            case 0x8: DriveScan(1); break;
            case 0x9: DriveScan(-1); break;
            case 0xC: DriveClose(); break;
            case 0xD: DriveOpen(); break;
        }
    }

    int _cddReportTrack = 1;

    /// <summary>Debug hook: every CDD command with a good checksum, with the status the BIOS saw when it sent it.</summary>
    [NonState] public Action<byte[], byte[]>? CddCommandTrace;

    int CddStatusCode() => _cddState switch
    {
        CddState.Stopped => 0x0,
        CddState.Playing => 0x1,
        CddState.Seeking => 0x2,
        CddState.Scanning => 0x3,
        CddState.Paused => 0x4,
        CddState.TrayOpen => 0x5,
        CddState.NoDisc => 0xB,
        _ => 0x9,
    };

    void PutMsf(int lba, bool relative, CdTrack? track)
    {
        int m, s, f;
        if (relative && track != null)
        {
            int rel = Math.Abs(lba - track.Start);
            (m, s, f) = (rel / 4500, rel / 75 % 60, rel % 75);
        }
        else (m, s, f) = Msf.FromLba(lba);
        var st = _cddStatus;
        st[2] = (byte)(m / 10); st[3] = (byte)(m % 10); st[4] = (byte)(s / 10); st[5] = (byte)(s % 10);
        st[6] = (byte)(f / 10); st[7] = (byte)(f % 10);
    }

    void UpdateCddStatus()
    {
        var st = _cddStatus;
        Array.Clear(st);
        st[0] = (byte)CddStatusCode();
        // while it reads the table of contents or seeks the drive has no report ready: report code F, the rest zero
        bool notReady = _cddState is CddState.ReadingToc or CddState.Seeking;
        st[1] = (byte)(notReady ? 0xF : _cddReport);
        var disc = _disc;
        if (disc != null && !notReady && _cddState is not (CddState.TrayOpen or CddState.NoDisc or CddState.ReadingToc)
            && !(_cddReport <= 2 && _cddNoPosition))
        {
            var track = disc.TrackAt(_cddLba);
            switch (_cddReport)
            {
                case 0: PutMsf(_cddLba, false, track); st[8] = (byte)(track is { IsData: true } ? 4 : 0); break;
                case 1: PutMsf(_cddLba, true, track); st[8] = (byte)(track is { IsData: true } ? 4 : 0); break;
                case 2:
                    {
                        int n = track?.Number ?? 0;
                        st[2] = (byte)(n / 10); st[3] = (byte)(n % 10); st[4] = (byte)(track != null && _cddLba < track.Start ? 0 : 1);
                        break;
                    }
                case 3: PutMsf(disc.LeadOut, false, null); break;
                case 4:
                    {
                        int first = disc.Tracks[0].Number, last = disc.Tracks[^1].Number;
                        st[2] = (byte)(first / 10); st[3] = (byte)(first % 10); st[4] = (byte)(last / 10); st[5] = (byte)(last % 10);
                        break;
                    }
                case 5:
                    {
                        var t = disc.Track(_cddReportTrack);
                        if (t != null)
                        {
                            PutMsf(t.Start, false, null);
                            if (t.IsData) st[6] |= 8;
                        }
                        st[8] = (byte)(_cddReportTrack % 10);
                        break;
                    }
            }
        }
        int sum = 0;
        for (int i = 0; i < 9; i++) sum += st[i];
        st[9] = (byte)(~sum & 0x0F);
    }

    // ---------------------------------------------------------------- the fader (FF8034h)

    ushort FaderRegister() => (ushort)((_volume != _volumeTarget ? 0x8000 : 0) | (_volumeTarget & 0x7FF) << 4 | _deemphasis);

    void WriteFader(ushort v, int byteMask)
    {
        if (byteMask != 3) return;
        _volumeTarget = Math.Min(0x400, (v >> 4) & 0x7FF);
        _deemphasis = v & 3;
    }

    /// <summary>FDRSET / FDRCHG of the built-in BIOS: a volume or master volume, and the step toward it per sample.</summary>
    internal void SetFader(int volume, bool master, int step)
    {
        volume = Math.Clamp(volume, 0, 0x400);
        if (master) { _masterVolume = volume; return; }
        _volumeTarget = volume;
        _volumeStep = Math.Max(1, step);
    }

    internal int Volume => _volume;
    internal int MasterVolume => _masterVolume;

    bool CddConsistent() => _cddStatus.Length == 10 && _cddCommand.Length == 10 && _cdda.Length == CddaRing && _cddaHead is >= 0 and < CddaRing
        && _cddaCount is >= 0 and <= CddaRing && _subcode.Length == 0x80 && Enum.IsDefined(_cddState) && Enum.IsDefined(_cddAfterSeek) && Enum.IsDefined(_cddAfterToc);
}
