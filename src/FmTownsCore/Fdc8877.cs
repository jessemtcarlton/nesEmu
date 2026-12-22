using NesCore;
using NesCore.Media;

namespace FmTownsCore;

/// <summary>
/// The Fujitsu MB8877A floppy controller (WD1793-compatible; Fujitsu MB8877A / Western Digital FD179X datasheets) with the FM
/// Towns drive interface at 0200h-020Eh (FM TOWNS Technical Databook 7.5): type I head movement with the track-0, index and
/// seek-error status, type II sector read / write (single and multiple, side compare, deleted marks, record not found), type
/// III read address, read track and write track (format: accepted, the image keeps its layout), type IV force interrupt; data
/// by DMA channel 0 or programmed I/O through the data register; INTRQ to IRQ 6 gated by the drive control register. Timing in
/// microseconds: 16 µs per byte on 2HD, 32 on 2DD, a step every 3 ms, 166 ms per revolution with an index pulse.
/// </summary>
public sealed class Fdc8877
{
    public const int Drives = 4;

    public byte Status, TrackReg, SectorReg, DataReg, Command;
    public bool Drq, Intrq;
    /// <summary>Head position of each drive.</summary>
    public readonly byte[] Cylinder = new byte[Drives];
    /// <summary>A disk was changed since the drive's last select (drive status bit 0 reads 0 then).</summary>
    public readonly bool[] DiskChanged = new bool[Drives];
    /// <summary>0208h drive control and 020Ch drive select as last written.</summary>
    public byte DriveControl, DriveSelect;
    /// <summary>Step direction of the last step: +1 in, -1 out.</summary>
    public int StepDir = 1;

    enum Phase : byte { Idle, Seek, ReadSector, WriteSector, ReadAddress, ReadTrack, WriteTrack, Done }

    Phase _phase;
    /// <summary>Microseconds until the next event of the running command.</summary>
    public int Wait;
    /// <summary>Microseconds since power on modulo one revolution (the index pulse).</summary>
    public int Rotation;
    /// <summary>The sector buffer of a type II / III command, its length and position.</summary>
    public readonly byte[] Buf = new byte[0x4000];
    public int BufLen, BufPos;
    /// <summary>The sector being read or written (index into its track) and the drive.</summary>
    public int SectorIndex, CmdDrive;
    /// <summary>Seek target for a type I command.</summary>
    public int SeekTarget;

    /// <summary>The disk in each drive (rebuilt from the media bay; not state).</summary>
    [NonState] public readonly FloppyDisk?[] Disks = new FloppyDisk?[Drives];
    [NonState] public readonly MediaImage?[] Images = new MediaImage?[Drives];
    [NonState] public readonly bool[] Protect = new bool[Drives];
    /// <summary>DMA: offers a byte read from the disk to channel 0 (true when taken).</summary>
    [NonState] public Func<byte, bool>? DmaToMemory;
    /// <summary>DMA: asks channel 0 for a byte to write (-1 when the channel is not ready).</summary>
    [NonState] public Func<int>? DmaFromMemory;

    const int Revolution = 166_666, IndexWidth = 2000;

    public void Reset()
    {
        Status = 0; TrackReg = 0; SectorReg = 1; DataReg = 0; Command = 0;
        Drq = Intrq = false;
        _phase = Phase.Idle;
        Wait = 0; BufLen = BufPos = 0;
        DriveControl = 0; DriveSelect = 0;
    }

    /// <summary>The drive selected by 020Ch (one-hot), or -1.</summary>
    public int Drive => (DriveSelect & 1) != 0 ? 0 : (DriveSelect & 2) != 0 ? 1 : (DriveSelect & 4) != 0 ? 2 : (DriveSelect & 8) != 0 ? 3 : -1;

    int Side => (DriveControl >> 2) & 1;
    bool HighDensityClock => (DriveControl & 0x20) == 0;
    int ByteTime => HighDensityClock ? 16 : 32;

    bool Ready(int d) => d >= 0 && Disks[d] != null;

    /// <summary>INTRQ as the board sees it (gated by drive control bit 0).</summary>
    public bool Irq => Intrq && (DriveControl & 1) != 0;

    bool TypeI => (Command & 0x80) == 0 || (Command & 0xF0) == 0xD0;

    /// <summary>0200h read: the status register (reading clears INTRQ).</summary>
    public byte ReadStatus()
    {
        Intrq = false;
        int d = Drive;
        byte s = Status;
        if (!Ready(d)) s |= 0x80; else s &= 0x7F;
        if (TypeI)
        {
            s &= 0x7F & ~0x46 & 0xFF;
            if (!Ready(d)) s |= 0x80;
            if (d >= 0 && Cylinder[d] == 0) s |= 0x04;
            if (Ready(d) && Rotation < IndexWidth) s |= 0x02;
            if (d >= 0 && Ready(d) && (Protect[d] || Disks[d]!.WriteProtected)) s |= 0x40;
            s |= 0x20;
        }
        else
        {
            s = (byte)((s & ~0x02) | (Drq ? 0x02 : 0));
        }
        return s;
    }

    /// <summary>0206h read: the data register (takes the pending byte of a read).</summary>
    public byte ReadData()
    {
        if (Drq && _phase is Phase.ReadSector or Phase.ReadAddress or Phase.ReadTrack) Drq = false;
        return DataReg;
    }

    /// <summary>0206h write.</summary>
    public void WriteData(byte v)
    {
        DataReg = v;
        if (Drq && _phase is Phase.WriteSector or Phase.WriteTrack) Drq = false;
    }

    /// <summary>0208h read: drive status (bit 2: a 3.5" drive, bit 1 ready, bit 0 = 0 after a disk change).</summary>
    public byte ReadDriveStatus()
    {
        int d = Drive;
        byte s = 0x84;
        if (Ready(d)) s |= 0x02;
        if (d < 0 || !DiskChanged[d]) s |= 0x01;
        return s;
    }

    /// <summary>020Ch write: drive select (clears the selected drive's disk-change flag).</summary>
    public void WriteDriveSelect(byte v)
    {
        DriveSelect = v;
        int d = Drive;
        if (d >= 0) DiskChanged[d] = false;
    }

    /// <summary>0200h write: a command.</summary>
    public void WriteCommand(byte v)
    {
        if ((v & 0xF0) == 0xD0)
        {
            Command = v;
            _phase = Phase.Idle;
            Drq = false;
            Status &= 0xFE;
            Status = 0;
            if ((v & 0x0F) != 0) Intrq = true;
            return;
        }
        if ((Status & 1) != 0) return;
        Command = v;
        Intrq = false;
        Drq = false;
        CmdDrive = Drive;
        int d = CmdDrive;
        Status = 1;
        if ((v & 0x80) == 0)
        {
            // type I
            int target;
            switch (v >> 4)
            {
                case 0: target = 0; TrackReg = 0xFF; SeekTarget = -1; break;
                case 1: target = DataReg; SeekTarget = target; break;
                case 2: case 3: target = -2; break;
                case 4: case 5: StepDir = 1; target = -2; break;
                default: StepDir = -1; target = -2; break;
            }
            if (target == -2)
            {
                if (d >= 0) Cylinder[d] = (byte)Math.Clamp(Cylinder[d] + StepDir, 0, 83);
                if ((v & 0x10) != 0) TrackReg = (byte)(TrackReg + StepDir);
                Wait = 3000;
            }
            else
            {
                int cur = d >= 0 ? Cylinder[d] : 0;
                int to = v >> 4 == 0 ? 0 : target;
                if (d >= 0) Cylinder[d] = (byte)Math.Clamp(to, 0, 83);
                TrackReg = (byte)to;
                Wait = 3000 * Math.Max(1, Math.Abs(cur - to)) + 1000;
            }
            _phase = Phase.Seek;
            return;
        }
        if (!Ready(d))
        {
            Status = 0x80;
            Intrq = true;
            return;
        }
        switch (v >> 5)
        {
            case 4:
                _phase = Phase.ReadSector;
                Wait = FindSector() ? 2000 : 200_000;
                break;
            case 5:
                if (Protect[d] || Disks[d]!.WriteProtected)
                {
                    Status = 0x40;
                    Intrq = true;
                    return;
                }
                _phase = Phase.WriteSector;
                Wait = FindSector() ? 2000 : 200_000;
                break;
            case 6:
                if ((v & 0x10) != 0) goto default;
                _phase = Phase.ReadAddress;
                Wait = 2000;
                break;
            default:
                _phase = (v & 0x10) != 0 ? Phase.WriteTrack : Phase.ReadTrack;
                Wait = Revolution / 4;
                break;
        }
    }

    /// <summary>Finds the sector the registers ask for on the current track; sets <see cref="SectorIndex"/> (-1 when missing).</summary>
    bool FindSector()
    {
        int d = CmdDrive;
        var track = Disks[d]!.Track(Cylinder[d], Side);
        bool compareSide = (Command & 2) != 0;
        int wantSide = (Command >> 3) & 1;
        for (int i = 0; i < track.Length; i++)
        {
            var s = track[i];
            if (s.C == TrackReg && s.R == SectorReg && (!compareSide || s.H == wantSide))
            {
                SectorIndex = i;
                return true;
            }
        }
        SectorIndex = -1;
        return false;
    }

    /// <summary>Runs the controller for <paramref name="micros"/> microseconds.</summary>
    public void Tick(int micros)
    {
        Rotation = (Rotation + micros) % Revolution;
        if (_phase == Phase.Idle) return;
        Wait -= micros;
        while (Wait <= 0 && _phase != Phase.Idle) Event();
    }

    void Finish(byte status)
    {
        Status = status;
        Drq = false;
        Intrq = true;
        _phase = Phase.Idle;
    }

    void Event()
    {
        int d = CmdDrive;
        switch (_phase)
        {
            case Phase.Seek:
            {
                byte s = 0;
                if ((Command & 4) != 0 && Ready(d) && SeekTarget >= 0)
                {
                    var t = Disks[d]!.Track(Cylinder[d], Side);
                    if (t.Length > 0 && t[0].C != TrackReg && Disks[d]!.Cylinders > Cylinder[d]) s |= 0x10;
                }
                Finish(s);
                return;
            }
            case Phase.ReadSector:
                if (BufLen == 0)
                {
                    if (SectorIndex < 0) { Finish(0x10); return; }
                    var sec = Disks[d]!.Track(Cylinder[d], Side)[SectorIndex];
                    var img = Images[d]!;
                    int n = Math.Min(sec.Size, Buf.Length);
                    Array.Copy(img.Data, sec.Offset, Buf, 0, Math.Min(n, img.Data.Length - sec.Offset));
                    BufLen = n; BufPos = 0;
                    if (sec.Deleted) Status |= 0x20;
                    Wait += ByteTime;
                    return;
                }
                if (Drq)
                {
                    Status |= 0x04; // lost data: the previous byte was not taken
                    Drq = false;
                }
                DataReg = Buf[BufPos++];
                if (DmaToMemory == null || !DmaToMemory(DataReg)) Drq = true;
                if (BufPos >= BufLen)
                {
                    BufLen = 0;
                    if ((Command & 0x10) != 0)
                    {
                        SectorReg++;
                        if (!FindSector()) { Finish((byte)(Status & 0x24)); return; }
                        Wait += 600;
                        return;
                    }
                    Wait += ByteTime;
                    _phase = Phase.Done;
                    return;
                }
                Wait += ByteTime;
                return;
            case Phase.WriteSector:
                if (BufLen == 0)
                {
                    if (SectorIndex < 0) { Finish(0x10); return; }
                    var sec = Disks[d]!.Track(Cylinder[d], Side)[SectorIndex];
                    BufLen = Math.Min(sec.Size, Buf.Length); BufPos = 0;
                    RequestWriteByte();
                    Wait += ByteTime;
                    return;
                }
                if (Drq)
                {
                    Status |= 0x04;
                    Drq = false;
                }
                Buf[BufPos++] = DataReg;
                if (BufPos >= BufLen)
                {
                    var sec = Disks[d]!.Track(Cylinder[d], Side)[SectorIndex];
                    Images[d]!.Write(sec.Offset, Buf.AsSpan(0, BufLen));
                    BufLen = 0;
                    if ((Command & 0x10) != 0)
                    {
                        SectorReg++;
                        if (!FindSector()) { Finish((byte)(Status & 0x04)); return; }
                        Wait += 600;
                        return;
                    }
                    _phase = Phase.Done;
                    Wait += ByteTime;
                    return;
                }
                RequestWriteByte();
                Wait += ByteTime;
                return;
            case Phase.ReadAddress:
            {
                var t = Disks[d]!.Track(Cylinder[d], Side);
                if (t.Length == 0) { Finish(0x10); return; }
                var s = t[(Rotation * t.Length / Revolution) % t.Length];
                Buf[0] = s.C; Buf[1] = s.H; Buf[2] = s.R; Buf[3] = s.N; Buf[4] = 0; Buf[5] = 0;
                SectorReg = s.C;
                for (int i = 0; i < 6; i++) if (DmaToMemory == null || !DmaToMemory(Buf[i])) { DataReg = Buf[i]; Drq = true; }
                _phase = Phase.Done;
                Wait += 6 * ByteTime;
                return;
            }
            case Phase.ReadTrack:
            case Phase.WriteTrack:
                Finish(0);
                return;
            default:
                Finish((byte)(Status & 0x24));
                return;
        }
    }

    void RequestWriteByte()
    {
        int b = DmaFromMemory?.Invoke() ?? -1;
        if (b >= 0) DataReg = (byte)b;
        else Drq = true;
    }
}
