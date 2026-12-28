using NesCore.Music;
using NesCore.Systems;
using PceCore;

namespace MusicCore;

/// <summary>
/// HES rips of PC Engine music (the "HESM" format as its published description gives it): "HESM", version (0), the starting song
/// (0-based), the INIT address, the eight MPR values to set before INIT, then "DATA" blocks: size, physical load address, 4 reserved
/// bytes, the bytes. INIT gets the song in A and sets up the interrupts that play the music (the VDC's vertical blank on IRQ1, the
/// timer); there is no PLAY address and there are no titles or lengths.
///
/// This engine is a small PC Engine of its own on the PC Engine core's HuC6280 and PSG: the physical address space (ROM pages
/// 00h-7Fh read-only once loaded, everything else RAM), the I/O page FFh with the timer (0C00h-0C01h), the interrupt
/// controller (1402h-1403h) and enough of the VDC for its vertical-blank interrupt (register 5 bit 3, the status read
/// acknowledging it). No picture, no CD hardware (ADPCM, CD-DA): rips of CD games that use them play without those parts.
/// </summary>
public sealed class HesEngine : MusicEngine, IHuC6280Bus
{
    const int Master = 21477270;               // master clocks a second
    const int FrameMaster = 262 * 1365;        // one video frame
    const int TimerMaster = 1024 * 3;          // one timer count (1024 high-speed CPU cycles)
    const int PsgPerSample = 81;               // PSG clocks (master / 6) per input sample: 44.19 kHz
    const ushort Sentinel = 0x1FFE;            // the return address of INIT: the driver idles when PC reaches it
    readonly byte[] _image = new byte[0x200000];
    readonly bool[] _loaded = new bool[0x100]; // pages that hold rip data (kept read-only from 00h-7Fh)
    readonly byte[] _initial;
    readonly byte[] _mpr = new byte[8];
    readonly int _init, _first;
    readonly HuC6280 _cpu = new();
    readonly Psg _psg = new();
    int _timerReload, _timerCount, _timerAcc;
    bool _timerOn;
    int _vdcSelect, _vdcCr;
    bool _vblankIrq;
    long _frameAcc;
    int _psgAcc, _psgClocks;

    public HesEngine(byte[] d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (d.Length < 0x20 || !d.AsSpan(0, 4).SequenceEqual("HESM"u8)) throw new InvalidDataException("Not an HES file.");
        _first = d[5];
        _init = d[6] | d[7] << 8;
        d.AsSpan(8, 8).CopyTo(_mpr);
        int at = 0x10, blocks = 0;
        while (at + 16 <= d.Length && d.AsSpan(at, 4).SequenceEqual("DATA"u8) && blocks++ < 256)
        {
            long size = BitConverter.ToUInt32(d, at + 4), load = BitConverter.ToUInt32(d, at + 8);
            at += 16;
            size = Math.Min(size, d.Length - at);
            if (load >= _image.Length) throw new InvalidDataException("An HES data block loads past the PC Engine's address space.");
            size = Math.Min(size, _image.Length - load);
            d.AsSpan(at, (int)size).CopyTo(_image.AsSpan((int)load));
            for (long p = load >> 13; p <= (load + Math.Max(size, 1) - 1) >> 13; p++) _loaded[p] = true;
            at += (int)size;
        }
        if (blocks == 0) throw new InvalidDataException("The HES file has no DATA block.");
        _initial = (byte[])_image.Clone();
        Tags.Format = "HES";
        Tags.System = ConsoleSystem.PcEngine;
        Tags.Chips = "HuC6280";
        _cpu.Attach(this);
    }

    /// <summary>The format has no song count: every song number can be asked for.</summary>
    public override int TrackCount => 256;
    public override int DefaultTrack => _first;

    protected override void StartTrack(int track)
    {
        InputRate = Master / 6.0 / PsgPerSample;
        _initial.CopyTo(_image, 0);
        _psg.Reset();
        _timerReload = _timerCount = _timerAcc = 0; _timerOn = false;
        _vdcSelect = _vdcCr = 0; _vblankIrq = false;
        _frameAcc = 0; _psgAcc = _psgClocks = 0;
        _mpr.CopyTo(_cpu.Mpr, 0);
        _cpu.HighSpeed = true;
        _cpu.IrqDisable = 0; _cpu.IrqLines = 0;
        _cpu.S = 0xFF;
        _cpu.P = HuC6280.FlagI;
        _cpu.A = (byte)track; _cpu.X = 0; _cpu.Y = 0;
        ushort ret = Sentinel - 1;
        Write(_cpu.Physical(0x2100 | _cpu.S), (byte)(ret >> 8)); _cpu.S--;
        Write(_cpu.Physical(0x2100 | _cpu.S), (byte)ret); _cpu.S--;
        _cpu.PC = (ushort)_init;
        _initDone = false;
    }

    bool _initDone;

    protected override void Generate()
    {
        long end = _frameAcc + FrameMaster;
        while (_frameAcc < end)
        {
            int cpu;
            bool idle = _cpu.PC == Sentinel;
            if (idle && !_initDone) { _initDone = true; _cpu.P &= unchecked((byte)~HuC6280.FlagI); } // INIT returned: interrupts on (unverified: players enable them)
            if (!idle || ((_cpu.P & HuC6280.FlagI) == 0 && (_cpu.IrqLines & ~_cpu.IrqDisable & 7) != 0)) cpu = _cpu.Step();
            else cpu = 32;
            Advance(cpu * (_cpu.HighSpeed ? 3 : 12));
        }
    }

    void Advance(int master)
    {
        _frameAcc += master;
        // the timer
        if (_timerOn)
        {
            _timerAcc += master;
            while (_timerAcc >= TimerMaster)
            {
                _timerAcc -= TimerMaster;
                if (--_timerCount < 0) { _timerCount = _timerReload; _cpu.IrqLines |= HuC6280.IrqTimer; }
            }
        }
        // the vertical blank (once a frame, at its end)
        if (_frameAcc % FrameMaster < master && (_vdcCr & 0x08) != 0) { _vblankIrq = true; }
        if (_vblankIrq) _cpu.IrqLines |= HuC6280.Irq1; else _cpu.IrqLines &= unchecked((byte)~HuC6280.Irq1);
        // the PSG, a sample at a time
        _psgAcc += master;
        _psgClocks += _psgAcc / 6; _psgAcc %= 6;
        while (_psgClocks >= PsgPerSample)
        {
            _psgClocks -= PsgPerSample;
            _psg.Run(PsgPerSample, out float l, out float r);
            Emit(l, r);
        }
    }

    // ------------------------------------------------------------------ the bus

    public byte Read(int a)
    {
        a &= 0x1FFFFF;
        if (a < 0x1FE000) return _image[a];
        int off = a & 0x1FFF;
        if (off < 0x0400)
        {
            if ((off & 3) == 0) { byte s = (byte)(_vblankIrq ? 0x20 : 0); _vblankIrq = false; _cpu.IrqLines &= unchecked((byte)~HuC6280.Irq1); return s; }
            return 0;
        }
        if (off is >= 0x0C00 and < 0x1000) return (byte)(_timerCount & 0x7F);
        if (off is >= 0x1000 and < 0x1400) return 0xFF;
        if (off is >= 0x1400 and < 0x1800)
            return (off & 3) switch { 2 => (byte)(_cpu.IrqDisable & 7), 3 => (byte)(_cpu.IrqLines & 7), _ => 0 };
        return 0xFF;
    }

    public void Write(int a, byte v)
    {
        a &= 0x1FFFFF;
        if (a < 0x1FE000)
        {
            if (a < 0x100000 && _loaded[a >> 13]) return; // the rip's ROM
            _image[a] = v;
            return;
        }
        int off = a & 0x1FFF;
        if (off < 0x0400) { StoreVdc(off & 3, v); return; }
        if (off is >= 0x0800 and < 0x0C00) { _psg.Write(off & 0x0F, v); return; }
        if (off is >= 0x0C00 and < 0x1000)
        {
            if ((off & 1) == 0) _timerReload = v & 0x7F;
            else
            {
                bool on = (v & 1) != 0;
                if (on && !_timerOn) { _timerCount = _timerReload; _timerAcc = 0; }
                _timerOn = on;
            }
            return;
        }
        if (off is >= 0x1400 and < 0x1800)
        {
            if ((off & 3) == 2) _cpu.IrqDisable = (byte)(v & 7);
            else if ((off & 3) == 3) _cpu.IrqLines &= unchecked((byte)~HuC6280.IrqTimer);
        }
    }

    public void StoreVdc(int port, byte value)
    {
        if (port == 0) _vdcSelect = value & 0x1F;
        else if (port == 2 && _vdcSelect == 5) _vdcCr = (_vdcCr & 0xFF00) | value;
        else if (port == 3 && _vdcSelect == 5) _vdcCr = (_vdcCr & 0x00FF) | value << 8;
    }
}
