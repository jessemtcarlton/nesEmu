using NesCore.Media;

namespace SaturnCore;

/// <summary>
/// The CD block (A-bus CS2, 25800000h-258FFFFFh): the SH-1 controller between the drive and the system, seen by the SH-2s as
/// the interrupt flags HIRQ and their mask, four command / response registers CR1-CR4 and a data port.
/// <para>No Sega manual for the CD block's host interface is public; this follows the community's public descriptions of
/// the command set (docs/cleanroom/SATURN.md), and every detail is (unverified) until a BIOS and discs show it.</para>
/// <list type="bullet">
/// <item>Commands: status, hardware information, the table of contents, session information, initialise (with the sector
/// speed), open, end of data transfer; play (by FAD or track and index, with an end, a repeat count and "unchanged"), seek
/// and pause; subcode Q; the drive's connection to a filter; filter range, subheader conditions, mode and connections, and the
/// reset of selectors; buffer size, sector counts, actual size, sector information; the sector length; get, delete, get-then-
/// delete, copy and move of sectors; authentication (a disc whose first sector carries the Saturn header counts as a Saturn
/// disc: an image has no security ring to check) and the MPEG card's absence.</item>
/// <item>A 200-sector buffer in 24 partitions, 24 filters by FAD range and mode 2 subheader (file, channel, submode, coding
/// information, reversed), their true and false connections.</item>
/// <item>The drive: one sector every 1/75 s (single speed) or 1/150 s (double), data sectors through the filters into the
/// buffer (BFUL when full, CSCT per sector, PEND at the end of the range), CD-DA sectors to the SCSP's external input.</item>
/// <item>The periodic report (SCDQ) about every 1/60 s while idle and every sector while playing.</item>
/// </list>
/// <para>The file system commands (70h-75h) are in CdBlock.Files.cs. Not yet: putting sectors (64h), the MPEG card, scan,
/// and the drive's seek times beyond a fixed delay.</para>
/// </summary>
public sealed partial class CdBlock
{
    [NonState] readonly SaturnBus _m;
    /// <summary>The disc in the drive (null: none; the tray reads as closed and empty).</summary>
    [NonState] public CdImage? Disc;

    public ushort Hirq, HirqMask;
    public readonly ushort[] Cr = new ushort[4];
    public readonly ushort[] Rr = new ushort[4];
    public bool Powered = true;
    /// <summary>The drive's status code (Busy 0, Pause 1, Standby 2, Play 3, Seek 4, Scan 5, Open 6, No disc 7).</summary>
    public byte Status = StatusPause;
    public int Fad = 150, PlayStart, PlayEnd, Repeat, RepeatMax;
    public bool Playing, DoubleSpeed = true;
    public int CdConnection = 0xFF, LastPartition = 0xFF;
    public int GetSize, PutSize;
    long _nextSector, _nextReport, _commandAt = -1;
    bool _commandWaiting, _responseUnread;
    bool _authenticated;

    public const byte StatusBusy = 0, StatusPause = 1, StatusStandby = 2, StatusPlay = 3, StatusSeek = 4, StatusOpen = 6, StatusNoDisc = 7, Reject = 0xFF;
    public const ushort Cmok = 1, Drdy = 2, Csct = 4, Bful = 8, Pend = 0x10, Dchg = 0x20, Esel = 0x40, Ehst = 0x80, Ecpy = 0x100,
        Efls = 0x200, Scdq = 0x400, Mped = 0x800, Mpcm = 0x1000, Mpst = 0x2000;

    // the buffer: 200 sectors of 2352 bytes with what the filters need
    public const int BufferSectors = 200, Partitions = 24, Filters = 24;
    public readonly byte[] Buffer = new byte[BufferSectors * 2352];
    public readonly int[] SectorFad = new int[BufferSectors];
    public readonly byte[] SectorFile = new byte[BufferSectors], SectorChan = new byte[BufferSectors], SectorSub = new byte[BufferSectors],
        SectorCoding = new byte[BufferSectors], SectorMode = new byte[BufferSectors];
    public readonly bool[] SectorUsed = new bool[BufferSectors];
    /// <summary>Each partition's sectors in order, as buffer slots, packed in <see cref="PartList"/> (count in <see cref="PartCount"/>).</summary>
    public readonly short[] PartList = new short[Partitions * BufferSectors];
    public readonly int[] PartCount = new int[Partitions];
    // filters
    public readonly int[] FilterFad = new int[Filters], FilterRange = new int[Filters];
    public readonly byte[] FilterMode = new byte[Filters], FilterFile = new byte[Filters], FilterChan = new byte[Filters],
        FilterSubMask = new byte[Filters], FilterSubVal = new byte[Filters], FilterCodMask = new byte[Filters], FilterCodVal = new byte[Filters],
        FilterTrue = new byte[Filters], FilterFalse = new byte[Filters];

    // the data transfer in progress
    readonly ushort[] _xfer = new ushort[BufferSectors * 1176 + 512];
    public int XferLength, XferPos;
    /// <summary>A get-then-delete's partition, first sector and count (deleted at End data transfer), or -1.</summary>
    public int XferDeletePart = -1, XferDeleteFirst, XferDeleteCount;
    int _actualSize;
    /// <summary>CD-DA samples for the SCSP (interleaved stereo, 44.1 kHz), a ring.</summary>
    [NonState] public readonly short[] CdDa = new short[1176 * 16];
    [NonState] public int CdDaWrite, CdDaRead;

    /// <summary>Called after each command with its CR1-CR4 and the answer (tests and the boot probe; null in the apps).</summary>
    [NonState] public Action<ushort[], ushort[]>? CommandDone;

    internal CdBlock(SaturnBus m) => _m = m;

    public void Reset()
    {
        Hirq = (ushort)(Cmok | Esel | Ehst | Ecpy | Efls | Scdq);
        HirqMask = 0;
        // the block's sign-on in the response registers: "CDBLOCK" (unverified)
        Rr[0] = 0x0043; Rr[1] = 0x4442; Rr[2] = 0x4C4F; Rr[3] = 0x434B;
        Status = Disc == null ? StatusNoDisc : StatusPause;
        Fad = 150;
        Playing = false;
        CdConnection = 0xFF;
        LastPartition = 0xFF;
        GetSize = PutSize = 0;
        _nextSector = _nextReport = 0;
        _commandAt = -1;
        _commandWaiting = _responseUnread = false;
        _authenticated = false;
        ResetFiles();
        Array.Clear(SectorUsed);
        Array.Clear(PartCount);
        for (int f = 0; f < Filters; f++) ResetFilter(f, true);
        XferLength = XferPos = 0;
        XferDeletePart = -1;
        CdDaWrite = CdDaRead = 0;
    }

    void ResetFilter(int f, bool connections)
    {
        FilterFad[f] = 0; FilterRange[f] = 0; FilterMode[f] = 0;
        FilterFile[f] = FilterChan[f] = FilterSubMask[f] = FilterSubVal[f] = FilterCodMask[f] = FilterCodVal[f] = 0;
        if (connections) { FilterTrue[f] = (byte)f; FilterFalse[f] = 0xFF; }
    }

    public bool IsConsistent() => Cr.Length == 4 && Rr.Length == 4 && PartCount.Length == Partitions && XferPos >= 0
        && XferLength <= _xfer.Length && XferPos <= XferLength;

    internal void SetPower(bool on) => Powered = on;

    /// <summary>A disc goes in (or out: null).</summary>
    public void Insert(CdImage? disc)
    {
        Disc = disc;
        Status = disc == null ? StatusNoDisc : StatusPause;
        Playing = false;
        Hirq |= Dchg;
    }

    // ------------------------------------------------------------------ host registers

    public ushort Read16(uint p)
    {
        if ((p & 0xF8000) is 0x18000 or 0x98000) return ReadData();
        switch (p & 0x3F)
        {
            case 0x08: return Hirq;
            case 0x0C: return HirqMask;
            case 0x18: return Rr[0];
            case 0x1C: return Rr[1];
            case 0x20: return Rr[2];
            case 0x24: _responseUnread = false; return Rr[3];
            default: return 0;
        }
    }

    public uint Read32(uint p)
    {
        if ((p & 0xF8000) is 0x18000 or 0x98000) return (uint)(ReadData() << 16 | ReadData());
        return (uint)(Read16(p) << 16 | Read16(p + 2));
    }

    public void Write16(uint p, ushort v)
    {
        switch (p & 0x3F)
        {
            case 0x08: Hirq &= v; UpdateIrq(); break;
            case 0x0C: HirqMask = v; UpdateIrq(); break;
            case 0x18: Cr[0] = v; break;
            case 0x1C: Cr[1] = v; break;
            case 0x20: Cr[2] = v; break;
            case 0x24:
                Cr[3] = v;
                // the command starts once CR4 is written; its answer comes a little later
                _commandWaiting = true;
                _commandAt = _m.Now + 1500;
                Hirq &= unchecked((ushort)~Cmok);
                break;
        }
    }

    public void Write32(uint p, uint v)
    {
        Write16(p, (ushort)(v >> 16));
        Write16(p + 2, (ushort)v);
    }

    ushort ReadData()
    {
        if (XferPos >= XferLength) return 0;
        return _xfer[XferPos++];
    }

    void UpdateIrq()
    {
        if ((Hirq & HirqMask) != 0) _m.Scu.Raise(16); // the A-bus's external interrupt 0 (unverified)
    }

    void Flag(ushort bits)
    {
        Hirq |= bits;
        UpdateIrq();
    }

    // ------------------------------------------------------------------ time

    internal void Run(long now)
    {
        if (!Powered) return;
        if (_commandWaiting && now >= _commandAt)
        {
            _commandWaiting = false;
            Execute();
            CommandDone?.Invoke(Cr, Rr);
            _responseUnread = true;
            Flag(Cmok);
        }
        long period = _m.ClockHz / (DoubleSpeed ? 150 : 75);
        if (Playing && now >= _nextSector)
        {
            _nextSector = now + period;
            ReadSector();
        }
        if (now >= _nextReport)
        {
            _nextReport = now + (Playing ? period : _m.ClockHz / 60);
            if (!_responseUnread && !_commandWaiting)
            {
                StandardReport(0x20);
                Flag(Scdq);
            }
        }
    }

    // ------------------------------------------------------------------ the drive

    void ReadSector()
    {
        if (Disc == null) { Playing = false; Status = StatusNoDisc; return; }
        if (Fad >= PlayEnd)
        {
            if (Repeat < RepeatMax || RepeatMax == 0xF) { Repeat++; Fad = PlayStart; }
            else
            {
                Playing = false;
                Status = StatusPause;
                if (FileReading) { FileReading = false; Flag(Efls); }
                Flag(Pend);
                return;
            }
        }
        int lba = Fad - 150;
        var t = Disc.TrackAt(lba);
        // a full buffer pauses the drive on this sector until the host frees one (ST-162 6.2.2: "Pause occurs if the CD
        // buffer becomes full while reading files. If a space can be created, pause is canceled")
        if (t is { IsData: true } && CdConnection != 0xFF && FreeSlot() < 0)
        {
            Status = StatusPause;
            Flag(Bful);
            return;
        }
        Status = StatusPlay;
        Span<byte> raw = stackalloc byte[2352];
        bool ok = Disc.ReadRaw(lba, raw);
        Fad++;
        if (!ok) return;
        if (t is { IsData: false })
        {
            // CD-DA to the SCSP's external input
            for (int i = 0; i < 1176; i++)
            {
                CdDa[CdDaWrite] = (short)(raw[i * 2] | raw[i * 2 + 1] << 8);
                CdDaWrite = (CdDaWrite + 1) % CdDa.Length;
            }
            return;
        }
        if (CdConnection == 0xFF) return;
        int slot = FreeSlot();
        if (slot < 0) { Flag(Bful); return; }
        raw.CopyTo(Buffer.AsSpan(slot * 2352, 2352));
        SectorFad[slot] = Fad - 1;
        int mode = raw[15];
        SectorMode[slot] = (byte)mode;
        if (mode == 2) { SectorFile[slot] = raw[16]; SectorChan[slot] = raw[17]; SectorSub[slot] = raw[18]; SectorCoding[slot] = raw[19]; }
        else SectorFile[slot] = SectorChan[slot] = SectorSub[slot] = SectorCoding[slot] = 0;
        int part = Route(CdConnection, slot);
        if (part < 0) return;
        SectorUsed[slot] = true;
        PartList[part * BufferSectors + PartCount[part]++] = (short)slot;
        LastPartition = part;
        Flag(Csct);
        if (FreeCount() == 0) Flag(Bful);
    }

    /// <summary>The partition a sector ends in from <paramref name="filter"/> (following false connections), or -1.</summary>
    int Route(int filter, int slot)
    {
        for (int hops = 0; hops < Filters && filter is >= 0 and < Filters; hops++)
        {
            if (Passes(filter, slot)) return FilterTrue[filter] < Partitions ? FilterTrue[filter] : -1;
            filter = FilterFalse[filter] == 0xFF ? -1 : FilterFalse[filter];
        }
        return -1;
    }

    bool Passes(int f, int slot)
    {
        int mode = FilterMode[f];
        if ((mode & 0x40) != 0)
        {
            int fad = SectorFad[slot];
            if (fad < FilterFad[f] || fad >= FilterFad[f] + FilterRange[f]) return false;
        }
        bool sub = true;
        if ((mode & 0x01) != 0 && SectorFile[slot] != FilterFile[f]) sub = false;
        if ((mode & 0x02) != 0 && SectorChan[slot] != FilterChan[f]) sub = false;
        if ((mode & 0x04) != 0 && (SectorSub[slot] & FilterSubMask[f]) != FilterSubVal[f]) sub = false;
        if ((mode & 0x08) != 0 && (SectorCoding[slot] & FilterCodMask[f]) != FilterCodVal[f]) sub = false;
        if ((mode & 0x10) != 0 && (mode & 0x0F) != 0) sub = !sub;
        return sub;
    }

    int FreeSlot()
    {
        for (int i = 0; i < BufferSectors; i++) if (!SectorUsed[i]) return i;
        return -1;
    }

    int FreeCount()
    {
        int n = 0;
        for (int i = 0; i < BufferSectors; i++) if (!SectorUsed[i]) n++;
        return n;
    }

    // ------------------------------------------------------------------ commands

    void Respond(int r1, int r2, int r3, int r4)
    {
        Rr[0] = (ushort)r1; Rr[1] = (ushort)r2; Rr[2] = (ushort)r3; Rr[3] = (ushort)r4;
    }

    /// <summary>The usual answer: the status and position (CR1 status, flags and repeat; CR2 control / ADR and track; CR3 index
    /// and FAD high; CR4 FAD low).</summary>
    void StandardReport(int flags = 0)
    {
        int track = 0, ctrl = 0x41, index = 1;
        if (Disc != null && Disc.TrackAt(Fad - 150) is { } t) { track = t.Number; ctrl = t.Control << 4 | 1; }
        else if (Disc == null) { track = 0xFF; index = 0xFF; ctrl = 0xFF; }
        Respond((Status | flags) << 8 | Math.Min(Repeat, 15), ctrl << 8 | track, index << 8 | (Fad >> 16 & 0xFF), Fad & 0xFFFF);
    }

    void RejectCommand() => Respond(Reject << 8, 0, 0, 0);

    void Execute()
    {
        int cmd = Cr[0] >> 8;
        int c1 = Cr[0] & 0xFF;
        switch (cmd)
        {
            case 0x00: StandardReport(); break;
            case 0x01: Respond(Status << 8, 0x0201, 0, 0x0400); break; // hardware flags and versions (unverified)
            case 0x02: GetToc(); break;
            case 0x03:
                {
                    int lead = (Disc?.LeadOut ?? 0) + 150;
                    // a session's start is answered as 0: answered as FAD 150 the BIOS read its IP at FAD 300 (it adds the
                    // 2-second lead-in itself; docs/cleanroom/SATURN.md, unverified what the block answers)
                    if (c1 == 0) Respond(Status << 8, 0, 0x0100 | (lead >> 16 & 0xFF), lead & 0xFFFF);
                    else Respond(Status << 8, 0, (c1 == 1 ? 0x0100 : 0xFF00), c1 == 1 ? 0 : 0xFFFF);
                    break;
                }
            case 0x04: // initialise: bit 0 resets the software, bits 4-5 the speed (unverified)
                if ((c1 & 1) != 0) { Array.Clear(SectorUsed); Array.Clear(PartCount); }
                DoubleSpeed = (c1 & 0x30) != 0x10;
                Playing = false;
                Status = Disc == null ? StatusNoDisc : StatusPause;
                StandardReport();
                Flag(Esel);
                break;
            case 0x05: Playing = false; Status = StatusOpen; StandardReport(); Flag(Efls); break;
            case 0x06: EndTransfer(); break;
            case 0x10: Play(); break;
            case 0x11: Seek(); break;
            case 0x20: Subcode(c1); break;
            case 0x30: CdConnection = Cr[2] >> 8; StandardReport(); Flag(Esel); break;
            case 0x31: Respond(Status << 8, 0, CdConnection << 8, 0); break;
            case 0x32: Respond(Status << 8, 0, LastPartition << 8, 0); break;
            case 0x40: { int f = Cr[2] >> 8; if (f < Filters) { FilterFad[f] = c1 << 16 | Cr[1]; FilterRange[f] = (Cr[2] & 0xFF) << 16 | Cr[3]; } StandardReport(); Flag(Esel); break; }
            case 0x41: { int f = Math.Min(Cr[2] >> 8, Filters - 1); Respond(Status << 8 | FilterFad[f] >> 16, FilterFad[f] & 0xFFFF, f << 8 | (FilterRange[f] >> 16 & 0xFF), FilterRange[f] & 0xFFFF); break; }
            case 0x42:
                {
                    int f = Cr[2] >> 8;
                    if (f < Filters)
                    {
                        FilterChan[f] = (byte)c1; FilterSubMask[f] = (byte)(Cr[1] >> 8); FilterCodMask[f] = (byte)Cr[1];
                        FilterFile[f] = (byte)Cr[2]; FilterSubVal[f] = (byte)(Cr[3] >> 8); FilterCodVal[f] = (byte)Cr[3];
                    }
                    StandardReport(); Flag(Esel); break;
                }
            case 0x43: { int f = Math.Min(Cr[2] >> 8, Filters - 1); Respond(Status << 8 | FilterChan[f], FilterSubMask[f] << 8 | FilterCodMask[f], f << 8 | FilterFile[f], FilterSubVal[f] << 8 | FilterCodVal[f]); break; }
            case 0x44:
                {
                    int f = Cr[2] >> 8;
                    if (f < Filters) { if ((c1 & 0x80) != 0) ResetFilter(f, false); else FilterMode[f] = (byte)c1; }
                    StandardReport(); Flag(Esel); break;
                }
            case 0x45: { int f = Math.Min(Cr[2] >> 8, Filters - 1); Respond(Status << 8 | FilterMode[f], 0, f << 8, 0); break; }
            case 0x46:
                {
                    int f = Cr[2] >> 8;
                    if (f < Filters)
                    {
                        if ((c1 & 1) != 0) FilterTrue[f] = (byte)(Cr[1] >> 8);
                        if ((c1 & 2) != 0) FilterFalse[f] = (byte)Cr[1];
                    }
                    StandardReport(); Flag(Esel); break;
                }
            case 0x47: { int f = Math.Min(Cr[2] >> 8, Filters - 1); Respond(Status << 8, FilterTrue[f] << 8 | FilterFalse[f], f << 8, 0); break; }
            case 0x48: ResetSelector(c1, Cr[2] >> 8); break;
            case 0x50: Respond(Status << 8, FreeCount(), Partitions << 8, BufferSectors); break;
            case 0x51: { int p = Cr[2] >> 8; Respond(Status << 8, 0, 0, p < Partitions ? PartCount[p] : 0); break; }
            case 0x52: CalculateSize(); break;
            case 0x53: Respond(Status << 8 | (_actualSize >> 16 & 0xFF), _actualSize & 0xFFFF, 0, 0); break;
            case 0x54: SectorInfo(); break;
            case 0x60:
                if (c1 != 0xFF) GetSize = c1 & 3;
                if (Cr[1] >> 8 != 0xFF) PutSize = (Cr[1] >> 8) & 3;
                StandardReport(); Flag(Esel); break;
            case 0x61: GetSectors(false); break;
            case 0x62: DeleteSectors(); break;
            case 0x63: GetSectors(true); break;
            case 0x65: case 0x66: CopySectors(cmd == 0x66); break;
            case 0x67: Respond(Status << 8, 0, 0, 0); break;
            case 0x70: ChangeDirectory(false); break;
            case 0x71: ChangeDirectory(true); break;
            case 0x72: FileScope(); break;
            case 0x73: FileInfo(); break;
            case 0x74: ReadFile(); break;
            case 0x75: FileReading = false; StandardReport(); Flag(Efls); break;
            case 0xE0:
                // authentication of the disc (CR2 0) or the MPEG card (1): the answer comes with the flags
                _authenticated = Cr[1] == 0 && IsSaturnDisc();
                StandardReport();
                Flag((ushort)(Cr[1] == 0 ? Efls | Csct : Mped));
                break;
            case 0xE1: Respond(Status << 8, Cr[1] == 0 ? (_authenticated ? 4 : Disc == null ? 0 : Disc.FirstDataTrack == null ? 1 : 2) : 0, 0, 0); break;
            default: RejectCommand(); break;
        }
    }

    /// <summary>A disc whose first data sector starts "SEGA SEGASATURN " (the system ID of the boot area).</summary>
    public bool IsSaturnDisc()
    {
        if (Disc?.FirstDataTrack is not { } t) return false;
        Span<byte> user = stackalloc byte[2048];
        if (!Disc.ReadUser(t.Start, user)) return false;
        return user[..16].SequenceEqual("SEGA SEGASATURN "u8);
    }

    void GetToc()
    {
        // 102 long words: tracks 1-99 (control / ADR in bits 31-24, FAD), then the first track, the last track, the lead-out
        Array.Clear(_xfer, 0, 204);
        if (Disc != null)
        {
            foreach (var t in Disc.Tracks)
            {
                if (t.Number is < 1 or > 99) continue;
                int fad = t.Start + 150;
                int ca = t.Control << 4 | 1;
                _xfer[(t.Number - 1) * 2] = (ushort)(ca << 8 | fad >> 16);
                _xfer[(t.Number - 1) * 2 + 1] = (ushort)fad;
            }
            for (int i = 0; i < 99; i++)
                if (_xfer[i * 2] == 0 && _xfer[i * 2 + 1] == 0) { _xfer[i * 2] = 0xFFFF; _xfer[i * 2 + 1] = 0xFFFF; }
            var first = Disc.Tracks[0];
            var last = Disc.Tracks[^1];
            _xfer[99 * 2] = (ushort)((first.Control << 4 | 1) << 8 | first.Number);
            _xfer[100 * 2] = (ushort)((last.Control << 4 | 1) << 8 | last.Number);
            int lead = Disc.LeadOut + 150;
            _xfer[101 * 2] = (ushort)((last.Control << 4 | 1) << 8 | lead >> 16);
            _xfer[101 * 2 + 1] = (ushort)lead;
        }
        else for (int i = 0; i < 204; i++) _xfer[i] = 0xFFFF;
        XferLength = 204;
        XferPos = 0;
        XferDeletePart = -1;
        Respond(Status << 8, 204, 0, 0);
        Flag(Drdy);
    }

    void EndTransfer()
    {
        int words = XferLength > 0 ? XferPos : 0xFFFFFF;
        if (XferDeletePart >= 0) { Delete(XferDeletePart, XferDeleteFirst, XferDeleteCount); XferDeletePart = -1; Flag(Ehst); }
        XferLength = XferPos = 0;
        Respond(Status << 8 | (words >> 16 & 0xFF), words & 0xFFFF, 0, 0);
        Hirq &= unchecked((ushort)~Drdy);
    }

    int TrackStartFad(int track) => Disc?.Track(track) is { } t ? t.Start + 150 : 150;
    int TrackEndFad(int track) => Disc?.Track(track) is { } t ? t.Start + t.Length + 150 : (Disc?.LeadOut ?? 0) + 150;

    void Play()
    {
        int start = (Cr[0] & 0xFF) << 16 | Cr[1];
        int end = (Cr[2] & 0xFF) << 16 | Cr[3];
        int mode = Cr[2] >> 8;
        if (start != 0xFFFFFF)
        {
            if ((start & 0x800000) != 0) PlayStart = start & 0x7FFFFF;
            else PlayStart = start == 0 ? 150 : TrackStartFad(start >> 8 & 0xFF);
            Fad = PlayStart;
        }
        if (end != 0xFFFFFF)
        {
            if ((end & 0x800000) != 0) PlayEnd = PlayStart + (end & 0x7FFFFF);
            else PlayEnd = end == 0 ? (Disc?.LeadOut ?? 0) + 150 : TrackEndFad(end >> 8 & 0xFF);
        }
        if (mode != 0xFF) { RepeatMax = mode & 0xF; Repeat = 0; }
        if (Disc == null) { Status = StatusNoDisc; StandardReport(); return; }
        Playing = true;
        Status = StatusSeek;
        _nextSector = _m.Now + _m.ClockHz / 100; // a fixed seek time (unverified)
        StandardReport();
    }

    void Seek()
    {
        int pos = (Cr[0] & 0xFF) << 16 | Cr[1];
        Playing = false;
        if (pos != 0xFFFFFF)
        {
            if ((pos & 0x800000) != 0) Fad = pos & 0x7FFFFF;
            else if (pos == 0) { Status = StatusStandby; StandardReport(); return; }
            else Fad = TrackStartFad(pos >> 8 & 0xFF);
        }
        Status = Disc == null ? StatusNoDisc : StatusPause;
        StandardReport();
    }

    void Subcode(int type)
    {
        if (type != 0 || Disc == null) { Respond(Status << 8, 0, 0, 0); return; }
        Span<byte> q = stackalloc byte[12];
        Disc.SubQ(Fad - 150, q);
        for (int i = 0; i < 5; i++) _xfer[i] = (ushort)(q[i * 2] << 8 | q[i * 2 + 1]);
        XferLength = 5;
        XferPos = 0;
        XferDeletePart = -1;
        Respond(Status << 8, 5, 0, 0);
        Flag(Drdy);
    }

    void ResetSelector(int flags, int part)
    {
        if (flags == 0)
        {
            if (part < Partitions) Delete(part, 0, PartCount[part]);
        }
        else
        {
            if ((flags & 0x04) != 0 || (flags & 0x80) != 0) for (int p = 0; p < Partitions; p++) Delete(p, 0, PartCount[p]);
            if ((flags & 0x40) != 0) for (int f = 0; f < Filters; f++) ResetFilter(f, false);
            if ((flags & 0x10) != 0) for (int f = 0; f < Filters; f++) { FilterTrue[f] = (byte)f; FilterFalse[f] = 0xFF; }
            if ((flags & 0x08) != 0) CdConnection = 0xFF;
        }
        StandardReport();
        Flag(Esel);
    }

    void Delete(int part, int first, int count)
    {
        if (part is < 0 or >= Partitions) return;
        int n = PartCount[part];
        if (first == 0xFFFF) first = n - 1;
        if (count == 0xFFFF) count = n - first;
        first = Math.Clamp(first, 0, n);
        count = Math.Clamp(count, 0, n - first);
        var list = PartList.AsSpan(part * BufferSectors, BufferSectors);
        for (int i = first; i < first + count; i++) SectorUsed[list[i]] = false;
        list.Slice(first + count, n - first - count).CopyTo(list[first..]);
        PartCount[part] = n - count;
    }

    static readonly int[] SizeBytes = [2048, 2336, 2340, 2352];

    void CalculateSize()
    {
        int part = Cr[2] >> 8, first = Cr[1], count = Cr[3];
        _actualSize = 0;
        if (part < Partitions)
        {
            int n = PartCount[part];
            if (first == 0xFFFF) first = n - 1;
            if (count == 0xFFFF) count = n - first;
            count = Math.Clamp(count, 0, Math.Max(0, n - first));
            _actualSize = count * SizeBytes[GetSize] / 2;
        }
        StandardReport();
        Flag(Esel);
    }

    void SectorInfo()
    {
        int part = Cr[2] >> 8, pos = Cr[1] & 0xFF;
        if (part >= Partitions || pos >= PartCount[part]) { RejectCommand(); return; }
        int s = PartList[part * BufferSectors + pos];
        Respond(Status << 8 | (SectorFad[s] >> 16 & 0xFF), SectorFad[s] & 0xFFFF, SectorFile[s] << 8 | SectorChan[s], SectorSub[s] << 8 | SectorCoding[s]);
        Flag(Esel);
    }

    void GetSectors(bool delete)
    {
        int part = Cr[2] >> 8, first = Cr[1], count = Cr[3];
        if (part >= Partitions) { RejectCommand(); return; }
        int n = PartCount[part];
        if (first == 0xFFFF) first = n - 1;
        if (count == 0xFFFF) count = n - first;
        if (first < 0 || first >= n || count <= 0) { RejectCommand(); return; }
        count = Math.Min(count, n - first);
        int size = SizeBytes[GetSize];
        // 2048 bytes from 16 (mode 1) or 24 (mode 2), 2336 from 16, 2340 from 12, 2352 from 0
        int words = 0;
        for (int i = 0; i < count; i++)
        {
            int s = PartList[part * BufferSectors + first + i];
            int from = size switch { 2048 => SectorMode[s] == 2 ? 24 : 16, 2336 => 16, 2340 => 12, _ => 0 };
            var src = Buffer.AsSpan(s * 2352 + from, size);
            for (int b = 0; b < size; b += 2) _xfer[words++] = (ushort)(src[b] << 8 | src[b + 1]);
        }
        XferLength = words;
        XferPos = 0;
        if (delete) { XferDeletePart = part; XferDeleteFirst = first; XferDeleteCount = count; }
        else XferDeletePart = -1;
        StandardReport();
        Flag((ushort)(Drdy | Ehst));
    }

    void DeleteSectors()
    {
        int part = Cr[2] >> 8;
        if (part >= Partitions) { RejectCommand(); return; }
        Delete(part, Cr[1], Cr[3]);
        StandardReport();
        Flag(Ehst);
    }

    void CopySectors(bool move)
    {
        int dest = Cr[0] & 0xFF, part = Cr[2] >> 8, first = Cr[1], count = Cr[3];
        if (part >= Partitions || dest >= Partitions) { RejectCommand(); return; }
        int n = PartCount[part];
        if (first == 0xFFFF) first = n - 1;
        if (count == 0xFFFF) count = n - first;
        count = Math.Clamp(count, 0, Math.Max(0, n - first));
        for (int i = 0; i < count; i++)
        {
            int s = PartList[part * BufferSectors + first + i];
            int d = s;
            if (!move)
            {
                d = FreeSlot();
                if (d < 0) break;
                Buffer.AsSpan(s * 2352, 2352).CopyTo(Buffer.AsSpan(d * 2352, 2352));
                SectorFad[d] = SectorFad[s]; SectorFile[d] = SectorFile[s]; SectorChan[d] = SectorChan[s];
                SectorSub[d] = SectorSub[s]; SectorCoding[d] = SectorCoding[s]; SectorMode[d] = SectorMode[s];
                SectorUsed[d] = true;
            }
            PartList[dest * BufferSectors + PartCount[dest]++] = (short)d;
        }
        if (move)
        {
            // the moved sectors leave their partition without being freed
            var list = PartList.AsSpan(part * BufferSectors, BufferSectors);
            list.Slice(first + count, n - first - count).CopyTo(list[first..]);
            PartCount[part] = n - count;
        }
        StandardReport();
        Flag(Ecpy);
    }

    public void AfterStateLoad()
    {
        if (XferPos > XferLength) XferPos = XferLength;
    }
}
