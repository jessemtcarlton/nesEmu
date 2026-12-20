using NesCore.Audio;

namespace NesCore.Mappers;

/// <summary>
/// Famicom Disk System RAM adapter (mapper 20 style): 32 KB PRG RAM at $6000-$DFFF, 8 KB CHR RAM, BIOS at $E000,
/// timer IRQ ($4020-$4023), disk drive ($4024-$4026 / $4030-$4033) and wavetable audio ($4040-$4097).
/// Disk sides are held as raw drive streams (gap, 0x80 mark, block, CRC, gap...) so the BIOS sees real gaps and CRCs
/// and writes land physically; they are converted back to the compact .fds layout for saving.
/// </summary>
public sealed class FdsMapper : Mapper
{
    /// <summary>Debug hook (tools only).</summary>
    public static Action<string>? Trace;
    const int ByteCycles = 149;
    const int HeadDelay = 50000;

    readonly FdsAudio _audio = new();
    /// <summary>The BIOS the game runs on (<see cref="Systems.IBiosCore"/>: 0 = built-in, else the CRC32 of the user's disksys.rom).
    /// Saved, so that a state carries it; a state from before it existed keeps the running BIOS's value (StateFormat).</summary>
    uint _biosId;
    /// <summary>The identity of the image in Cart.Prg now (what <see cref="_biosId"/> is checked against after a load).</summary>
    [NonState] uint _runningBios;
    readonly int _rawSize;
    readonly int _sides;
    /// <summary>All sides' raw streams, concatenated (rawSize each). This is part of the save state.</summary>
    byte[] _disk;
    bool _dirty;

    // timer
    int _irqReload, _irqCounter;
    bool _irqRepeat, _irqEnabled, _timerIrq;
    bool _diskRegEnabled = true;
    /// <summary>$4023 bit 1. Real hardware (and Mesen) ignore $4040-$4092 writes while it is clear; this emulator does not gate
    /// them yet (an accuracy change to make with a real-BIOS test, not in passing). Kept so save states carry the register.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0052", Justification = "register state, see summary")]
    bool _soundRegEnabled = true;

    // drive
    int _side = -1;           // inserted side or -1
    int _pendingSide = -1, _insertCountdown;
    bool _motor, _reset, _readMode = true, _crcCtl, _ready, _diskIrqEnabled;
    bool _scanning, _endOfHead = true, _stalled, _gapEnded, _transfer, _diskIrq, _badCrc;
    int _pos, _delay, _crcCount;
    ushort _crc;
    byte _dataReg, _writeReg, _extOut;

    public FdsMapper(Nes nes, Cartridge cart) : base(nes, cart)
    {
        var src = cart.FdsSides ?? throw new NotSupportedException("Mapper 20 (FDS) needs a disk image");
        _sides = src.Length;
        _rawSize = FdsDisk.RawSizeFor(src);
        _disk = new byte[_rawSize * _sides];
        for (int i = 0; i < _sides; i++)
        {
            var raw = new byte[_rawSize];
            FdsDisk.ToRaw(src[i], _rawSize, raw);
            Array.Copy(raw, 0, _disk, i * _rawSize, _rawSize);
        }
        _side = 0;
        Mirroring = MirrorMode.Vertical;
        _biosId = _runningBios = IdOf(cart.Prg);
    }

    static uint IdOf(byte[] bios) => FdsBios.IsBuiltIn(bios) ? Systems.BiosIds.BuiltIn : Cartridge.Crc32Of(bios);

    /// <summary>The BIOS the game runs on (<see cref="Systems.IBiosCore.BiosId"/>).</summary>
    public uint BiosId => _runningBios;

    /// <summary>The image of BIOS <paramref name="id"/>: the built-in one, or the user's disksys.rom when its CRC matches; else null.</summary>
    byte[]? FindBios(uint id) => id == Systems.BiosIds.BuiltIn ? FdsBios.BuiltIn
        : FdsBios.FindOriginal(Cart.Path) is { Length: 0x2000 } b && Cartridge.Crc32Of(b) == id ? b : null;

    /// <summary>Runs the game on BIOS <paramref name="id"/> from now on (<see cref="Systems.IBiosCore.UseBios"/>). False when it is not found.</summary>
    public bool UseBios(uint id)
    {
        if (id == _runningBios) { _biosId = id; return true; }
        var image = FindBios(id);
        if (image == null || Cart.Prg.Length != image.Length) return false;
        Array.Copy(image, Cart.Prg, image.Length); // in place: the CPU's view of $E000-$FFFF reads Cart.Prg
        _biosId = _runningBios = id;
        return true;
    }

    /// <summary>After a full state load (<see cref="Nes.LoadState"/>, before it commits): the state's BIOS runs from here, or the
    /// load is refused when that BIOS is not available (InvalidDataException; the caller puts the old state back).</summary>
    internal void UseStateBios()
    {
        if (_biosId != _runningBios && !UseBios(_biosId))
            throw new InvalidDataException(Systems.BiosIds.Missing(Systems.ConsoleSystem.Nes, _biosId, "save state"));
    }

    /// <summary>A raw snapshot (rewind, rollback) from before a full state load switched the BIOS: switch back when possible.</summary>
    public override void AfterStateLoad()
    {
        base.AfterStateLoad();
        if (_biosId != _runningBios && !UseBios(_biosId)) _biosId = _runningBios;
    }

    public override string Name => "FDS";
    public override bool HasExpansionAudio => true;
    public override float ExpansionAudio => _audio.Output;
    public override bool Irq => _timerIrq || _diskIrq;

    // ---------------- disk API ----------------
    public int SideCount => _sides;
    /// <summary>Raw drive streams of all sides (for tools/tests).</summary>
    public byte[] RawDisk => _disk;
    public int RawSideSize => _rawSize;
    /// <summary>Currently inserted side (0-based) or -1 when ejected.</summary>
    public int CurrentSide => _side;
    /// <summary>Side that will be inserted shortly (after <see cref="SwitchSide"/>), or -1.</summary>
    public int PendingSide => _pendingSide;
    /// <summary>True once the disk has been written to by the game since load.</summary>
    public bool DiskModified => _dirty;
    public void ClearModified() => _dirty = false;

    public void Eject() { _side = -1; _pendingSide = -1; ResetDrive(); }

    public void Insert(int side)
    {
        if (side < 0 || side >= _sides) return;
        _side = side; _pendingSide = -1; ResetDrive();
    }

    /// <summary>Ejects, then inserts <paramref name="side"/> after ~0.5 s so the BIOS notices the swap.</summary>
    public void SwitchSide(int side)
    {
        if (side < 0 || side >= _sides) return;
        _side = -1; ResetDrive();
        _pendingSide = side; _insertCountdown = 900_000;
    }

    void ResetDrive()
    {
        _pos = 0; _delay = 0; _scanning = false; _endOfHead = true; _stalled = false; _gapEnded = false;
        _transfer = false; _diskIrq = false;
    }

    /// <summary>The modified disk as a compact .fds image (with fwNES header).</summary>
    public byte[] ExportImage()
    {
        var sides = new byte[_sides][];
        for (int i = 0; i < _sides; i++) sides[i] = FdsDisk.FromRaw(_disk, i * _rawSize, _rawSize);
        return FdsDisk.Join(sides, true);
    }

    /// <summary>Replaces the disk contents from an .fds image of the same side count (e.g. the saved sidecar). Returns false if incompatible.</summary>
    public bool ImportImage(byte[] fds)
    {
        var s = FdsDisk.ParseSides(fds);
        if (s.Length != _sides) return false;
        for (int i = 0; i < _sides; i++)
        {
            var raw = new byte[_rawSize];
            FdsDisk.ToRaw(s[i], _rawSize, raw);
            Array.Copy(raw, 0, _disk, i * _rawSize, _rawSize);
        }
        _dirty = false;
        return true;
    }

    // ---------------- reset ----------------
    public override void Reset(bool hard)
    {
        if (hard) { Array.Clear(PrgRam); Array.Clear(Cart.Chr); }
        _irqReload = _irqCounter = 0; _irqRepeat = _irqEnabled = _timerIrq = false;
        _diskRegEnabled = _soundRegEnabled = true;
        _motor = _reset = false; _readMode = true; _crcCtl = _ready = _diskIrqEnabled = false;
        _transfer = _diskIrq = _badCrc = false; _extOut = 0;
        ResetDrive();
        _audio.Reset();
        Mirroring = MirrorMode.Vertical;
    }

    // ---------------- timing ----------------
    public override void CpuCycle()
    {
        if (_irqEnabled)
        {
            if (_irqCounter == 0)
            {
                _timerIrq = true;
                _irqCounter = _irqReload;
                if (!_irqRepeat) _irqEnabled = false;
            }
            else _irqCounter--;
        }
        if (_insertCountdown > 0 && --_insertCountdown == 0 && _pendingSide >= 0) { _side = _pendingSide; _pendingSide = -1; ResetDrive(); }
        ClockDrive();
        _audio.Clock();
    }

    void UpdateCrc(byte b) => _crc = FdsDisk.Crc(_crc, b);

    void ClockDrive()
    {
        if (_side < 0) { _endOfHead = true; _scanning = false; return; }
        if (!_motor) { _endOfHead = true; _scanning = false; _pos = 0; _stalled = false; _gapEnded = false; return; }
        if (_stalled) return;
        if (_reset && !_scanning) return;
        if (_endOfHead) { _endOfHead = false; _delay = HeadDelay; _pos = 0; _gapEnded = false; return; }
        if (_delay > 0) { _delay--; return; }

        _scanning = true;
        int idx = _side * _rawSize + _pos;
        bool irq = false;
        if (_readMode)
        {
            byte b = _disk[idx];
            if (!_ready) { _gapEnded = false; _crc = 0; _crcCount = 0; }
            else if (!_gapEnded)
            {
                if (b != 0) { _gapEnded = true; _crc = 0; _crcCount = 0; }
            }
            else
            {
                _dataReg = b; _transfer = true; irq = true;
                UpdateCrc(b);
                if (_crcCtl && ++_crcCount == 2) _badCrc = _crc != 0;
            }
        }
        else
        {
            byte w = 0;
            if (_ready)
            {
                if (_crcCtl) { w = _crcCount == 0 ? (byte)_crc : _crcCount == 1 ? (byte)(_crc >> 8) : (byte)0; if (_crcCount < 2) _crcCount++; }
                else
                {
                    w = _writeReg;
                    // the start mark (first non-zero byte after the gap) is not part of the CRC
                    if (!_gapEnded) { if (w != 0) { _gapEnded = true; _crc = 0; } }
                    else UpdateCrc(w);
                }
                _transfer = true; irq = true;
            }
            else { _gapEnded = false; _crc = 0; _crcCount = 0; }
            if (_disk[idx] != w) { _disk[idx] = w; _dirty = true; }
            if (Trace != null && (_ready || w != 0)) Trace($"  WRITE pos={_pos} {w:X2} ready={_ready} crcCtl={_crcCtl}");
        }
        if (irq && _diskIrqEnabled) _diskIrq = true;
        _delay = ByteCycles;
        if (++_pos >= _rawSize) { _pos = 0; _endOfHead = true; _scanning = false; _stalled = true; _gapEnded = false; }
    }

    // ---------------- CPU bus ----------------
    public override int CpuRead(ushort addr)
    {
        if (addr >= 0xE000) return Cart.Prg[addr & 0x1FFF];
        if (addr >= 0x6000) return PrgRam[addr - 0x6000];
        if (addr < 0x4030) return _audio.Handles(addr) ? _audio.Read(addr) : -1;
        if (addr >= 0x4040 && addr < 0x4098) return _audio.Handles(addr) ? _audio.Read(addr) : -1;
        switch (addr)
        {
            case 0x4030:
                {
                    int v = (_timerIrq ? 1 : 0) | (_transfer ? 2 : 0) | (_badCrc ? 0x10 : 0) | (_endOfHead ? 0x40 : 0)
                        | (_scanning ? 0x80 : 0) | (Mirroring == MirrorMode.Horizontal ? 8 : 0);
                    _timerIrq = false;
                    return v;
                }
            case 0x4031:
                _transfer = false; _diskIrq = false;
                return _dataReg;
            case 0x4032:
                return (_side < 0 ? 1 : 0) | (_side < 0 || !_scanning ? 2 : 0) | (_side < 0 ? 4 : 0) | 0x40;
            case 0x4033:
                return (_extOut & 0x7F) | 0x80;
        }
        return -1;
    }

    public override int CpuPeek(ushort addr)
    {
        if (addr >= 0xE000 || addr >= 0x6000) return CpuRead(addr);
        switch (addr)
        {
            case 0x4030:
                return (_timerIrq ? 1 : 0) | (_transfer ? 2 : 0) | (_badCrc ? 0x10 : 0) | (_endOfHead ? 0x40 : 0)
                    | (_scanning ? 0x80 : 0) | (Mirroring == MirrorMode.Horizontal ? 8 : 0);
            case 0x4031: return _dataReg;
        }
        return CpuRead(addr);
    }

    public override void CpuWrite(ushort addr, byte v)
    {
        if (addr >= 0xE000) return;
        if (addr >= 0x6000) { PrgRam[addr - 0x6000] = v; return; }
        if (addr >= 0x4040) { _audio.Write(addr, v); return; }
        switch (addr)
        {
            case 0x4020: _irqReload = (_irqReload & 0xFF00) | v; break;
            case 0x4021: _irqReload = (_irqReload & 0x00FF) | (v << 8); break;
            case 0x4022:
                _irqRepeat = (v & 1) != 0;
                _irqEnabled = (v & 2) != 0 && _diskRegEnabled;
                if (_irqEnabled) _irqCounter = _irqReload; else _timerIrq = false;
                break;
            case 0x4023:
                _diskRegEnabled = (v & 1) != 0;
                _soundRegEnabled = (v & 2) != 0;
                if (!_diskRegEnabled) { _irqEnabled = false; _timerIrq = false; _diskIrq = false; }
                break;
            case 0x4024:
                if (_diskRegEnabled) { _writeReg = v; _transfer = false; _diskIrq = false; if (Trace != null && !_readMode) Trace($"  $4024={v:X2} pos={_pos}"); }
                break;
            case 0x4025:
                if (!_diskRegEnabled) break;
                _motor = (v & 1) != 0;
                _reset = (v & 2) != 0;
                _readMode = (v & 4) != 0;
                Mirroring = (v & 8) != 0 ? MirrorMode.Horizontal : MirrorMode.Vertical;
                bool crc = (v & 0x10) != 0;
                if (crc && !_crcCtl) _crcCount = 0;
                _crcCtl = crc;
                _ready = (v & 0x40) != 0;
                if (!_ready) { _gapEnded = false; _crc = 0; _crcCount = 0; }   // clearing "transfer ready" re-arms start-mark detection immediately
                _diskIrqEnabled = (v & 0x80) != 0;
                _diskIrq = false;
                if (!_motor || _reset) _stalled = false;
                break;
            case 0x4026:
                if (_diskRegEnabled) _extOut = v;
                break;
        }
    }

    // ---------------- PPU side: 8 KB CHR RAM ----------------
    public override byte ChrRead(ushort addr) => Cart.Chr[addr & 0x1FFF];
    public override void ChrWrite(ushort addr, byte value) => Cart.Chr[addr & 0x1FFF] = value;
}
