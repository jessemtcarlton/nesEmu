using NesCore;
using NesCore.Media;
namespace FmTownsCore;

// The internal CD-ROM drive's controller at 04C0h-04CDh (FM TOWNS Technical Databook chapter 6: the master status and control
// bits, the command / status FIFO at 04C2h, the 8-byte parameter FIFO at 04C4h, the transfer control at 04C6h, IRQ 9 and DMA
// channel 3). The Databook says the sub-MPU's command codes, parameters and status replies were never published; the ones here
// are what the original firmware was seen to send and accept when run black-box (docs/cleanroom/FMTOWNS.md, "CD-ROM"), and are
// marked unverified there.
public sealed partial class Towns
{
    /// <summary>The disc in the drive (BeamRacer's shared CD image layer; not state: the media layer puts it back after a state
    /// load).</summary>
    [NonState] public CdImage? Disc;

    public bool CdSubIrq, CdDmaIrq, CdSubIrqEnable, CdDmaIrqEnable;
    public readonly byte[] CdParams = new byte[8];
    public int CdParamCount;
    public readonly byte[] CdStatus = new byte[1024]; // a full table of contents: 3 + 99 entries of two packets
    public int CdStatusHead, CdStatusCount;
    public byte CdCommand;
    /// <summary>The read in progress: next LBA, last LBA (inclusive), microseconds to the next sector.</summary>
    public int CdReadLba, CdReadEnd = -1, CdWait;
    /// <summary>The sector being transferred and the position in it.</summary>
    public readonly byte[] CdSector = new byte[2048];
    public int CdSectorPos = 2048;
    public bool CdSectorReady, CdDmaMode, CdSoftMode;
    /// <summary>CD-DA: playing, current and end LBA, paused, the sample position in the current sector.</summary>
    public bool CdPlaying, CdPaused, CdRepeat;
    public int CdPlayLba, CdPlayEnd, CdPlayStart, CdAudioPos = 2352;
    public readonly byte[] CdAudioBuf = new byte[2352];

    /// <summary>Every command the firmware sent (for the investigation tool; not state).</summary>
    [NonState] public Action<byte, byte[]>? CdCommandLog;

    bool CdIrq => (CdSubIrq && CdSubIrqEnable) || (CdDmaIrq && CdDmaIrqEnable);

    /// <summary>The disc was changed: the drive reports the new disc (or none) from its next status.</summary>
    public void CdMediaChanged()
    {
        CdPlaying = CdPaused = false;
        CdReadEnd = -1;
        CdSectorReady = false;
    }

    void ResetCd()
    {
        CdSubIrq = CdDmaIrq = CdSubIrqEnable = CdDmaIrqEnable = false;
        CdParamCount = 0;
        CdStatusHead = CdStatusCount = 0;
        CdReadEnd = -1;
        CdSectorPos = 2048;
        CdSectorReady = CdDmaMode = CdSoftMode = false;
        CdPlaying = CdPaused = false;
        CdAudioPos = 2352;
        CdLaterWait = 0;
    }

    /// <summary>Queues a status packet as if the drive sent it (the investigation tools' experiments).</summary>
    public void CdInjectStatus(byte a, byte b, byte c, byte d, bool irq)
    {
        CdPushStatus(a, b, c, d);
        if (irq) CdSubIrq = true;
    }

    void CdPushStatus(byte a, byte b = 0, byte c = 0, byte d = 0)
    {
        if (CdStatusCount + 4 > CdStatus.Length) return;
        foreach (byte x in (ReadOnlySpan<byte>)[a, b, c, d])
            CdStatus[(CdStatusHead + CdStatusCount++) % CdStatus.Length] = x;
    }

    byte CdRead(ushort port)
    {
        switch (port)
        {
            case 0x4C0:
                return (byte)((CdSubIrq ? 0x80 : 0) | (CdDmaIrq ? 0x40 : 0) | (CdSoftMode && CdSectorReady ? 0x20 : 0)
                    | (CdDmaMode && CdSectorReady ? 0x10 : 0) | (CdStatusCount > 0 ? 2 : 0) | 1);
            case 0x4C2:
            {
                if (CdStatusCount == 0) return 0;
                byte s = CdStatus[CdStatusHead];
                CdStatusHead = (CdStatusHead + 1) % CdStatus.Length;
                CdStatusCount--;
                return s;
            }
            case 0x4C4:
            {
                if (!CdSectorReady) return 0;
                byte d = CdSector[CdSectorPos++];
                if (CdSectorPos >= 2048) CdSectorDone();
                return d;
            }
            case 0x4CC: return 0;
            default: return 0xFF;
        }
    }

    void CdWrite(ushort port, byte v)
    {
        switch (port)
        {
            case 0x4C0:
                if ((v & 0x80) != 0) CdSubIrq = false;
                if ((v & 0x40) != 0) CdDmaIrq = false;
                if ((v & 0x04) != 0) { ResetCd(); CdSubIrq = true; }
                CdSubIrqEnable = (v & 2) != 0;
                CdDmaIrqEnable = (v & 1) != 0;
                break;
            case 0x4C2:
                CdExecute(v);
                break;
            case 0x4C4:
                CdParams[CdParamCount & 7] = v;
                CdParamCount = (CdParamCount + 1) & 7;
                break;
            case 0x4C6:
                CdDmaMode = (v & 0x10) != 0;
                CdSoftMode = (v & 0x08) != 0;
                CdDmaKick();
                break;
        }
    }

    static int FromBcd(byte b) => (b >> 4) * 10 + (b & 15);
    static byte ToBcd(int v) => (byte)((v / 10) << 4 | v % 10);
    static int MsfToLba(byte m, byte s, byte f) => (FromBcd(m) * 60 + FromBcd(s)) * 75 + FromBcd(f) - 150;

    void CdLbaToMsf(int lba, out byte m, out byte s, out byte f)
    {
        int a = lba + 150;
        m = ToBcd(a / 4500); s = ToBcd(a / 75 % 60); f = ToBcd(a % 75);
    }

    /// <summary>A command byte: bit 7 type, bit 6 IRQ when the status is ready, bit 5 a status is wanted, bits 4-0 the code.</summary>
    void CdExecute(byte cmd)
    {
        CdCommand = cmd;
        var p = CdParams;
        CdCommandLog?.Invoke(cmd, p.ToArray());
        CdParamCount = 0;
        bool wantStatus = (cmd & 0x20) != 0, irq = (cmd & 0x40) != 0;
        int code = cmd & 0x9F;
        bool noDisc = Disc == null;
        switch (code)
        {
            case 0x00: // seek: accepted at once, done after the head has moved
                if (wantStatus) CdPushStatus(noDisc ? (byte)0x21 : (byte)0x00, 0, 0, 0);
                if (wantStatus && !noDisc) CdLater(CdSeekDone, 0, 0, 0, 20_000);
                break;
            case 0x02: // read data: start MSF in params 0-2, end MSF in params 3-5
                if (noDisc) { CdPushStatus(0x21, 0, 0, 0); break; }
                CdReadLba = MsfToLba(p[0], p[1], p[2]);
                CdReadEnd = MsfToLba(p[3], p[4], p[5]);
                CdWait = 2000;
                CdPlaying = false;
                if (wantStatus) CdPushStatus(0x00, 0, 0, 0);
                break;
            case 0x04: // play CD-DA: start MSF, end MSF
                if (noDisc) { CdPushStatus(0x21, 0, 0, 0); break; }
                CdPlayStart = CdPlayLba = MsfToLba(p[0], p[1], p[2]);
                CdPlayEnd = MsfToLba(p[3], p[4], p[5]);
                CdPlaying = true; CdPaused = false;
                CdAudioPos = 2352;
                if (wantStatus) CdPushStatus(0x00, 0x03, 0, 0);
                break;
            case 0x05: // table of contents
                if (noDisc) { CdPushStatus(0x21, 0, 0, 0); break; }
                CdPushToc();
                break;
            case 0x06: // sub-channel Q (where the head is)
            {
                if (noDisc) { CdPushStatus(0x21, 0, 0, 0); break; }
                int lba = CdPlaying ? CdPlayLba : CdReadLba;
                int t = 1;
                int start = 0;
                foreach (var tr in Disc!.Tracks) if (tr.Start <= lba) { t = tr.Number; start = tr.Start; }
                int rel = lba - start;
                CdLbaToMsf(rel - 150, out byte rm, out byte rs, out byte rf);
                CdLbaToMsf(lba, out byte am, out byte asec, out byte af);
                CdPushStatus(0x18, 0, 0, 0);
                CdPushStatus(0x19, 0, ToBcd(t), 1);
                CdPushStatus(0x19, rm, rs, rf);
                CdPushStatus(0x20, am, asec, af);
                break;
            }
            case 0x80: // set state: status only
            case 0x81:
                if (wantStatus) CdPushStatus(noDisc ? (byte)0x21 : (byte)0x00, (byte)(CdPlaying && !CdPaused ? 3 : 0), 0, 0);
                break;
            case 0x84: // stop CD-DA
                CdPlaying = false;
                if (wantStatus) CdPushStatus(0x00, 0x11, 0, 0);
                break;
            case 0x85: // pause
                CdPaused = true;
                if (wantStatus) CdPushStatus(0x00, 0x12, 0, 0);
                break;
            case 0x87: // resume
                CdPaused = false;
                if (wantStatus) CdPushStatus(0x00, 0x13, 0, 0);
                break;
            default:
                if (wantStatus) CdPushStatus(0x00, 0, 0, 0);
                break;
        }
        if (irq && CdStatusCount > 0) CdSubIrq = true;
    }

    void CdPushToc()
    {
        var d = Disc!;
        CdPushStatus(0x00, 0, 0, 0);
        CdPushStatus(0x16, 0, 0xA0, 0);
        CdPushStatus(0x17, 1, 0, 0);
        CdPushStatus(0x16, 0, 0xA1, 0);
        CdPushStatus(0x17, ToBcd(d.Tracks[^1].Number), 0, 0);
        CdLbaToMsf(d.LeadOut, out byte lm, out byte ls, out byte lf);
        CdPushStatus(0x16, 0, 0xA2, 0);
        CdPushStatus(0x17, lm, ls, lf);
        foreach (var t in d.Tracks)
        {
            CdLbaToMsf(t.Start, out byte m, out byte s, out byte f);
            CdPushStatus(0x16, (byte)(t.IsData ? 0x40 : 0x00), ToBcd(t.Number), 0);
            CdPushStatus(0x17, m, s, f);
        }
    }

    /// <summary>The status a finished seek reports: 04h is the value the original boot ROM accepts (found by trying values
    /// against it; 00h, 06h and 22h make it repeat the seek). Unverified beyond that.</summary>
    const byte CdSeekDone = 0x04;

    /// <summary>A status the drive reports later (a seek's completion): its bytes and the microseconds left.</summary>
    public readonly byte[] CdLaterStatus = new byte[4];
    public int CdLaterWait;

    void CdLater(byte a, byte b, byte c, byte d, int us)
    {
        CdLaterStatus[0] = a; CdLaterStatus[1] = b; CdLaterStatus[2] = c; CdLaterStatus[3] = d;
        CdLaterWait = us;
    }

    /// <summary>A sector has gone to the program. 04C6h starts the transfer of one sector: the next one waits for its own start
    /// (a drive that went on with the last transfer mode sent each sector to the previous one's DMA address before the program
    /// had set the channel up for it: found black-box with games' CD drivers, docs/cleanroom/FMTOWNS.md).</summary>
    void CdSectorDone()
    {
        CdSectorReady = false;
        CdSectorPos = 2048;
        CdDmaMode = CdSoftMode = false;
        if (CdReadLba > CdReadEnd)
        {
            CdReadEnd = -1;
            CdPushStatus(0x06, 0, 0, 0); // read finished
            CdSubIrq = true;
        }
    }

    /// <summary>Moves the ready sector into memory when DMA channel 3 is programmed for it.</summary>
    void CdDmaKick()
    {
        if (!CdSectorReady || !CdDmaMode || !Dma.Ready(3)) return;
        while (CdSectorPos < 2048 && Dma.Ready(3))
        {
            DmaWriteMem(Dma.Address(3), CdSector[CdSectorPos++]);
            if (Dma.Step(3)) { CdDmaIrq = true; break; }
        }
        if (CdSectorPos >= 2048) CdSectorDone();
    }

    void CdTick(int us)
    {
        // a second status packet queued behind the one the program acknowledged raises the interrupt again (the drive hands its
        // statuses over one interrupt each: a sector's "ready" and the read's "done" can be queued together). The packet being
        // read does not: a drive that raised it again for that one left an interrupt with no status behind it, and the CD
        // drivers of games wait in their handler for the status that never comes (found black-box, docs/cleanroom/FMTOWNS.md)
        if (!CdSubIrq && CdStatusCount >= 8 && (CdCommand & 0x40) != 0) CdSubIrq = true;
        if (CdLaterWait > 0 && (CdLaterWait -= us) <= 0)
        {
            CdLaterWait = 0;
            CdPushStatus(CdLaterStatus[0], CdLaterStatus[1], CdLaterStatus[2], CdLaterStatus[3]);
            if ((CdCommand & 0x40) != 0) CdSubIrq = true;
        }
        if (CdReadEnd < 0 || CdSectorReady || Disc == null) return;
        CdWait -= us;
        if (CdWait > 0) return;
        CdWait += 13_333; // 75 sectors a second
        if (!Disc.ReadUser(CdReadLba, CdSector)) CdSector.AsSpan().Clear();
        CdReadLba++;
        CdSectorPos = 0;
        CdSectorReady = true;
        CdPushStatus(0x22, 0, 0, 0); // a sector is ready
        CdSubIrq = true;
        CdDmaKick();
    }

    /// <summary>One 44.1 kHz stereo sample of CD-DA (silence when not playing).</summary>
    void CdAudioSample(out int l, out int r)
    {
        l = r = 0;
        if (!CdPlaying || CdPaused || Disc == null) return;
        if (CdAudioPos >= 2352)
        {
            if (CdPlayLba >= CdPlayEnd)
            {
                if (CdRepeat) CdPlayLba = CdPlayStart;
                else { CdPlaying = false; return; }
            }
            if (Disc.TrackAt(CdPlayLba) is not { IsData: false } || !Disc.ReadRaw(CdPlayLba, CdAudioBuf)) CdAudioBuf.AsSpan().Clear(); // a data sector plays as silence
            CdPlayLba++;
            CdAudioPos = 0;
        }
        l = (short)(CdAudioBuf[CdAudioPos] | CdAudioBuf[CdAudioPos + 1] << 8);
        r = (short)(CdAudioBuf[CdAudioPos + 2] | CdAudioBuf[CdAudioPos + 3] << 8);
        CdAudioPos += 4;
    }
}
