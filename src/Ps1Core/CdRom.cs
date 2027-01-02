using NesCore.Media;

namespace Ps1Core;

/// <summary>
/// The CD-ROM controller as the CPU sees it: the four banked byte ports (index/status, command and result, parameters and
/// data, interrupt enable and flags), the drive's command set with its first (INT3) and second (INT2) responses, the INT1
/// sector and report deliveries, the INT4 end of track, the INT5 errors; reading data sectors (800h or 924h bytes),
/// XA-ADPCM sectors sent to the SPU, and CD-DA play. One response interrupt is pending at a time; the next waits until the
/// CPU acknowledges it.
/// <para>Timing (psx-spx "CDROM - Response Timings"): a first response about 25000 cycles after the command (Init about
/// 80000), sectors at 75 or 150 a second (CPU clock x 930h / 4 / 44100), GetID's second response 4A00h cycles after the
/// first, Pause about five sectors, a seek a base time plus a distance term (the real seek curve is not documented; this
/// one is (unverified)).</para>
/// <para>The disc is a <see cref="CdImage"/>; the licence region ("SCEA" / "SCEE" / "SCEI") comes from the licence text
/// in sector 4, since a disc image has no wobble groove to read it from.</para>
/// </summary>
public sealed class CdRom
{
    const int StatError = 0x01, StatMotor = 0x02, StatSeekError = 0x04, StatIdError = 0x08, StatShellOpen = 0x10,
        StatRead = 0x20, StatSeek = 0x40, StatPlay = 0x80;

    /// <summary>CPU cycles per sector at single speed.</summary>
    public const int SectorCycles = (int)((long)Psx.CpuClock * 0x930 / 4 / 44100);

    readonly Psx _m;
    /// <summary>The disc (not part of the state: the host opens it again).</summary>
    [NonState] public CdImage? Disc;
    /// <summary>The disc's licence region letter ('A', 'E', 'I'), 0 when none.</summary>
    [NonState] public byte Region;
    /// <summary>For investigating (NesTest ps1bios trace --cd): told each command with its parameters and each interrupt the drive
    /// raises; not part of the state.</summary>
    [NonState] public Action<string>? Trace;

    // host interface
    public int Bank;
    public readonly byte[] Params = new byte[16];
    public int ParamCount;
    public readonly byte[] Result = new byte[16];
    public int ResultCount, ResultPos;
    public byte IntEnable, IntFlags;
    public bool Busy;
    public byte Command;
    public bool CommandPending;
    public long CommandAt = long.MaxValue;

    // the queued second response (or end-of-track INT4), delivered when no interrupt is pending
    public readonly byte[] Second = new byte[16];
    public int SecondCount, SecondInt;
    public long SecondAt = long.MaxValue;
    public byte SecondCommand;

    // drive state
    public byte Stat;
    public byte Mode;
    public byte FilterFile, FilterChannel;
    public int SetlocLba;
    public bool SetlocPending;
    public int Lba;
    public bool Reading, Playing, Seeking;
    /// <summary>What follows the seek: 1 read, 2 play, 3 SeekL/SeekP (second response).</summary>
    public int AfterSeek;
    public long SectorAt = long.MaxValue;
    public bool Muted;
    public int PlayTrack;

    // the sector buffer: the last sector delivered (INT1), one undelivered sector, and the host's read window
    public readonly byte[] Sector = new byte[CdImage.RawSectorSize];
    public readonly byte[] PendingSector = new byte[CdImage.RawSectorSize];
    public bool SectorWaiting;
    public readonly byte[] Data = new byte[0x924];
    public int DataPos, DataLen;
    /// <summary>The header and subheader of the newest sector read (GetlocL).</summary>
    public readonly byte[] LastHeader = new byte[8];
    public bool HeaderValid;

    // audio: XA-ADPCM and CD-DA output, 44100 Hz stereo, mixed into the SPU's CD input
    public readonly short[] Audio = new short[AudioRing * 2];
    public int AudioRead, AudioWrite;
    const int AudioRing = 8192;
    public readonly int[] XaOld = new int[2], XaOlder = new int[2];
    public byte AtvLL = 0x80, AtvLR, AtvRR = 0x80, AtvRL, NextLL = 0x80, NextLR, NextRR = 0x80, NextRL;
    public bool AdpcmMute;
    public int XaPhase;

    internal CdRom(Psx m) => _m = m;

    public void Reset()
    {
        Bank = 0; ParamCount = 0; ResultCount = ResultPos = 0; IntEnable = 0; IntFlags = 0; Busy = false;
        CommandPending = false; CommandAt = SecondAt = SectorAt = long.MaxValue; SecondCount = 0; SecondInt = 0;
        Stat = Disc != null ? (byte)StatMotor : (byte)StatShellOpen;
        Mode = 0; FilterFile = FilterChannel = 0; SetlocLba = 0; SetlocPending = false; Lba = 0;
        Reading = Playing = Seeking = false; AfterSeek = 0; Muted = false;
        SectorWaiting = false; DataPos = DataLen = 0; HeaderValid = false;
        AudioRead = AudioWrite = 0; Array.Clear(XaOld); Array.Clear(XaOlder); XaPhase = 0;
        AtvLL = AtvRR = NextLL = NextRR = 0x80; AtvLR = AtvRL = NextLR = NextRL = 0; AdpcmMute = false;
        Array.Clear(Result);
        Reschedule();
    }

    /// <summary>Inserts a disc (or removes it with null), as a closed lid with the disc spinning.</summary>
    public void Insert(CdImage? disc)
    {
        Disc = disc;
        Region = disc == null ? (byte)0 : Ps1Disc.Region(disc);
    }

    /// <summary>The lid was opened and closed (a disc change): the drive stops and reports the open shell (INT5, 08h).</summary>
    public void LidCycled()
    {
        StopActivity();
        Stat = (byte)(StatShellOpen | (Disc != null ? StatMotor : 0));
        HeaderValid = false;
        if ((IntFlags & 7) == 0) Respond(5, [(byte)(Stat | StatError), 0x08]);
        Reschedule();
    }

    /// <summary>Whether the data window has bytes left (the DMA channel 3 request).</summary>
    public bool DataReady => DataPos < DataLen;

    // ------------------------------------------------------------------ ports

    /// <summary>Reads port 1F801800h + <paramref name="port"/>.</summary>
    public uint Read(int port)
    {
        switch (port)
        {
            case 0:
                return (uint)(Bank | (XaPlaying ? 0x04 : 0) | (ParamCount == 0 ? 0x08 : 0) | (ParamCount < 16 ? 0x10 : 0)
                    | (ResultPos < ResultCount ? 0x20 : 0) | (DataReady ? 0x40 : 0) | (Busy ? 0x80 : 0));
            case 1:
                {
                    byte v = Result[ResultPos & 15];
                    if (ResultPos < ResultCount) ResultPos++;
                    else ResultPos = (ResultPos + 1) & 15; // past the end: the padded 16 bytes again
                    return v;
                }
            case 2: return ReadDataByte();
            default:
                return (Bank & 1) == 0 ? (uint)(IntEnable | 0xE0) : (uint)(IntFlags | 0xE0);
        }
    }

    bool XaPlaying => Reading && (Mode & 0x40) != 0 && AudioWrite != AudioRead;

    /// <summary>Writes port 1F801800h + <paramref name="port"/>.</summary>
    public void Write(int port, byte v)
    {
        if (port == 0) { Bank = v & 3; return; }
        switch (Bank << 2 | port)
        {
            case 0 << 2 | 1:
                Command = v;
                CommandPending = true;
                Busy = true;
                CommandAt = _m.Cycles + (v == 0x0A ? 80000 : 25000);
                Reschedule();
                break;
            case 0 << 2 | 2:
                if (ParamCount < 16) Params[ParamCount++] = v;
                break;
            case 0 << 2 | 3:
                if ((v & 0x80) != 0) { if (!DataReady) LoadData(); }
                else { DataPos = DataLen = 0; }
                break;
            case 1 << 2 | 2:
                IntEnable = (byte)(v & 0x1F);
                UpdateIrq();
                break;
            case 1 << 2 | 3:
                IntFlags &= (byte)~(v & 0x1F);
                if ((v & 0x40) != 0) ParamCount = 0;
                if ((IntFlags & 7) == 0)
                {
                    // acknowledged: the result FIFO drains, and what waited may now be delivered
                    if (ResultPos >= ResultCount) { ResultCount = 0; ResultPos = 0; }
                    Reschedule();
                }
                break;
            case 2 << 2 | 2: NextLL = v; break;
            case 2 << 2 | 3: NextLR = v; break;
            case 3 << 2 | 1: NextRR = v; break;
            case 3 << 2 | 2: NextRL = v; break;
            case 3 << 2 | 3:
                AdpcmMute = (v & 1) != 0;
                if ((v & 0x20) != 0) { AtvLL = NextLL; AtvLR = NextLR; AtvRR = NextRR; AtvRL = NextRL; }
                break;
        }
    }

    void UpdateIrq()
    {
        if ((IntFlags & IntEnable & 0x1F) != 0) _m.Irq(Psx.IrqCd);
    }

    byte ReadDataByte()
    {
        if (DataLen == 0) return 0;
        if (DataPos >= DataLen)
            return Data[DataLen == 0x800 ? 0x800 - 8 : 0x924 - 4]; // reading past the end repeats one byte (psx-spx)
        return Data[DataPos++];
    }

    /// <summary>Four data bytes, little-endian (DMA channel 3).</summary>
    public uint ReadDataWord() => ReadDataByte() | (uint)ReadDataByte() << 8 | (uint)ReadDataByte() << 16 | (uint)ReadDataByte() << 24;

    void LoadData()
    {
        if (!HeaderValid && !SectorDelivered) { DataLen = DataPos = 0; return; }
        if ((Mode & 0x20) != 0) { Array.Copy(Sector, 12, Data, 0, 0x924); DataLen = 0x924; }
        else { Array.Copy(Sector, Sector[15] == 1 ? 16 : 24, Data, 0, 0x800); DataLen = 0x800; }
        DataPos = 0;
    }

    public bool SectorDelivered;

    // ------------------------------------------------------------------ events

    void Reschedule()
    {
        long t = SectorAt;
        bool free = (IntFlags & 7) == 0;
        if (free && (CommandPending || SecondAt != long.MaxValue || SectorWaiting))
        {
            long soon = _m.Cycles + 1000; // the controller's main loop sees the acknowledge a little later
            if (CommandPending) t = Math.Min(t, Math.Max(CommandAt, soon));
            if (SecondAt != long.MaxValue) t = Math.Min(t, Math.Max(SecondAt, soon));
            if (SectorWaiting) t = Math.Min(t, soon);
        }
        _m.Schedule(Psx.EvCd, t);
    }

    /// <summary>The scheduled work: a command, a second response, a sector.</summary>
    internal void Event()
    {
        long now = _m.Cycles;
        if (SectorAt <= now) SectorStep();
        if ((IntFlags & 7) == 0)
        {
            if (CommandPending && CommandAt <= now) RunCommand();
            else if (SecondAt <= now) DeliverSecond();
            else if (SectorWaiting) DeliverSector();
        }
        Reschedule();
    }

    void Respond(int irq, ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(Result);
        Result.AsSpan(bytes.Length).Clear();
        ResultCount = bytes.Length;
        ResultPos = 0;
        IntFlags = (byte)((IntFlags & ~7) | irq);
        Trace?.Invoke($"INT{irq} {Convert.ToHexString(bytes)}");
        UpdateIrq();
    }

    void QueueSecond(int irq, long delay, ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(Second);
        SecondCount = bytes.Length;
        SecondInt = irq;
        SecondAt = _m.Cycles + delay;
        SecondCommand = Command;
    }

    void DeliverSecond()
    {
        SecondAt = long.MaxValue;
        if (SecondInt == 2 && SecondCount == 1) Second[0] = Stat; // the status as it is now
        Respond(SecondInt, Second.AsSpan(0, SecondCount));
    }

    void Error(byte code) => Respond(5, [(byte)(Stat | StatError), code]);

    // ------------------------------------------------------------------ commands

    void RunCommand()
    {
        CommandPending = false;
        CommandAt = long.MaxValue;
        Busy = false;
        int n = ParamCount;
        ParamCount = 0;
        byte c = Command;
        bool disc = Disc != null;
        Trace?.Invoke($"command {c:X2} {Convert.ToHexString(Params, 0, Math.Min(n, Params.Length))} (stat {Stat:X2}, mode {Mode:X2}, lba {Lba}{(Reading ? ", reading" : "")})");
        switch (c)
        {
            case 0x01: // Nop
                Respond(3, [Stat]);
                if (disc) Stat &= unchecked((byte)~StatShellOpen);
                break;
            case 0x02: // Setloc
                {
                    if (n != 3) { Error(0x20); break; }
                    int mm = Params[0], ss = Params[1], ff = Params[2];
                    if (!IsBcd(mm) || !IsBcd(ss) || !IsBcd(ff) || ss >= 0x60 || ff >= 0x75) { Error(0x10); break; }
                    SetlocLba = Msf.ToLba(Msf.FromBcd(mm), Msf.FromBcd(ss), Msf.FromBcd(ff));
                    SetlocPending = true;
                    Respond(3, [Stat]);
                    break;
                }
            case 0x03: // Play
                {
                    if (!disc) { Error(0x80); break; }
                    int track = n > 0 ? Msf.FromBcd(Params[0]) : 0;
                    Respond(3, [Stat]);
                    if (track > 0 && Disc!.Track(track) is { } t) { SetlocLba = t.Start; SetlocPending = true; }
                    StartSeek(2);
                    break;
                }
            case 0x04: // Forward
            case 0x05: // Backward
                if (!Playing) { Error(0x80); break; }
                Respond(3, [Stat]);
                Lba = Math.Max(0, Lba + (c == 4 ? 75 : -75));
                break;
            case 0x06: // ReadN
            case 0x1B: // ReadS
                if (!disc) { Error(0x80); break; }
                Respond(3, [Stat]);
                if (Reading && !SetlocPending) break;
                StartSeek(1);
                break;
            case 0x07: // MotorOn
                if ((Stat & StatMotor) != 0) { Error(0x20); break; }
                Respond(3, [Stat]);
                Stat |= StatMotor;
                QueueSecond(2, SectorCycles * 10, [Stat]);
                break;
            case 0x08: // Stop
                {
                    bool spinning = (Stat & StatMotor) != 0;
                    StopActivity();
                    Respond(3, [Stat]);
                    Stat &= unchecked((byte)~StatMotor);
                    Lba = 0;
                    QueueSecond(2, spinning ? ((Mode & 0x80) != 0 ? 0x18A6076 : 0x0D38ACA) : 0x1D7B, [Stat]);
                    break;
                }
            case 0x09: // Pause
                {
                    bool active = Reading || Playing || Seeking;
                    Respond(3, [Stat]);
                    StopActivity();
                    QueueSecond(2, active ? ((Mode & 0x80) != 0 ? 0x10BD93 : 0x21181C) : 0x1DF2, [Stat]);
                    break;
                }
            case 0x0A: // Init
                StopActivity();
                Mode = 0x20;
                Stat = disc ? (byte)StatMotor : Stat;
                Respond(3, [Stat]);
                QueueSecond(2, 0x13CCE, [Stat]);
                break;
            case 0x0B: Muted = true; Respond(3, [Stat]); break;
            case 0x0C: Muted = false; Respond(3, [Stat]); break;
            case 0x0D: // Setfilter
                if (n != 2) { Error(0x20); break; }
                FilterFile = Params[0]; FilterChannel = Params[1];
                Respond(3, [Stat]);
                break;
            case 0x0E: // Setmode
                if (n != 1) { Error(0x20); break; }
                Mode = Params[0];
                Respond(3, [Stat]);
                break;
            case 0x0F: Respond(3, [Stat, Mode, 0, FilterFile, FilterChannel]); break; // Getparam
            case 0x10: // GetlocL
                if (!HeaderValid || Seeking) { Error(0x80); break; }
                Respond(3, LastHeader);
                break;
            case 0x11: // GetlocP
                {
                    if (!disc) { Error(0x80); break; }
                    Span<byte> q = stackalloc byte[12];
                    Disc!.SubQ(Lba, q);
                    Respond(3, [q[1], q[2], q[3], q[4], q[5], q[7], q[8], q[9]]);
                    break;
                }
            case 0x12: // SetSession
                if (n != 1) { Error(0x20); break; }
                if (Params[0] == 0) { Error(0x10); break; }
                Respond(3, [Stat]);
                if (Params[0] == 1) QueueSecond(2, SectorCycles * 4, [Stat]);
                else QueueSecond(5, SectorCycles * 4, [(byte)(Stat | StatSeekError), 0x40]);
                break;
            case 0x13: // GetTN
                {
                    if (!disc) { Error(0x80); break; }
                    var tr = Disc!.Tracks;
                    Respond(3, [Stat, Msf.ToBcd(tr[0].Number), Msf.ToBcd(tr[^1].Number)]);
                    break;
                }
            case 0x14: // GetTD
                {
                    if (!disc) { Error(0x80); break; }
                    if (n != 1) { Error(0x20); break; }
                    if (!IsBcd(Params[0])) { Error(0x10); break; }
                    int t = Msf.FromBcd(Params[0]);
                    int lba;
                    if (t == 0) lba = Disc!.LeadOut;
                    else if (Disc!.Track(t) is { } tk) lba = tk.Start;
                    else { Error(0x10); break; }
                    var (mm, ss, _) = Msf.FromLba(lba);
                    Respond(3, [Stat, Msf.ToBcd(mm), Msf.ToBcd(ss)]);
                    break;
                }
            case 0x15: // SeekL
            case 0x16: // SeekP
                if (!disc) { Error(0x80); break; }
                Respond(3, [Stat]);
                StartSeek(3);
                break;
            case 0x19: Test(n); break;
            case 0x1A: // GetID
                if (!disc) { Respond(3, [Stat]); QueueSecond(5, 0x4A00, [0x08, 0x40, 0, 0, 0, 0, 0, 0]); break; }
                Respond(3, [Stat]);
                if (Disc!.FirstDataTrack == null) QueueSecond(5, 0x4A00, [(byte)(Stat | StatIdError), 0x90, 0, 0, 0, 0, 0, 0]);
                else if (Region == 0) QueueSecond(5, 0x4A00, [(byte)(Stat | StatIdError), 0x80, 0x20, 0, 0, 0, 0, 0]);
                else QueueSecond(2, 0x4A00, [Stat, 0x00, 0x20, 0x00, (byte)'S', (byte)'C', (byte)'E', Region]);
                break;
            case 0x1C: // Reset
                StopActivity();
                Mode = 0;
                Respond(3, [Stat]);
                break;
            case 0x1D: // GetQ
                Respond(3, [Stat]);
                QueueSecond(2, SectorCycles * 4, [1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
                break;
            case 0x1E: // ReadTOC
                Respond(3, [Stat]);
                QueueSecond(2, Psx.CpuClock / 2, [Stat]);
                break;
            default:
                Error(0x40);
                break;
        }
        static bool IsBcd(int v) => (v & 0xF) < 10 && (v >> 4) < 10;
    }

    void Test(int n)
    {
        if (n < 1) { Error(0x20); return; }
        switch (Params[0])
        {
            case 0x20: Respond(3, [0x97, 0x01, 0x10, 0xC2]); break; // vC2 (a), 10 Jan 1997 (the controller of a later model)
            case 0x04: Respond(3, [Stat]); break;
            case 0x05: Respond(3, [0, 0]); break;
            case 0x22:
                {
                    var s = Region == 'E' ? "for Europe" : Region == 'I' ? "for Japan" : "for U/C";
                    Span<byte> b = stackalloc byte[s.Length];
                    for (int i = 0; i < s.Length; i++) b[i] = (byte)s[i];
                    Respond(3, b);
                    break;
                }
            default: Respond(5, [0x11, 0x10]); break;
        }
    }

    void StopActivity()
    {
        Reading = Playing = Seeking = false;
        AfterSeek = 0;
        SectorAt = long.MaxValue;
        SecondAt = long.MaxValue;
        SectorWaiting = false;
        Stat &= unchecked((byte)~(StatRead | StatPlay | StatSeek));
    }

    void StartSeek(int then)
    {
        int target = SetlocPending ? SetlocLba : Lba;
        bool needSeek = SetlocPending || then == 3;
        SetlocPending = false;
        Reading = Playing = false;
        SecondAt = long.MaxValue;
        SectorWaiting = false;
        Stat &= unchecked((byte)~(StatRead | StatPlay | StatSeek));
        long time = 0;
        if ((Stat & StatMotor) == 0) { time += Psx.CpuClock / 2; Stat |= StatMotor; } // spin up (unverified)
        if (needSeek)
        {
            int dist = Math.Abs(target - Lba);
            time += 20000 + Math.Min(dist * 6L, Psx.CpuClock / 3); // (unverified) distance curve
            Seeking = true;
            Stat |= StatSeek;
        }
        Lba = target;
        AfterSeek = then;
        HeaderValid = false;
        SectorAt = _m.Cycles + time + Period;
        if (then == 3) { SectorAt = long.MaxValue; QueueSeekDone(time); }
    }

    void QueueSeekDone(long time)
    {
        // the second response of SeekL / SeekP comes once the head is there; the status then has the seek bit off
        SecondAt = _m.Cycles + time + 2000;
        SecondInt = 2;
        SecondCount = 1;
        Seeking = false;
        Stat &= unchecked((byte)~StatSeek);
        Second[0] = Stat;
    }

    int Period => (Mode & 0x80) != 0 ? SectorCycles / 2 : SectorCycles;

    // ------------------------------------------------------------------ sectors

    void SectorStep()
    {
        long due = SectorAt;
        SectorAt = long.MaxValue;
        if (Disc == null) return;
        if (Seeking)
        {
            Seeking = false;
            Stat &= unchecked((byte)~StatSeek);
        }
        if (AfterSeek == 1) { Reading = true; Stat |= StatRead; AfterSeek = 0; }
        else if (AfterSeek == 2) { Playing = true; Stat |= StatPlay; AfterSeek = 0; PlayTrack = Disc.TrackAt(Lba)?.Number ?? 0; }
        if (Reading) ReadSector();
        else if (Playing) PlaySector();
        if (Reading || Playing) SectorAt = due + Period; // from the time it was due: the sector rate does not drift
    }

    void ReadSector()
    {
        var disc = Disc!;
        Span<byte> raw = PendingSector;
        if (!disc.ReadRaw(Lba, raw)) raw.Clear();
        int lba = Lba++;
        var track = disc.TrackAt(lba);
        if (track is not { IsData: true })
        {
            if ((Mode & 1) == 0) { StopActivity(); Error(0x40); return; } // CD-DA sectors need the CDDA mode bit
            MixCdda(raw);
        }
        raw.Slice(12, 8).CopyTo(LastHeader);
        HeaderValid = true;
        bool mode2 = raw[15] == 2;
        byte sm = raw[18];
        bool audioRt = mode2 && (sm & 0x44) == 0x44;
        bool filterOk = raw[16] == FilterFile && raw[17] == FilterChannel;
        if (audioRt && (Mode & 0x40) != 0 && ((Mode & 0x08) == 0 || filterOk))
        {
            DecodeXa(raw);
            return;
        }
        if ((Mode & 0x08) != 0 && audioRt) return;
        SectorWaiting = true; // the newest sector replaces an undelivered one (only one can wait)
        if ((IntFlags & 7) == 0) DeliverSector();
    }

    void DeliverSector()
    {
        SectorWaiting = false;
        Array.Copy(PendingSector, Sector, CdImage.RawSectorSize);
        SectorDelivered = true;
        Respond(1, [Stat]);
    }

    void PlaySector()
    {
        var disc = Disc!;
        if (Lba >= disc.LeadOut)
        {
            StopActivity();
            Stat &= unchecked((byte)~StatMotor);
            Respond(4, [Stat]);
            return;
        }
        var t = disc.TrackAt(Lba);
        if ((Mode & 0x02) != 0 && t != null && t.Number != PlayTrack && Lba >= t.Start)
        {
            StopActivity();
            Respond(4, [Stat]);
            return;
        }
        Span<byte> raw = PendingSector;
        if (!disc.ReadRaw(Lba, raw)) raw.Clear();
        if (t is { IsData: false }) MixCdda(raw);
        int lba = Lba++;
        if ((Mode & 0x04) != 0 && (IntFlags & 7) == 0)
        {
            Span<byte> q = stackalloc byte[12];
            disc.SubQ(lba, q);
            int f = Msf.FromBcd(q[9]);
            if (f % 10 == 0)
            {
                bool rel = (f / 10) % 2 == 1;
                Respond(1, [Stat, q[1], q[2], rel ? q[3] : q[7], rel ? (byte)(q[4] | 0x80) : q[8], rel ? q[5] : q[9], 0, 0]);
            }
        }
    }

    // ------------------------------------------------------------------ audio

    void MixCdda(ReadOnlySpan<byte> raw)
    {
        for (int i = 0; i < CdImage.RawSectorSize; i += 4)
        {
            int l = (short)(raw[i] | raw[i + 1] << 8), r = (short)(raw[i + 2] | raw[i + 3] << 8);
            Push(l, r);
        }
    }

    void Push(int l, int r)
    {
        if (Muted) { l = r = 0; }
        int ol = Clamp((l * AtvLL + r * AtvRL) >> 7), or = Clamp((r * AtvRR + l * AtvLR) >> 7);
        int next = (AudioWrite + 1) % AudioRing;
        if (next == AudioRead) return; // full: the SPU is behind (a speed-up); drop
        Audio[AudioWrite * 2] = (short)ol;
        Audio[AudioWrite * 2 + 1] = (short)or;
        AudioWrite = next;
    }

    static int Clamp(int v) => v < -32768 ? -32768 : v > 32767 ? 32767 : v;

    /// <summary>The next 44100 Hz CD sample for the SPU's CD input (silence when none is queued).</summary>
    public void NextSample(out int l, out int r)
    {
        if (AudioRead == AudioWrite) { l = r = 0; return; }
        l = Audio[AudioRead * 2];
        r = Audio[AudioRead * 2 + 1];
        AudioRead = (AudioRead + 1) % AudioRing;
    }

    static readonly int[] XaPos = [0, 60, 115, 98, 122];
    static readonly int[] XaNeg = [0, 0, -52, -55, -60];

    /// <summary>Decodes an XA-ADPCM sector (psx-spx "CDROM XA Audio ADPCM Compression") and resamples it to 44100 Hz
    /// (linear; the hardware's 25-point zigzag filter is not modelled).</summary>
    void DecodeXa(ReadOnlySpan<byte> raw)
    {
        byte ci = raw[19];
        bool stereo = (ci & 3) == 1, half = (ci & 4) != 0, eight = (ci & 0x30) == 0x10;
        if (AdpcmMute) return;
        var src = raw[24..];
        int outL = 0, outR = 0;
        Span<short> left = stackalloc short[18 * 8 * 28 / (stereo ? 2 : 1)];
        Span<short> right = stackalloc short[stereo ? 18 * 4 * 28 : 0];
        int blocks = eight ? 4 : 8;
        for (int p = 0; p < 18; p++)
        {
            var g = src.Slice(p * 128, 128);
            for (int blk = 0; blk < blocks; blk++)
            {
                int hdr = g[4 + blk];
                int shift = (hdr & 0xF) > 12 ? 9 : hdr & 0xF;
                int filter = (hdr >> 4) & 3;
                bool isRight = stereo && (blk & 1) == 1;
                int ch = isRight ? 1 : 0;
                int old = XaOld[ch], older = XaOlder[ch];
                for (int j = 0; j < 28; j++)
                {
                    int t;
                    if (eight) t = (sbyte)g[16 + j * 4 + blk];
                    else
                    {
                        int nib = (g[16 + j * 4 + (blk >> 1)] >> ((blk & 1) * 4)) & 0xF;
                        t = (nib << 28) >> 28;
                    }
                    int s = ((t << (eight ? 8 : 12)) >> shift) + ((old * XaPos[filter] + older * XaNeg[filter] + 32) >> 6);
                    s = Clamp(s);
                    older = old; old = s;
                    if (isRight) right[outR++] = (short)s;
                    else left[outL++] = (short)s;
                }
                XaOld[ch] = old; XaOlder[ch] = older;
            }
        }
        // resample 37800 (or 18900) Hz to 44100 Hz: 7 output samples for every 6 (or 3) input samples
        int inRate = half ? 18900 : 37800;
        int count = outL;
        for (; ; )
        {
            int idx = XaPhase / 44100;
            if (idx >= count) { XaPhase -= count * 44100; break; }
            int frac = XaPhase % 44100;
            int a = left[idx], b2 = idx + 1 < count ? left[idx + 1] : a;
            int l = a + (b2 - a) * frac / 44100;
            int r = l;
            if (stereo)
            {
                int ra = right[Math.Min(idx, outR - 1)], rb = idx + 1 < outR ? right[idx + 1] : ra;
                r = ra + (rb - ra) * frac / 44100;
            }
            Push(l, r);
            XaPhase += inRate;
        }
    }
}
