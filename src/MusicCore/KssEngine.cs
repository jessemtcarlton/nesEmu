using MsxCore;
using NesCore.Music;
using NesCore.Systems;
using SmsCore;
using Z80Core;

namespace MusicCore;

/// <summary>
/// KSS rips of MSX, Master System and Game Gear music (Mamiya's KSS specification, as mirrored by OC ReMix): "KSCC" (or "KSSX"),
/// the load address and length of the initial data, INIT and PLAY addresses, the first bank number, the bank count (bit 7: 8 KB
/// banks), the sound-chip flags (bit 1 clear: MSX with the AY-3-8910 and SCC, bit 0 the FM-PAC; bit 1 set: Sega with the SN76489,
/// bit 0 the FM unit, bit 2 the Game Gear's stereo). The initial data is loaded at its address, the banked blocks follow it; 16 KB
/// banks appear at 8000h-BFFFh by port FEh, 8 KB banks at 8000h / A000h by writes to 9000h / B000h; the SCC's registers are at
/// 9800h-988Fh. 0000h-3FFFh is filled with RET with the BIOS's WRTPSG (0093h) and RDPSG (0096h). INIT gets the song in A with the
/// stack at F380h, PLAY is called at 60 Hz. The KSSX extension's header (song range at 18h / 1Ah) is read as described in
/// public notes (unverified). MSX-AUDIO (Y8950) is not played.
/// </summary>
public sealed class KssEngine : MusicEngine, IZ80Bus
{
    const double Clock = 3579545;
    const ushort Sentinel = 0x0000;
    readonly byte[] _ram = new byte[0x10000];
    readonly byte[] _initial;
    readonly byte[][] _banks;
    readonly int _load, _init, _play, _firstBank, _songs, _start;
    readonly bool _eightK, _sega, _fm, _ggStereo;
    readonly Z80 _cpu;
    Ay8910? _ay; Scc? _scc; Ym2413? _opll; SmsPsg? _sn;
    readonly int[] _bankAt = new int[2]; // the bank showing in each 8 KB half of 8000h-BFFFh (16 KB mode: both halves), -1 RAM
    bool _inRoutine;
    long _cycle, _nextPlay;
    int _psgPhase, _fmPhase;
    float _fmOut;
    double _hpL, _dcL, _hpR, _dcR;

    public KssEngine(byte[] d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (d.Length < 0x10) throw new InvalidDataException("Not a KSS file.");
        bool kssx = d.AsSpan(0, 4).SequenceEqual("KSSX"u8);
        if (!kssx && !d.AsSpan(0, 4).SequenceEqual("KSCC"u8)) throw new InvalidDataException("Not a KSS file.");
        _load = d[4] | d[5] << 8;
        int size = d[6] | d[7] << 8;
        _init = d[8] | d[9] << 8;
        _play = d[10] | d[11] << 8;
        _firstBank = d[12];
        int count = d[13] & 0x7F;
        _eightK = (d[13] & 0x80) != 0;
        int flags = d[15];
        _sega = (flags & 0x02) != 0;
        _fm = (flags & 0x01) != 0;
        _ggStereo = _sega && (flags & 0x04) != 0;
        int header = 0x10;
        _songs = 256; _start = 0;
        if (kssx)
        {
            int extra = d[14];
            if (extra >= 0x10 && d.Length >= 0x20)
            {
                int first = d[0x18] | d[0x19] << 8, last = d[0x1A] | d[0x1B] << 8;
                if (last >= first && first < 256) { _start = first; _songs = Math.Min(last + 1, 256); }
            }
            header = 0x10 + extra;
        }
        if (header > d.Length) throw new InvalidDataException("The KSS header is cut short.");
        size = Math.Min(size, Math.Min(d.Length - header, 0x10000 - _load));
        _initial = d.AsSpan(header, size).ToArray();
        int bankSize = _eightK ? 0x2000 : 0x4000;
        int at = header + size;
        var banks = new List<byte[]>();
        for (int i = 0; i < count && at < d.Length; i++, at += bankSize)
        {
            var b = new byte[bankSize];
            d.AsSpan(at, Math.Min(bankSize, d.Length - at)).CopyTo(b);
            banks.Add(b);
        }
        _banks = [.. banks];
        _cpu = new Z80(this);
        Tags.Format = "KSS";
        Tags.System = _sega ? (_ggStereo ? ConsoleSystem.GameGear : ConsoleSystem.MasterSystem) : ConsoleSystem.Msx;
        Tags.Chips = _sega ? "SN76489" + (_fm ? " + YM2413" : "") : "AY-3-8910 + SCC" + (_fm ? " + YM2413 (FM-PAC)" : "")
            + (!_sega && (flags & 0x08) != 0 ? " (not played: MSX-AUDIO)" : "");
    }

    public override int TrackCount => _songs;
    public override int DefaultTrack => _start;

    protected override void StartTrack(int track)
    {
        InputRate = Clock / 32;
        Array.Clear(_ram);
        _ram.AsSpan(0, 0x4000).Fill(0xC9);
        byte[] wrtpsg = [0xD3, 0xA0, 0xF5, 0x7B, 0xD3, 0xA1, 0xF1, 0xC9]; // OUT (A0h),A; PUSH AF; LD A,E; OUT (A1h),A; POP AF; RET
        byte[] rdpsg = [0xD3, 0xA0, 0xDB, 0xA2, 0xC9];                    // OUT (A0h),A; IN A,(A2h); RET
        wrtpsg.CopyTo(_ram, 0x0001); rdpsg.CopyTo(_ram, 0x0009);
        _ram[0x93] = 0xC3; _ram[0x94] = 0x01; _ram[0x95] = 0x00;
        _ram[0x96] = 0xC3; _ram[0x97] = 0x09; _ram[0x98] = 0x00;
        _initial.CopyTo(_ram, _load);
        _bankAt[0] = _bankAt[1] = -1;
        if (!_eightK && _banks.Length > 0) SelectBank16(_firstBank);
        _ay = _sega ? null : new Ay8910();
        _scc = _sega ? null : new Scc();
        _opll = _fm ? new Ym2413() : null;
        _sn = _sega ? new SmsPsg() : null;
        _cpu.PowerOn();
        _cpu.IM = 1;
        _cpu.SP = 0xF380;
        _cycle = 0; _nextPlay = 0;
        _psgPhase = _fmPhase = 0; _fmOut = 0;
        _hpL = _dcL = _hpR = _dcR = 0;
        Call(_init, (byte)track);
    }

    void SelectBank16(int v)
    {
        int b = v - _firstBank;
        _bankAt[0] = _bankAt[1] = b >= 0 && b < _banks.Length ? b : -1;
    }

    void Call(int addr, byte a)
    {
        _cpu.A = a;
        _cpu.SP -= 2;
        _ram[_cpu.SP] = (byte)Sentinel; _ram[(ushort)(_cpu.SP + 1)] = Sentinel >> 8;
        _cpu.PC = (ushort)addr;
        _cpu.Halted = false;
        _inRoutine = true;
    }

    protected override void Generate()
    {
        long end = _cycle + (long)(Clock / 60);
        while (_cycle < end)
        {
            if (_inRoutine && _cpu.PC == Sentinel && _cpu.SP >= 0xF380) _inRoutine = false;
            if (!_inRoutine && _cycle >= _nextPlay)
            {
                _cpu.SP = 0xF380;
                Call(_play, 0);
                _nextPlay += (long)(Clock / 60);
            }
            int c = _inRoutine && !_cpu.Halted ? _cpu.Step() : 32;
            if (_inRoutine && _cpu.Halted) _inRoutine = false; // HALT with no interrupt: the routine is done
            Run(Math.Max(c, 1));
        }
    }

    void Run(int cycles)
    {
        _cycle += cycles;
        for (int i = 0; i < cycles; i++)
        {
            if (_opll != null && ++_fmPhase >= 72) { _fmPhase = 0; _fmOut = _opll.Clock(); }
            if (++_psgPhase < 32) continue;
            _psgPhase = 0;
            float l, r;
            if (_sn != null)
            {
                _sn.Tick();
                _sn.StereoOut(out float a, out float b);
                _sn.Tick();
                _sn.StereoOut(out float c2, out float d2);
                l = (a + c2) * 0.5f * 0.35f; r = (b + d2) * 0.5f * 0.35f;
                if (!_ggStereo) { float m = (l + r) * 0.5f; l = r = m; }
            }
            else
            {
                _ay!.Tick();
                float s = _ay.Output() * 0.5f + _scc!.Tick() * 0.6f;
                l = r = s;
            }
            if (_opll != null) { l += _fmOut * 0.8f; r += _fmOut * 0.8f; }
            double ol = l - _dcL + _hpL * 0.9987; _dcL = l; _hpL = ol;
            double or = r - _dcR + _hpR * 0.9987; _dcR = r; _hpR = or;
            Emit((float)ol, (float)or);
        }
    }

    // ------------------------------------------------------------------ the bus

    public byte Read(ushort a)
    {
        if (a is >= 0x8000 and < 0xC000)
        {
            int half = (a - 0x8000) >> 13, bank = _bankAt[half];
            if (bank >= 0) return _eightK ? _banks[bank][a & 0x1FFF] : _banks[bank][a & 0x3FFF];
        }
        return _ram[a];
    }

    public void Write(ushort a, byte v)
    {
        if (a is >= 0x8000 and < 0xC000)
        {
            if (_scc != null && a is >= 0x9800 and <= 0x988F) { _scc.Write(a - 0x9800, v); return; }
            if (_eightK && (a == 0x9000 || a == 0xB000))
            {
                int b = v - _firstBank;
                _bankAt[a == 0x9000 ? 0 : 1] = b >= 0 && b < _banks.Length ? b : -1;
                return;
            }
            if (_bankAt[(a - 0x8000) >> 13] >= 0) return; // banked ROM
        }
        _ram[a] = v;
    }

    public byte In(ushort port) => (port & 0xFF) switch
    {
        0xA2 when _ay != null => _ay.ReadData(),
        _ => 0xFF,
    };

    public void Out(ushort port, byte v)
    {
        switch (port & 0xFF)
        {
            case 0xA0: _ay?.WriteAddress(v); break;
            case 0xA1: _ay?.WriteData(v); break;
            case 0x7C: if (!_sega) _opll?.WriteAddress(v); break;
            case 0x7D: if (!_sega) _opll?.WriteData(v); break;
            case 0xF0: if (_sega) _opll?.WriteAddress(v); break;
            case 0xF1: if (_sega) _opll?.WriteData(v); break;
            case 0x7E: case 0x7F: _sn?.Write(v); break;
            case 0x06: if (_sn != null && _ggStereo) _sn.Stereo = v; break;
            case 0xFE: if (!_eightK && _banks.Length > 0) SelectBank16(v); break;
        }
    }

    public byte InterruptData() => 0xFF;
}
