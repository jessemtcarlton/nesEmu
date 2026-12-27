using NesCore;
using NesCore.Media;

namespace PceCore;

/// <summary>
/// The CD-ROM² unit on the console's expansion bus: the CD interface (a SCSI-like drive at 1800h-1801h with its handshake lines,
/// the interrupt enables and flags, the drive reset, the CD-DA sample readback, the backup RAM unlock), the MSM5205 ADPCM with
/// its 64 KB of RAM (1808h-180Fh), the fader, the 64 KB of CD work RAM (pages 80h-87h), the Super System Card's 192 KB (68h-7Fh)
/// and its identification bytes (18C1h-18C3h), and the Arcade Card's 2 MB behind its four ports (pages 40h-43h, registers
/// 1A00h-1AFFh). IRQ2 is the unit's interrupt. The System Card it runs on is BeamRacer's own (<see cref="SystemCard"/>), the
/// console's HuCard area.
/// <para>Clean room: docs/cleanroom/PCECD.md. Behaviour the documents leave open is marked there "(unverified)".</para>
/// </summary>
public sealed partial class PceCd
{
    [NonState] readonly Pce _owner;

    internal PceCd(Pce owner, CdImage disc, bool superCard, bool arcadeCard)
    {
        _owner = owner;
        Disc = disc;
        SuperRam = superCard ? new byte[0x30000] : [];
        ArcadeRam = arcadeCard ? new byte[0x200000] : [];
        ArcadePorts = arcadeCard ? [new(), new(), new(), new()] : [];
        Reset();
    }

    /// <summary>The disc in the drive.</summary>
    [field: NonState] public CdImage Disc { get; }

    /// <summary>The unit's 64 KB of RAM (pages 80h-87h).</summary>
    public byte[] Ram { get; } = new byte[0x10000];
    /// <summary>The Super System Card's 192 KB (pages 68h-7Fh; empty with a 2.x card).</summary>
    public byte[] SuperRam { get; }
    /// <summary>The Arcade Card's 2 MB (empty without one).</summary>
    public byte[] ArcadeRam { get; }
    /// <summary>The ADPCM's 64 KB.</summary>
    public byte[] AdpcmRam { get; } = new byte[0x10000];

    /// <summary>The System Card the game runs on (0 = BeamRacer's own; the only one so far).</summary>
    public uint BiosId => 0;
    internal static bool CanUseBios(uint id) => id == 0;
#pragma warning disable IDE0060, CA1822 // one card so far: nothing to switch to
    internal void UseBios(uint id) { }
#pragma warning restore IDE0060, CA1822

    /// <summary>A Super System Card (3.0: the 192 KB, the identification bytes).</summary>
    public bool SuperCard => SuperRam.Length > 0;
    /// <summary>An Arcade Card (Pro: the 3.0 card with 2 MB).</summary>
    public bool ArcadeCard => ArcadeRam.Length > 0;

    internal Pce Owner => _owner;

    /// <summary>The unit asks for IRQ2: a flag of 1803h whose enable in 1802h is set.</summary>
    public bool Irq => (_irqFlags & _irqEnable & IrqMask) != 0;

    /// <summary>Interrupt flags (1803h) and enables (1802h bits 2-6): sector ready, transfer done, the ADPCM's half and end.</summary>
    public const byte IrqAdpcmHalf = 0x04, IrqAdpcmEnd = 0x08, IrqTransferDone = 0x20, IrqTransferReady = 0x40;
    const byte IrqMask = IrqAdpcmHalf | IrqAdpcmEnd | IrqTransferDone | IrqTransferReady;

    byte _irqFlags, _irqEnable;
    bool _ack;
    /// <summary>1803h bit 1: which CD-DA channel 1805h / 1806h give (toggles every sample).</summary>
    bool _sampleRight;

    /// <summary>Power on / reset of the unit (the RAMs keep their contents only across a reset; power on clears them).</summary>
    internal void Reset()
    {
        _irqFlags = 0; _irqEnable = 0; _ack = false;
        ResetDrive();
        ResetAdpcm();
        ResetAudio();
        ResetArcade();
    }

    internal void PowerOn()
    {
        Array.Clear(Ram); Array.Clear(SuperRam); Array.Clear(ArcadeRam); Array.Clear(AdpcmRam);
        Reset();
    }

    void SetFlag(byte flag, bool on)
    {
        byte before = _irqFlags;
        _irqFlags = on ? (byte)(_irqFlags | flag) : (byte)(_irqFlags & ~flag);
        if (before != _irqFlags) _owner.CdIrqChanged();
    }

    // ---------------------------------------------------------------- memory

    /// <summary>The pages the console's fast tables map: the CD RAM and the Super System Card's RAM (the Arcade Card's ports go
    /// through <see cref="ReadPage"/>).</summary>
    internal void Map(byte[]?[] readMap, int[] readOff, byte[]?[] writeMap, int[] writeOff)
    {
        for (int p = 0x80; p < 0x88; p++)
        {
            readMap[p] = writeMap[p] = Ram;
            readOff[p] = writeOff[p] = (p - 0x80) * 0x2000;
        }
        if (SuperCard)
            for (int p = 0x68; p < 0x80; p++)
            {
                readMap[p] = writeMap[p] = SuperRam;
                readOff[p] = writeOff[p] = (p - 0x68) * 0x2000;
            }
        if (ArcadeCard)
            for (int p = 0x40; p < 0x44; p++) { readMap[p] = null; writeMap[p] = null; }
    }

    // the Arcade Card's ports answer anywhere in their page
    internal byte ReadPage(int page) => page is >= 0x40 and < 0x44 && ArcadeCard ? ArcadeRead(page - 0x40, true) : (byte)0xFF;
    internal void WritePage(int page, byte v) { if (page is >= 0x40 and < 0x44 && ArcadeCard) ArcadeWrite(page - 0x40, v); }
    internal byte PeekPage(int page) => page is >= 0x40 and < 0x44 && ArcadeCard ? ArcadeRead(page - 0x40, false) : (byte)0xFF;

    // ---------------------------------------------------------------- registers (offset in the I/O page, 1800h-1BFFh)

    /// <summary>Every access to the unit's registers (offset, value, written), for the test tool's tracing.</summary>
    [NonState] public Action<int, byte, bool>? IoTrace;

    internal byte ReadRegister(int off)
    {
        byte v = ReadRegisterCore(off);
        IoTrace?.Invoke(off, v, false);
        return v;
    }

    byte ReadRegisterCore(int off)
    {
        if ((off & 0x3FF) >= 0x200) return ArcadeCard && (off & 0x300) == 0x200 ? ArcadeRegister(off & 0xFF) : (byte)0xFF;
        int r = off & 0xFF;
        if (r >= 0xC0)
        {
            // the Super System Card answers AAh 55h 03h at 18C1h-18C3h (2.x cards and no card: FFh) (unverified)
            if (!SuperCard) return 0xFF;
            return (r & 0xF) switch { 1 => 0xAA, 2 => 0x55, 3 => 0x03, _ => 0xFF };
        }
        switch (r & 0x0F)
        {
            case 0x0: return DriveStatus();
            case 0x1: return _bus;
            case 0x2: return (byte)(_irqEnable | (_ack ? 0x80 : 0));
            case 0x3:
                {
                    _owner.BramUnlocked = false; // a read here locks the backup RAM (pcetech.txt)
                    byte v = (byte)(_irqFlags | (_sampleRight ? 0x02 : 0));
                    _sampleRight = !_sampleRight;
                    return v;
                }
            case 0x4: return _resetLine ? (byte)0x02 : (byte)0;
            case 0x5: return (byte)(_sampleRight ? _sampleR : _sampleL);
            case 0x6: return (byte)((_sampleRight ? _sampleR : _sampleL) >> 8);
            case 0x7: return (byte)(_owner.BramUnlocked ? 0x80 : 0);
            case 0x8:
                {
                    // the data port with an automatic acknowledge (the BIOS's reads)
                    byte v = _bus;
                    if (_phase == Phase.DataIn && _req) AckByte();
                    return v;
                }
            case 0xA: return AdpcmReadData();
            case 0xB: return _dmaControl;
            case 0xC: return AdpcmStatus();
            case 0xD: return _adpcmControl;
            default: return 0xFF;
        }
    }

    internal void WriteRegister(int off, byte v)
    {
        IoTrace?.Invoke(off, v, true);
        if ((off & 0x3FF) >= 0x200) { if (ArcadeCard && (off & 0x300) == 0x200) ArcadeWriteRegister(off & 0xFF, v); return; }
        int r = off & 0xFF;
        if (r == 0xF0) { NoteBiosCall(v); return; } // BeamRacer's System Card names the routine it runs (an unused address; syscard.s)
        if (r >= 0xC0) return;
        switch (r & 0x0F)
        {
            case 0x0: Select(); break;
            case 0x1: _hostData = v; break;
            case 0x2:
                {
                    bool ack = (v & 0x80) != 0;
                    _irqEnable = (byte)(v & IrqMask);
                    if (ack && !_ack) AckRise();
                    else if (!ack && _ack) AckFall();
                    _ack = ack;
                    _owner.CdIrqChanged();
                    break;
                }
            case 0x4:
                {
                    bool reset = (v & 0x02) != 0;
                    if (reset && !_resetLine) ResetDriveLine();
                    _resetLine = reset;
                    break;
                }
            case 0x7: if ((v & 0x80) != 0) _owner.BramUnlocked = true; break;
            case 0x8: _adpcmLatch = (ushort)((_adpcmLatch & 0xFF00) | v); break;
            case 0x9: _adpcmLatch = (ushort)((_adpcmLatch & 0x00FF) | v << 8); break;
            case 0xA: AdpcmWriteData(v); break;
            case 0xB: _dmaControl = v; if ((v & 3) != 0) RunDma(); break;
            case 0xD: AdpcmControl(v); break;
            case 0xE: _adpcmRate = (byte)(v & 0x0F); break;
            case 0xF: SetFader(v); break;
        }
    }

    // ---------------------------------------------------------------- time

    /// <summary>Runs the unit for <paramref name="masterClocks"/> (called after every CPU step).</summary>
    internal void Advance(int masterClocks)
    {
        if (_driveTimer != Idle && (_driveTimer -= masterClocks) <= 0) DriveEvent();
        if (_cdda != CddaState.Off) AdvanceCdda(masterClocks);
        if (_adpcmPlaying) AdvanceAdpcm(masterClocks);
    }

    // ---------------------------------------------------------------- states

    internal void AfterStateLoad() { }

    internal bool IsConsistent() =>
        Ram.Length == 0x10000 && AdpcmRam.Length == 0x10000 && (SuperRam.Length is 0 or 0x30000) && (ArcadeRam.Length is 0 or 0x200000)
        && ArcadePorts.Length == (ArcadeCard ? 4 : 0) && _sector.Length == CdImage.UserDataSize && _command.Length == 16
        && _reply.Length == 16 && _cddaSamples.Length == 1176
        && _sectorPos is >= 0 and <= CdImage.UserDataSize && _sectorLen is >= 0 and <= CdImage.UserDataSize
        && _commandLen is >= 0 and <= 16 && _replyPos is >= 0 and <= 16 && _replyLen is >= 0 and <= 16
        && _cddaIndex is >= 0 and <= 1176 && Enum.IsDefined(_phase) && Enum.IsDefined(_cdda) && _adpcmStep is >= 0 and < 49
        && _adpcmSample is >= -2048 and <= 2047 && _faderVolume is >= 0 and <= 1;

    internal void Hash(Action<byte[]> bytes, Action<long> word)
    {
        bytes(Ram); bytes(SuperRam); bytes(AdpcmRam);
        word(_irqFlags); word(_irqEnable); word((int)_phase); word(_readLba); word(_sectorsLeft); word(_driveTimer);
        word((int)_cdda); word(_cddaLba); word(_adpcmRead); word(_adpcmWrite); word(_adpcmLength); word(_adpcmSample);
    }
}
