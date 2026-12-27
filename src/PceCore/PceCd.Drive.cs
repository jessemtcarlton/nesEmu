using NesCore.Media;

namespace PceCore;

// The CD-ROM drive behind 1800h / 1801h: a SCSI-like target. Writing 1800h selects it; it then asks (REQ) for the command bytes
// (C/D set), which the host puts on 1801h and acknowledges with 1802h bit 7 (ACK raised, then dropped); a read sends the sectors'
// bytes (I/O set) the same way, one per acknowledge (or per read of 1808h, which acknowledges by itself); then a status byte (C/D
// and I/O) and a message byte (MSG too), and the bus is free again. 1800h reads BSY, REQ, MSG, C/D, I/O in bits 7-3 (pcetech.txt
// lists the registers; the phases are those of SCSI-2's bus; the command set is in docs/cleanroom/PCECD.md).
public sealed partial class PceCd
{
    /// <summary>The bus phases.</summary>
    public enum Phase : byte { Free, Command, Busy, DataIn, Status, Message }

    /// <summary>What the drive does when its timer runs out.</summary>
    enum DriveOp : byte { None, Read, Status, Reply, Search }

    const int Idle = int.MaxValue;
    /// <summary>Master clocks per second (the console's 21.477 MHz, rounded) and per sector at the drive's single speed (75 a second).</summary>
    const int MasterHz = 21477273, SectorClocks = MasterHz / 75;
    /// <summary>A command without a seek: about a millisecond (unverified).</summary>
    const int CommandClocks = MasterHz / 1000;

    Phase _phase;
    bool _req, _resetLine;
    byte _bus, _hostData;
    readonly byte[] _command = new byte[16];
    int _commandLen;
    DriveOp _driveOp;
    int _driveTimer = Idle;
    byte _status;
    // the sector (or a command's reply) being sent
    readonly byte[] _sector = new byte[CdImage.UserDataSize];
    int _sectorPos, _sectorLen;
    bool _replying, _sectorPending;
    int _readLba, _sectorsLeft;
    /// <summary>Where the head is (the seek time's start).</summary>
    int _headLba;
    readonly byte[] _reply = new byte[16];
    int _replyPos, _replyLen;
    // an audio search waiting for its seek: where, and whether to play then
    int _searchLba;
    bool _searchPlay;

    /// <summary>The phase the drive's bus is in (tests, the debugger).</summary>
    public Phase BusPhase => _phase;

    void ResetDrive()
    {
        _phase = Phase.Free; _req = false; _resetLine = false; _bus = 0; _hostData = 0;
        _commandLen = 0; _driveOp = DriveOp.None; _driveTimer = Idle; _status = 0;
        _sectorPos = _sectorLen = 0; _replying = false; _sectorPending = false; _readLba = 0; _sectorsLeft = 0; _headLba = 0;
        _replyPos = _replyLen = 0; _searchLba = 0; _searchPlay = false;
    }

    /// <summary>The reset line (1804h bit 2): the drive drops what it was doing and frees the bus; the CD-DA stops.</summary>
    void ResetDriveLine()
    {
        _phase = Phase.Free; _req = false; _commandLen = 0; _driveOp = DriveOp.None; _driveTimer = Idle;
        _sectorPending = false; _sectorsLeft = 0; _sectorPos = _sectorLen = 0;
        _cdda = CddaState.Off;
        SetFlag(IrqTransferReady | IrqTransferDone, false);
    }

    byte DriveStatus()
    {
        int v = 0;
        if (_phase != Phase.Free) v |= 0x80;
        if (_req) v |= 0x40;
        if (_phase == Phase.Message) v |= 0x20;
        if (_phase is Phase.Command or Phase.Status or Phase.Message) v |= 0x10;
        if (_phase is Phase.DataIn or Phase.Status or Phase.Message) v |= 0x08;
        return (byte)v;
    }

    /// <summary>1800h written: the host selects the drive, which asks for a command.</summary>
    void Select()
    {
        if (_phase != Phase.Free) return;
        _phase = Phase.Command;
        _commandLen = 0;
        _req = true;
        SetFlag(IrqTransferDone, false);
    }

    void AckRise()
    {
        if (!_req) return;
        if (_phase == Phase.Command && _commandLen < _command.Length) _command[_commandLen++] = _hostData;
        _req = false;
    }

    void AckFall()
    {
        switch (_phase)
        {
            case Phase.Command:
                if (_req) return;
                if (_commandLen >= CommandLength(_command[0])) Execute();
                else _req = true;
                break;
            case Phase.DataIn:
                if (_req) return;
                NextDataByte();
                break;
            case Phase.Status:
                if (_req) return;
                _phase = Phase.Message;
                _bus = 0;
                _req = true;
                break;
            case Phase.Message:
                if (_req) return;
                _phase = Phase.Free;
                SetFlag(IrqTransferDone, false);
                break;
        }
    }

    /// <summary>A read of 1808h: the byte on the bus is taken and acknowledged in one go.</summary>
    void AckByte()
    {
        AckRise();
        AckFall();
    }

    void NextDataByte()
    {
        if (++_sectorPos < _sectorLen) { _bus = _sector[_sectorPos]; _req = true; return; }
        Drained();
    }

    /// <summary>The host has taken the whole sector (or reply).</summary>
    void Drained()
    {
        _req = false;
        SetFlag(IrqTransferReady, false);
        if (_replying) { _replying = false; EnterStatus(0); return; }
        if (_sectorPending) { _sectorPending = false; Deliver(); return; }
        if (_sectorsLeft == 0 && _driveOp != DriveOp.Read) { EnterStatus(_status); return; }
        _phase = Phase.Busy; // the next sector is still on its way
    }

    static int CommandLength(byte op) => op < 0x20 ? 6 : 10;

    void EnterStatus(byte status)
    {
        _phase = Phase.Status;
        _bus = status;
        _req = true;
        _driveOp = DriveOp.None;
        _driveTimer = Idle;
        SetFlag(IrqTransferDone, true);
    }

    void After(DriveOp op, int clocks)
    {
        _phase = Phase.Busy;
        _driveOp = op;
        _driveTimer = Math.Max(1, clocks);
    }

    /// <summary>Seek time from the head's place to sector <paramref name="to"/>: 16 ms plus 1 ms for every 400 sectors of the distance, at
    /// most about 0.8 s (a model, unverified).</summary>
    static int SeekClocks(int from, int to)
    {
        int d = Math.Min(Math.Abs(to - from), 300000);
        return (int)((16 + d / 400) * (long)MasterHz / 1000);
    }

    void Execute()
    {
        var c = _command;
        _status = 0;
        NoteCommand(c[0]);
        switch (c[0])
        {
            case 0x00: // TEST UNIT READY
                After(DriveOp.Status, CommandClocks);
                break;
            case 0x03: // REQUEST SENSE: no error to report
                Reply(10);
                break;
            case 0x08: // READ (6): the logical block address and a count of sectors (0 = 256)
                {
                    int lba = (c[1] & 0x1F) << 16 | c[2] << 8 | c[3];
                    int count = c[4] == 0 ? 256 : c[4];
                    _cdda = CddaState.Off; // reading data stops the CD-DA
                    _readLba = lba; _sectorsLeft = count; _sectorPending = false;
                    After(DriveOp.Read, SeekClocks(_headLba, lba) + SectorClocks);
                    break;
                }
            case 0xD8: // AUDIO TRACK SEARCH: where to play from; byte 1 bit 0 plays from there, else the drive waits paused
                {
                    _searchLba = AudioAddress(c[9], c[2], c[3], c[4], false);
                    _searchPlay = (c[1] & 1) != 0;
                    After(DriveOp.Search, SeekClocks(_headLba, _searchLba));
                    break;
                }
            case 0xD9: // AUDIO PLAY: to where, and the mode (1 = repeat, 2 = play and interrupt at the end, 0 and 3 = play once; unverified)
                {
                    int end = AudioAddress(c[9], c[2], c[3], c[4], true);
                    StartPlay(end, c[1] & 3);
                    After(DriveOp.Status, CommandClocks);
                    break;
                }
            case 0xDA: // PAUSE
                if (_cdda == CddaState.Playing) _cdda = CddaState.Paused;
                After(DriveOp.Status, CommandClocks);
                break;
            case 0xDD: // READ SUBCHANNEL Q
                SubQReply();
                break;
            case 0xDE: // GET DIRECTORY INFORMATION
                DirInfoReply(c[1], c[2]);
                break;
            default:
                _status = 2; // CHECK CONDITION
                After(DriveOp.Status, CommandClocks);
                break;
        }
    }

    /// <summary>A position of the audio commands: byte 9's top two bits say how bytes 2-4 give it (00 a sector number, 40h a BCD
    /// minute / second / frame, 80h a BCD track number, C0h the end of the disc). An end at a track is that track's start.</summary>
    int AudioAddress(byte type, byte a, byte b, byte f, bool end)
    {
        switch (type & 0xC0)
        {
            case 0x00: return Math.Clamp(a << 16 | b << 8 | f, 0, Disc.LeadOut);
            case 0x40:
                {
                    int lba = Msf.FromBcd(a) * 4500 + Msf.FromBcd(b) * 75 + Msf.FromBcd(f) - Msf.LeadInOffset;
                    return Math.Clamp(lba, 0, Disc.LeadOut);
                }
            case 0x80:
                {
                    int n = Msf.FromBcd(a);
                    var t = Disc.Track(n);
                    if (t != null) return t.Start;
                    return end ? Disc.LeadOut : Disc.Tracks[0].Start;
                }
            default: return Disc.LeadOut;
        }
    }

    void Reply(int length)
    {
        _replyLen = length;
        _replyPos = 0;
        After(DriveOp.Reply, CommandClocks);
    }

    void SubQReply()
    {
        Array.Clear(_reply);
        Span<byte> q = stackalloc byte[12];
        int lba = _cdda == CddaState.Off ? _headLba : _cddaLba;
        Disc.SubQ(Math.Clamp(lba, 0, Math.Max(0, Disc.LeadOut - 1)), q);
        _reply[0] = _cdda switch { CddaState.Playing => 0, CddaState.Paused => 2, _ => 3 }; // (unverified)
        _reply[1] = q[0];
        _reply[2] = q[1]; _reply[3] = q[2];
        _reply[4] = q[3]; _reply[5] = q[4]; _reply[6] = q[5];
        _reply[7] = q[7]; _reply[8] = q[8]; _reply[9] = q[9];
        Reply(10);
    }

    void DirInfoReply(byte kind, byte trackBcd)
    {
        Array.Clear(_reply);
        var tracks = Disc.Tracks;
        switch (kind)
        {
            case 0: // the first and last track numbers
                _reply[0] = Msf.ToBcd(tracks[0].Number); _reply[1] = Msf.ToBcd(tracks[^1].Number);
                Reply(2);
                return;
            case 1: // the disc's length as a minute / second / frame (the lead-out's place)
                {
                    var (m, s, f) = Msf.FromLba(Disc.LeadOut);
                    _reply[0] = Msf.ToBcd(m); _reply[1] = Msf.ToBcd(s); _reply[2] = Msf.ToBcd(f);
                    Reply(3);
                    return;
                }
            case 2: // a track's start and type (4 = data)
                {
                    int n = Msf.FromBcd(trackBcd);
                    var t = Disc.Track(n);
                    int lba = t?.Start ?? Disc.LeadOut;
                    var (m, s, f) = Msf.FromLba(lba);
                    _reply[0] = Msf.ToBcd(m); _reply[1] = Msf.ToBcd(s); _reply[2] = Msf.ToBcd(f);
                    _reply[3] = t is { IsData: true } ? (byte)4 : (byte)0;
                    Reply(4);
                    return;
                }
            default:
                _status = 2;
                After(DriveOp.Status, CommandClocks);
                return;
        }
    }

    /// <summary>The drive's timer ran out: the next sector, a reply, the end of a seek or a status.</summary>
    void DriveEvent()
    {
        _driveTimer = Idle;
        switch (_driveOp)
        {
            case DriveOp.Status:
                EnterStatus(_status);
                break;
            case DriveOp.Reply:
                _reply.AsSpan(0, _replyLen).CopyTo(_sector);
                _sectorLen = _replyLen; _sectorPos = 0;
                _replying = true;
                _phase = Phase.DataIn;
                _bus = _sector[0];
                _req = true;
                break;
            case DriveOp.Search:
                _headLba = _searchLba;
                _cddaLba = _searchLba; _cddaStart = _searchLba; _cddaIndex = 1176;
                if (_searchPlay) StartPlay(Disc.LeadOut, 3);
                else { _cdda = CddaState.Paused; }
                EnterStatus(0);
                break;
            case DriveOp.Read:
                if (_phase == Phase.DataIn) { _sectorPending = true; return; } // the host is still taking the last one
                Deliver();
                break;
        }
    }

    /// <summary>A sector is in the drive's buffer: send it.</summary>
    void Deliver()
    {
        _driveOp = DriveOp.Read;
        if (!Disc.ReadUser(_readLba, _sector))
        {
            // off the data track or unreadable: the read ends with CHECK CONDITION
            _sectorsLeft = 0; _status = 2;
            EnterStatus(_status);
            return;
        }
        _readLba++; _headLba = _readLba; _sectorsLeft--;
        _sectorLen = CdImage.UserDataSize; _sectorPos = 0;
        _phase = Phase.DataIn;
        _bus = _sector[0];
        _req = true;
        _driveTimer = _sectorsLeft > 0 ? SectorClocks : Idle;
        if (_sectorsLeft == 0) _driveOp = DriveOp.None;
        SetFlag(IrqTransferReady, true);
        if ((_dmaControl & 3) != 0) RunDma();
    }

    /// <summary>1808h's DMA (180Bh bits 0-1): the drive's bytes go straight into the ADPCM RAM at its write address.</summary>
    void RunDma()
    {
        while ((_dmaControl & 3) != 0 && _phase == Phase.DataIn && _req && !_replying)
        {
            while (_sectorPos < _sectorLen) AdpcmRam[_adpcmWrite++] = _sector[_sectorPos++];
            _sectorPos = _sectorLen - 1;
            _req = false;
            NextDataByte(); // drains: the next sector, the status, or a wait for the drive
        }
        // the transfer is over when the drive moves to its status: the DMA bits clear (a game waits for bit 0 to clear,
        // Puyo Puyo CD Tsuu; inferred from it, unverified)
        if (_phase is Phase.Status or Phase.Message) _dmaControl &= 0xFC;
    }
}
