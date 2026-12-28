using CommodoreCore;
using Mos6502Core;
using NesCore.Music;
using NesCore.Systems;

namespace MusicCore;

/// <summary>
/// SID tunes (PSID and RSID, the High Voltage SID Collection's format, "SID_file_format.txt") on the Commodore core's 6510 and SID,
/// in a small C64 of their own: 64 KB of RAM, the SID(s), CIA 1's timer A and interrupt register, the VIC-II's raster counter and
/// raster interrupt, the processor port's banking of the I/O area, and a few bytes of KERNAL: the IRQ entry at FF48h (saves the
/// registers, JMP (0314h)) and the exits at EA31h / EA81h (restore, RTI), so tunes that hook the KERNAL's interrupt work. There
/// is no BASIC, no character set, no disk and no CIA 2 (its NMI).
///
/// Header (big-endian): "PSID" / "RSID", version, data offset, load address (0: the data's first two bytes, little-endian), init
/// address (0: the load address), play address (0: the tune installs its own interrupt), songs, start song (1-based), speed bits
/// (per song, bit set: CIA 1 timer rate, else the video frame), name, author, released; version 2+: flags (bits 2-3 clock: PAL /
/// NTSC; bits 4-5 SID model: 6581 / 8580), version 3+: second SID address, version 4+: third. INIT gets the song in A (0-based).
/// A PSID with a play address has PLAY called at its rate; otherwise (and for RSID) the tune's interrupts drive it. RSID tunes that
/// need more of the machine than this (CIA 2, the BASIC interpreter, the real KERNAL's routines, a C64's exact cycle timing of
/// the VIC's bad lines) may not play: they need a fuller C64 environment (the C64 core would be one, not used here).
/// </summary>
public sealed class SidEngine : MusicEngine, IMos6502Bus
{
    const ushort Sentinel = 0x0000; // a return address no routine runs: the driver sees a routine has returned when PC gets there
    readonly byte[] _ram = new byte[0x10000];
    readonly byte[] _data;
    readonly int _load, _init, _play, _songs, _start;
    readonly uint _speed;
    readonly bool _rsid, _ntsc;
    readonly int[] _sidAddr;
    readonly Sid[] _sids;
    readonly Mos6502 _cpu;
    readonly float[][] _sidBuf;
    // the machine
    byte _port = 0x37;
    int _ciaLatch, _ciaCounter;
    byte _ciaCtrl, _ciaMask, _ciaIcr;
    int _rasterCycle, _raster, _rasterCompare;
    byte _vicIrqEnable, _vicIrqLatch;
    readonly byte[] _vic = new byte[0x40];
    // the driver
    bool _inRoutine;
    long _cycle, _nextPlay;
    int _song;
    readonly int _lines, _lineCycles;
    readonly double _clock;

    public SidEngine(byte[] d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (d.Length < 0x76 + 2) throw new InvalidDataException("The SID file is too short.");
        _rsid = d[0] == 'R';
        int version = U16(d, 4), dataOffset = U16(d, 6);
        if (version is < 1 or > 4) throw new InvalidDataException($"SID version {version} is not supported.");
        if (dataOffset is not (0x76 or 0x7C) || dataOffset >= d.Length) throw new InvalidDataException("The SID header's data offset is wrong.");
        _load = U16(d, 8); _init = U16(d, 10); _play = U16(d, 12);
        _songs = Math.Clamp((int)U16(d, 14), 1, MusicLimits.MaxTracks);
        _start = Math.Clamp(U16(d, 16) - 1, 0, _songs - 1);
        _speed = (uint)(d[0x12] << 24 | d[0x13] << 16 | d[0x14] << 8 | d[0x15]);
        int flags = version >= 2 && dataOffset >= 0x7C ? U16(d, 0x76) : 0;
        if (_rsid && (flags & 0x02) != 0) throw new InvalidDataException("This RSID tune is a C64 BASIC program; it needs the BASIC interpreter (not available in the music player).");
        if ((flags & 0x01) != 0) throw new InvalidDataException("Compute!'s Sidplayer (MUS) tunes are not supported.");
        _ntsc = ((flags >> 2) & 3) == 2;
        var model = ((flags >> 4) & 3) == 2 ? SidModel.Mos8580 : SidModel.Mos6581;
        var data = d.AsSpan(dataOffset);
        if (_load == 0)
        {
            if (data.Length < 2) throw new InvalidDataException("The SID file has no data.");
            _load = data[0] | data[1] << 8;
            data = data[2..];
        }
        if (data.Length == 0 || _load + data.Length > 0x10000) throw new InvalidDataException("The SID tune does not fit in the C64's memory.");
        if (_load < 0x0002) throw new InvalidDataException("The SID tune loads over the processor port.");
        _data = data.ToArray();
        if (_init == 0) _init = _load;
        if (_rsid)
        {
            // the format's RSID rules (tunes that break them are to be rejected)
            if (U16(d, 8) != 0 || _play != 0 || _speed != 0) throw new InvalidDataException("This RSID file breaks the format's rules (a load or play address, or speed bits).");
            if (_load < 0x07E8) throw new InvalidDataException("This RSID tune loads below 07E8h.");
            if (_init is >= 0xA000 and < 0xC000 or >= 0xD000 || _init < _load || _init >= _load + _data.Length)
                throw new InvalidDataException("This RSID tune's INIT address is outside its data or in ROM / I/O.");
        }
        var addrs = new List<int> { 0xD400 };
        if (version >= 3 && dataOffset >= 0x7C && ExtraSid(d[0x7A]) is int s2) addrs.Add(s2);
        if (version >= 4 && dataOffset >= 0x7C && ExtraSid(d[0x7B]) is int s3 && !addrs.Contains(s3)) addrs.Add(s3);
        _sidAddr = [.. addrs];
        _clock = _ntsc ? 1022727 : 985248;
        _lines = _ntsc ? 263 : 312; _lineCycles = _ntsc ? 65 : 63;
        _sids = new Sid[_sidAddr.Length];
        _sidBuf = new float[_sidAddr.Length][];
        for (int i = 0; i < _sids.Length; i++)
        {
            var m = i == 0 ? model : ((flags >> (i == 1 ? 6 : 8)) & 3) switch { 1 => SidModel.Mos6581, 2 => SidModel.Mos8580, _ => model };
            _sids[i] = new Sid(m) { ClockRate = _clock };
            _sidBuf[i] = new float[4096];
        }
        _cpu = new Mos6502(this);
        Tags.Format = _rsid ? "RSID" : "PSID";
        Tags.System = ConsoleSystem.Commodore64;
        Tags.Title = FixedText(d.AsSpan(0x16, 32)); Tags.Game = Tags.Title;
        Tags.Artist = FixedText(d.AsSpan(0x36, 32));
        Tags.Copyright = FixedText(d.AsSpan(0x56, 32));
        Tags.Chips = string.Join(" + ", _sids.Select(x => x.Model == SidModel.Mos8580 ? "SID 8580" : "SID 6581")) + (_ntsc ? " (NTSC)" : " (PAL)");
    }

    static int U16(byte[] d, int at) => d[at] << 8 | d[at + 1];

    /// <summary>A second / third SID's address from its header byte (0: none; even values D42h-D7Eh and DE0h-DFEh).</summary>
    static int? ExtraSid(byte b)
    {
        if (b == 0 || (b & 1) != 0) return null;
        if (b is >= 0x42 and <= 0x7F || b >= 0xE0) return 0xD000 + b * 16;
        return null;
    }

    public override int TrackCount => _songs;
    public override int DefaultTrack => _start;

    /// <summary>The SID model the tune asks for can be changed (6581 / 8580) for the next track.</summary>
    public SidModel Model
    {
        get => _sids[0].Model;
        set { foreach (var s in _sids) s.Model = value; }
    }

    bool CiaSpeed(int song) => (_speed >> Math.Min(song, 31) & 1) != 0;

    protected override void StartTrack(int track)
    {
        _song = track;
        Array.Clear(_ram);
        _data.CopyTo(_ram, _load);
        // the KERNAL's interrupt vector and its RAM vector
        _ram[0x0314] = 0x31; _ram[0x0315] = 0xEA;
        _port = _rsid ? (byte)0x37 : BankFor(_init);
        _ram[0x02A6] = (byte)(_ntsc ? 0 : 1); // the KERNAL's PAL / NTSC flag
        _ram[0] = 0x2F; _ram[1] = _port;
        foreach (var s in _sids) { s.Reset(); s.SampleRate = OutputRate; s.ClearAudio(); }
        _vicIrqLatch = 0; _rasterCycle = 0; _raster = 0;
        Array.Clear(_vic);
        // CIA 1 timer A as the KERNAL leaves it: about 60 interrupts a second; enabled only for tunes that run on interrupts
        _ciaLatch = _ciaCounter = _ntsc ? 0x4295 : 0x4025;
        _ciaCtrl = 0x11; _ciaIcr = 0;
        // the format's default environment: an RSID tune (and a PSID tune on the CIA speed without a PLAY address) gets CIA 1's
        // interrupt, a PSID tune on the frame speed without one the VIC's raster interrupt (a line below 100h); with a PLAY address
        // the player calls PLAY itself and both are off
        bool cia = _rsid || CiaSpeed(track);
        _ciaMask = (byte)(_play == 0 && cia ? 0x01 : 0x00);
        _rasterCompare = _rsid ? 0x137 : 0x000;
        _vicIrqEnable = (byte)(_play == 0 && !cia ? 0x01 : 0x00);
        _cpu.PowerOn();
        _cpu.Jump(Sentinel);
        _cpu.S = 0xFF;
        _cpu.P = Mos6502.FlagU | Mos6502.FlagI;
        _cycle = 0;
        InputRate = OutputRate;
        Call(_init, (byte)track);
        _nextPlay = 0;
    }

    /// <summary>The bank register for a PSID routine at <paramref name="addr"/>, as the format's default environment gives it:
    /// 37h below A000h, 36h below D000h, 34h (RAM only) for D000h-DFFFh, 35h from E000h.</summary>
    static byte BankFor(int addr) => addr switch { < 0xA000 => 0x37, < 0xD000 => 0x36, < 0xE000 => 0x34, _ => 0x35 };

    void Call(int addr, byte a)
    {
        _cpu.A = a; _cpu.X = 0; _cpu.Y = 0;
        PushReturn(Sentinel);
        _cpu.Jump((ushort)addr);
        _inRoutine = true;
    }

    void PushReturn(ushort to)
    {
        ushort r = (ushort)(to - 1);
        Write((ushort)(0x100 + _cpu.S), (byte)(r >> 8)); _cpu.S--;
        Write((ushort)(0x100 + _cpu.S), (byte)r); _cpu.S--;
    }

    long PlayPeriod
    {
        get
        {
            if (!CiaSpeed(_song)) return (long)_lines * _lineCycles;
            int latch = _ciaLatch == 0 ? (_ntsc ? 0x4295 : 0x4025) : _ciaLatch;
            return latch + 1;
        }
    }

    protected override void Generate()
    {
        // one video frame of the machine
        long end = _cycle + (long)_lines * _lineCycles;
        while (_cycle < end)
        {
            if (_play != 0 && _cycle >= _nextPlay && !_inRoutine)
            {
                _port = BankFor(_play); _ram[1] = _port;
                Call(_play, 0);
                _nextPlay = _cycle + PlayPeriod;
            }
            int c;
            if (_inRoutine && _cpu.PC == Sentinel) _inRoutine = false;
            if (_inRoutine) c = _cpu.Step();
            else if (Irq && (_cpu.P & Mos6502.FlagI) == 0) { EnterIrq(); c = 7; }
            else c = _play != 0 ? (int)Math.Clamp(Math.Min(_nextPlay, end) - _cycle, 1, 64) : 8;
            Tick(c);
        }
        Drain();
    }

    bool Irq => (_ciaIcr & _ciaMask & 0x1F) != 0 || (_vicIrqLatch & _vicIrqEnable & 0x0F) != 0;

    /// <summary>An interrupt taken while the driver idles (the CPU at its sentinel): the 6502's sequence by hand, returning to the
    /// sentinel by RTI.</summary>
    void EnterIrq()
    {
        Write((ushort)(0x100 + _cpu.S), (byte)(Sentinel >> 8)); _cpu.S--;
        Write((ushort)(0x100 + _cpu.S), (byte)Sentinel); _cpu.S--;
        Write((ushort)(0x100 + _cpu.S), (byte)((_cpu.P | Mos6502.FlagU) & ~Mos6502.FlagB)); _cpu.S--;
        _cpu.P |= Mos6502.FlagI;
        _cpu.Jump((ushort)(Read(0xFFFE) | Read(0xFFFF) << 8));
        _inRoutine = true;
    }

    void Tick(int c)
    {
        _cycle += c;
        foreach (var s in _sids) s.Clock(c);
        // CIA 1 timer A (continuous mode; one-shot stops at underflow)
        if ((_ciaCtrl & 1) != 0)
        {
            _ciaCounter -= c;
            while (_ciaCounter < 0)
            {
                _ciaIcr |= 0x01;
                _ciaCounter += _ciaLatch + 1;
                if ((_ciaCtrl & 0x08) != 0) { _ciaCtrl &= 0xFE; _ciaCounter = _ciaLatch; break; }
            }
        }
        // the VIC-II's raster line and its interrupt
        _rasterCycle += c;
        while (_rasterCycle >= _lineCycles)
        {
            _rasterCycle -= _lineCycles;
            _raster = _raster + 1 == _lines ? 0 : _raster + 1;
            if (_raster == _rasterCompare) _vicIrqLatch |= 0x01;
        }
        _cpu.IrqLine = Irq;
    }

    void Drain()
    {
        int n = _sids[0].ReadSamples(_sidBuf[0]);
        for (int k = 1; k < _sids.Length; k++) n = Math.Min(n, _sids[k].ReadSamples(_sidBuf[k]));
        for (int i = 0; i < n; i++)
        {
            float a = _sidBuf[0][i];
            if (_sids.Length == 1) { EmitOutput(a, a); continue; }
            float b = _sidBuf[1][i] + (_sids.Length > 2 ? _sidBuf[2][i] : 0);
            EmitOutput(a * 0.7f + b * 0.3f, b * 0.7f + a * 0.3f);
        }
    }

    // ------------------------------------------------------------------ the bus

    bool IoVisible => (_port & 3) != 0 && (_port & 4) != 0;
    bool KernalVisible => (_port & 2) != 0;

    public byte Read(ushort a)
    {
        if (a < 2) return a == 0 ? (byte)0x2F : _port;
        if (a is >= 0xD000 and < 0xE000 && IoVisible) return ReadIo(a);
        if (a >= 0xE000 && KernalVisible && Kernal(a) is byte k) return k;
        return _ram[a];
    }

    public void Write(ushort a, byte v)
    {
        if (a == 1) { _port = v; _ram[1] = v; return; }
        if (a is >= 0xD000 and < 0xE000 && IoVisible) { WriteIo(a, v); return; }
        _ram[a] = v;
    }

    /// <summary>The few KERNAL bytes this machine has: the IRQ entry, the exits a tune's handler jumps to, the vectors.</summary>
    static byte? Kernal(int a) => a switch
    {
        >= 0xFF48 and < 0xFF48 + 9 => IrqEntry[a - 0xFF48],
        >= 0xEA31 and < 0xEA31 + 10 => IrqExit[a - 0xEA31],
        >= 0xEA81 and < 0xEA81 + 7 => IrqExit[a - 0xEA81 + 3],
        0xFFFE => 0x48, 0xFFFF => 0xFF, 0xFFFA => 0x43, 0xFFFB => 0xFE, 0xFFFC => 0xE2, 0xFFFD => 0xFC,
        0xFE43 => 0x40, // NMI: RTI
        _ => null,
    };

    static readonly byte[] IrqEntry = [0x48, 0x8A, 0x48, 0x98, 0x48, 0x6C, 0x14, 0x03, 0xEA]; // PHA TXA PHA TYA PHA JMP (0314h)
    static readonly byte[] IrqExit = [0xAD, 0x0D, 0xDC, 0x68, 0xA8, 0x68, 0xAA, 0x68, 0x40, 0xEA]; // LDA DC0Dh; PLA TAY PLA TAX PLA RTI

    int SidAt(int a)
    {
        for (int i = _sidAddr.Length - 1; i > 0; i--) if (a >= _sidAddr[i] && a < _sidAddr[i] + 0x20) return i;
        return a is >= 0xD400 and < 0xD800 ? 0 : -1;
    }

    byte ReadIo(int a)
    {
        int s = SidAt(a);
        if (s >= 0) return _sids[s].Read(a & 0x1F);
        if (a < 0xD400)
        {
            int r = a & 0x3F;
            return r switch
            {
                0x11 => (byte)((_vic[0x11] & 0x7F) | (_raster > 0xFF ? 0x80 : 0)),
                0x12 => (byte)_raster,
                0x19 => (byte)(_vicIrqLatch | ((_vicIrqLatch & _vicIrqEnable) != 0 ? 0x80 : 0) | 0x70),
                0x1A => (byte)(_vicIrqEnable | 0xF0),
                _ => _vic[r],
            };
        }
        if (a is >= 0xDC00 and < 0xDD00)
        {
            switch (a & 0x0F)
            {
                case 0x04: return (byte)Math.Max(0, _ciaCounter);
                case 0x05: return (byte)(Math.Max(0, _ciaCounter) >> 8);
                case 0x0D:
                {
                    byte v = (byte)(_ciaIcr | ((_ciaIcr & _ciaMask) != 0 ? 0x80 : 0));
                    _ciaIcr = 0;
                    return v;
                }
                case 0x0E: return _ciaCtrl;
                default: return 0xFF;
            }
        }
        return 0xFF;
    }

    void WriteIo(int a, byte v)
    {
        int s = SidAt(a);
        if (s >= 0) { _sids[s].Write(a & 0x1F, v); return; }
        if (a < 0xD400)
        {
            int r = a & 0x3F;
            _vic[r] = v;
            if (r == 0x11) _rasterCompare = (_rasterCompare & 0xFF) | (v & 0x80) << 1;
            else if (r == 0x12) _rasterCompare = (_rasterCompare & 0x100) | v;
            else if (r == 0x19) _vicIrqLatch &= (byte)~v;
            else if (r == 0x1A) _vicIrqEnable = (byte)(v & 0x0F);
            return;
        }
        if (a is >= 0xDC00 and < 0xDD00)
        {
            switch (a & 0x0F)
            {
                case 0x04: _ciaLatch = (_ciaLatch & 0xFF00) | v; break;
                case 0x05: _ciaLatch = (_ciaLatch & 0x00FF) | v << 8; if ((_ciaCtrl & 1) == 0) _ciaCounter = _ciaLatch; break;
                case 0x0D: if ((v & 0x80) != 0) _ciaMask |= (byte)(v & 0x1F); else _ciaMask &= (byte)~(v & 0x1F); break;
                case 0x0E:
                    if ((v & 0x10) != 0) _ciaCounter = _ciaLatch; // force load
                    _ciaCtrl = (byte)(v & 0xEF);
                    break;
            }
        }
    }
}
