using System.IO.Compression;
using AtariCore;
using GbCore;
using MdCore;
using MsxCore;
using NesCore;
using NesCore.Music;
using NesCore.Systems;
using PceCore;
using SmsCore;

namespace MusicCore;

/// <summary>
/// VGM / VGZ logs (the VGM specification 1.71 as published with the format): a header naming each chip by its clock, then a stream
/// of register writes and waits in 44 100 Hz samples, a loop point, PCM data blocks, and a GD3 tag (UTF-16 strings: track, game,
/// system and author in English and Japanese, date, ripper, notes). A VGZ file is the same gzipped.
///
/// The chips are the other cores' own: SN76489 (the Sega variant: <see cref="SmsPsg"/>, with the Game Gear's stereo), YM2612
/// (<see cref="Ym2612"/>, with its DAC fed by the 8xh commands and the DAC streams 90h-95h from data blocks of type 0), YM2413
/// (<see cref="Ym2413"/>), AY-3-8910 (<see cref="Ay8910"/>), HuC6280 (<see cref="Psg"/>), the NES APU (the NES core's, without the
/// DMC's sample fetches or the FDS sound), the Game Boy's (the Game Boy core's), POKEY (<see cref="Pokey"/>) and the K051649 SCC
/// (<see cref="Scc"/>). Chips the log names that BeamRacer does not have (YM2151, the OPL family, SegaPCM, RF5C68, the Virtual Boy's
/// VSU through VGM, ...) are listed in the tags as not played, and their writes are skipped; second chips of a kind (the dual-chip
/// bit) too. Each chip runs at its own clock and is averaged into each 44.1 kHz sample.
/// </summary>
public sealed class VgmEngine : MusicEngine
{
    const int VgmRate = 44100;
    readonly byte[] _d;
    readonly int _start, _end, _loop;
    readonly long _total, _loopSamples;
    readonly float _volume = 1f;
    readonly uint _snClock, _opllClock, _opn2Clock, _ayClock, _gbClock, _nesClock, _sccClock, _hucClock, _pokeyClock;
    readonly bool _ggStereo;
    // chips (null when the log does not use them)
    SmsPsg? _sn; Ym2612? _opn2; Ym2413? _opll; Ay8910? _ay; Psg? _huc; Nes? _nes; GameBoy? _gb; Pokey? _pokey; Scc? _scc;
    double _snAcc, _opn2Acc, _opllAcc, _ayAcc, _hucAcc, _nesAcc, _gbAcc, _pokeyAcc, _sccAcc;
    float _opllOut, _opn2L, _opn2R, _nesOut, _gbL, _gbR, _sccOut;
    int _gbDiv;
    readonly float[] _tmp = new float[64];
    // playback
    int _pos;
    long _wait;
    bool _ended;
    int _loopsDone;
    // PCM: data blocks of type 0 (YM2612), concatenated; the 8xh commands' and the streams' read position
    readonly List<byte> _pcm = [];
    readonly List<(int Start, int Length)> _blocks = [];
    int _pcmPos;
    // DAC streams (YM2612 register 2Ah only)
    readonly Stream?[] _streams = new Stream?[256];
    double _dcL, _dcR, _hpL, _hpR;

    /// <summary>The highest frequency a DAC stream (92h) is played at. Above it the value is held here: no log means more than a
    /// few steps a sample, and a 32-bit value (4 GHz) only made the work per sample large.</summary>
    const uint MaxStreamHz = 1_000_000;

    sealed class Stream
    {
        public int Chip, Port, Reg;
        public int StepSize = 1, StepBase;
        public uint Frequency;
        public int Pos, Left;
        public bool Loop, Running;
        public double Acc;

        /// <summary>A stream as the 90h command makes it: the chip, port and register, nothing running.</summary>
        public void Reset(int chip, int port, int reg)
        {
            Chip = chip; Port = port; Reg = reg;
            StepSize = 1; StepBase = 0; Frequency = 0; Pos = 0; Left = 0; Loop = false; Running = false; Acc = 0;
        }
    }

    public VgmEngine(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var d = file.Length >= 2 && file[0] == 0x1F && file[1] == 0x8B ? Gunzip(file) : file;
        if (d.Length < 0x40 || !d.AsSpan(0, 4).SequenceEqual("Vgm "u8)) throw new InvalidDataException("Not a VGM file.");
        _d = d;
        uint version = U32(0x08);
        long eof = 4L + U32(0x04);
        _end = (int)Math.Clamp(eof, 0x40, d.Length);
        long start = version >= 0x150 && U32(0x34) != 0 ? 0x34L + U32(0x34) : 0x40;
        if (start < 0x40 || start >= _end) throw new InvalidDataException("The VGM data offset points outside the file.");
        _start = (int)start;
        uint Clock(int at) => at + 4 <= _start ? U32(at) : 0;
        // a chip's clock in the header, refused above the most its chip is built to run at (MaxClocks): a log that asks for more
        // would cost the emulation a loop of steps per sample, not a different pitch
        uint Chip(int at, string name, uint max)
        {
            uint hz = Clock(at) & 0x3FFFFFFF;
            if (hz > max) throw new InvalidDataException($"The VGM's {name} clock is {hz:N0} Hz; the chip runs at up to {max:N0} Hz.");
            return hz;
        }
        _snClock = Chip(0x0C, "SN76489", MaxClocks.Sn);
        _opllClock = Chip(0x10, "YM2413", MaxClocks.Opll);
        _opn2Clock = version >= 0x110 ? Chip(0x2C, "YM2612", MaxClocks.Opn2) : 0; // before 1.10 the YM2413's clock stood for the FM chips: those logs are played as Sega 8-bit ones
        _ayClock = Chip(0x74, "AY-3-8910", MaxClocks.Ay);
        _gbClock = Chip(0x80, "Game Boy APU", MaxClocks.Gb);
        _nesClock = Chip(0x84, "NES APU", MaxClocks.Nes);
        _sccClock = Chip(0x9C, "K051649", MaxClocks.Scc);
        _hucClock = Chip(0xA4, "HuC6280", MaxClocks.Huc);
        _pokeyClock = Chip(0xB0, "POKEY", MaxClocks.Pokey);
        _ggStereo = (Clock(0x28) >> 24 & 0x04) == 0; // SN76489 flags bit 2 clear: Game Gear stereo used
        _total = U32(0x18);
        long loopOff = U32(0x1C);
        _loop = loopOff != 0 && 0x1C + loopOff >= _start && 0x1C + loopOff < _end ? (int)(0x1C + loopOff) : -1;
        _loopSamples = _loop >= 0 ? U32(0x20) : 0;
        if (_start > 0x7C)
        {
            int vm = (sbyte)d[0x7C];
            if (vm == -63) vm = -64;
            if (vm is >= -64 and <= 192) _volume = (float)Math.Pow(2, vm / 32.0);
        }
        Tags.Format = "VGM";
        Tags.System = MusicFormats.SystemOfContent("x.vgm", d.AsSpan(0, Math.Min(d.Length, _start))) ?? ConsoleSystem.MegaDrive;
        ReadGd3(U32(0x14));
        var chips = new List<string>();
        if (_opn2Clock != 0) chips.Add("YM2612");
        if (_snClock != 0) chips.Add("SN76489");
        if (_opllClock != 0) chips.Add("YM2413");
        if (_ayClock != 0) chips.Add("AY-3-8910");
        if (_gbClock != 0) chips.Add("Game Boy APU");
        if (_nesClock != 0) chips.Add("NES APU");
        if (_sccClock != 0) chips.Add("K051649");
        if (_hucClock != 0) chips.Add("HuC6280");
        if (_pokeyClock != 0) chips.Add("POKEY");
        var skipped = new List<string>();
        foreach (var (at, name) in Unsupported) if (Clock(at) != 0) skipped.Add(name);
        Tags.Chips = string.Join(" + ", chips) + (skipped.Count > 0 ? " (not played: " + string.Join(", ", skipped) + ")" : "");
    }

    /// <summary>The most clock each chip is refused above: about twice the highest clock the chip is sold for (the NTSC / PAL
    /// rates from the chips' public data sheets as commonly quoted, rounded; not re-checked against the sheets for this change).
    /// The chips run one step per clock per sample, so a log's header sets the work per sample.</summary>
    static class MaxClocks
    {
        public const uint Sn = 8_000_000;      // SN76489 / Sega PSG: 3.58 MHz NTSC, 4 MHz Game Gear
        public const uint Opn2 = 16_000_000;   // YM2612: 7.67 MHz NTSC, 7.6 MHz PAL
        public const uint Opll = 8_000_000;    // YM2413: 3.58 MHz
        public const uint Ay = 4_000_000;      // AY-3-8910: 1.79 to 2 MHz
        public const uint Gb = 8_388_608;      // Game Boy: 4.19 MHz
        public const uint Nes = 4_000_000;     // 2A03 APU: 1.79 MHz NTSC, 1.66 MHz PAL
        public const uint Scc = 8_000_000;     // K051649: 1.79 MHz (half the MSX clock as the logs give it), 3.58 MHz at the most
        public const uint Huc = 14_318_180;    // HuC6280: 7.16 MHz
        public const uint Pokey = 4_000_000;   // POKEY: 1.79 MHz NTSC, 1.77 MHz PAL
    }

    static readonly (int At, string Name)[] Unsupported =
    [
        (0x30, "YM2151"), (0x38, "SegaPCM"), (0x40, "RF5C68"), (0x44, "YM2203"), (0x48, "YM2608"), (0x4C, "YM2610"), (0x50, "YM3812"),
        (0x54, "YM3526"), (0x58, "Y8950"), (0x5C, "YMF262"), (0x60, "YMF278B"), (0x64, "YMF271"), (0x68, "YMZ280B"), (0x6C, "RF5C164"),
        (0x70, "PWM"), (0x88, "MultiPCM"), (0x8C, "uPD7759"), (0x90, "OKIM6258"), (0x98, "OKIM6295"), (0xA0, "K054539"), (0xA8, "C140"),
        (0xAC, "K053260"), (0xB4, "QSound"), (0xB8, "SCSP"), (0xC0, "WonderSwan"), (0xC4, "VSU"), (0xC8, "SAA1099"), (0xCC, "ES5503"),
        (0xD0, "ES5506"), (0xD8, "X1-010"), (0xDC, "C352"), (0xE0, "GA20"),
    ];

    uint U32(int at) => at >= 0 && at + 4 <= _d.Length ? BitConverter.ToUInt32(_d, at) : 0;

    static byte[] Gunzip(byte[] gz)
    {
        using var z = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress);
        using var o = new MemoryStream();
        var buf = new byte[65536];
        int n;
        try
        {
            while ((n = z.Read(buf, 0, buf.Length)) > 0)
            {
                if (o.Length + n > MusicLimits.MaxInflatedBytes) throw new InvalidDataException($"The VGZ file inflates past {MusicLimits.MaxInflatedBytes >> 20} MB.");
                o.Write(buf, 0, n);
            }
        }
        catch (InvalidDataException) { throw; }
        catch (IOException e) { throw new InvalidDataException("The VGZ file is damaged: " + e.Message, e); }
        return o.ToArray();
    }

    void ReadGd3(uint rel)
    {
        if (rel == 0) return;
        long at = 0x14L + rel;
        if (at + 12 > _d.Length || !_d.AsSpan((int)at, 4).SequenceEqual("Gd3 "u8)) return;
        long len = U32((int)at + 8);
        int p = (int)at + 12, end = (int)Math.Min(_d.Length, p + len);
        var s = new string[11];
        for (int i = 0; i < 11; i++)
        {
            var sb = new System.Text.StringBuilder();
            while (p + 1 < end)
            {
                char c = (char)(_d[p] | _d[p + 1] << 8);
                p += 2;
                if (c == 0) break;
                if (sb.Length < MusicLimits.MaxTextChars) sb.Append(c);
            }
            s[i] = sb.ToString().Trim();
        }
        static string Pick(string en, string jp) => en.Length > 0 ? en : jp;
        Tags.Title = Pick(s[0], s[1]);
        Tags.Game = Pick(s[2], s[3]);
        Tags.Artist = Pick(s[6], s[7]);
        Tags.Copyright = s[8];
        Tags.Ripper = s[9];
        Tags.Comment = s[10];
    }

    public override int TrackCount => 1;

    /// <summary>The log's length, plus one more loop when it loops (as VGM players usually play two loops), and a fade when it
    /// loops (a log that ends stops there).</summary>
    public override MusicTrackInfo Track(int track)
    {
        long samples = _total + _loopSamples;
        int ms = (int)Math.Min(samples * 1000 / VgmRate, MusicLimits.MaxTrackMs);
        return new(Tags.Title, ms > 0 ? ms : -1, _loop >= 0 ? 4000 : 0);
    }

    protected override void StartTrack(int track)
    {
        InputRate = VgmRate;
        _sn = _snClock != 0 ? new SmsPsg() : null;
        _opn2 = _opn2Clock != 0 ? new Ym2612 { Ladder = false } : null;
        _opll = _opllClock != 0 ? new Ym2413() : null;
        _ay = _ayClock != 0 ? new Ay8910() : null;
        _huc = _hucClock != 0 ? new Psg() : null;
        _pokey = null;
        if (_pokeyClock != 0) { _pokey = new Pokey(); _pokey.PowerOn(); _pokey.Skctl = 3; }
        _scc = _sccClock != 0 ? new Scc() : null;
        _nes = null;
        if (_nesClock != 0)
        {
            _nes = new Nes();
            var cart = Cartridge.FromNsf(_nes, NsfStub());
            _nes.LoadCartridge(cart);
            _nes.Apu.SampleRate = VgmRate;
        }
        _gb = null;
        if (_gbClock != 0) { _gb = new GameBoy(); _gb.Apu.Reset(); _gb.Apu.SampleRate = VgmRate; }
        _snAcc = _opn2Acc = _opllAcc = _ayAcc = _hucAcc = _nesAcc = _gbAcc = _pokeyAcc = _sccAcc = 0;
        _opllOut = _opn2L = _opn2R = _nesOut = _gbL = _gbR = _sccOut = 0;
        _gbDiv = 0;
        _pos = _start; _wait = 0; _ended = false; _loopsDone = 0;
        _pcm.Clear(); _blocks.Clear(); _pcmPos = 0;
        Array.Clear(_streams);
        _dcL = _dcR = _hpL = _hpR = 0;
    }

    /// <summary>A one-song NSF whose routines return at once: the NES core with nothing running, for its APU.</summary>
    static byte[] NsfStub()
    {
        var prg = new byte[0x1000];
        prg[0] = 0x60;
        return NesCore.Nsf.NsfFile.BuildNsf(prg, 0x8000, 0x8000, 0x8000, 1, 1);
    }

    protected override void Generate()
    {
        int budget = 4096; // commands per slice: a log of nothing but writes still yields
        while (_wait == 0 && !_ended && budget-- > 0) Command();
        if (_ended && _wait == 0) { for (int i = 0; i < 256; i++) Sample(); return; }
        long n = Math.Min(_wait, 1024);
        for (long i = 0; i < n; i++) Sample();
        _wait -= n;
    }

    // ------------------------------------------------------------------ commands

    bool Has(int n) => _pos + n <= _end;
    byte B(int i) => _d[_pos + i];

    void Command()
    {
        if (!Has(1)) { End(); return; }
        byte op = B(0);
        switch (op)
        {
            case 0x4F: if (!Has(2)) { End(); return; } if (_sn != null && _ggStereo) _sn.Stereo = B(1); _pos += 2; return;
            case 0x50: if (!Has(2)) { End(); return; } _sn?.Write(B(1)); _pos += 2; return;
            case 0x51: if (!Has(3)) { End(); return; } if (_opll != null) { _opll.WriteAddress(B(1)); _opll.WriteData(B(2)); } _pos += 3; return;
            case 0x52: case 0x53:
                if (!Has(3)) { End(); return; }
                if (_opn2 != null) { _opn2.WriteAddress(op - 0x52, B(1)); _opn2.WriteData(op - 0x52, B(2)); }
                _pos += 3; return;
            case 0x61: if (!Has(3)) { End(); return; } _wait = B(1) | B(2) << 8; _pos += 3; return;
            case 0x62: _wait = 735; _pos++; return;
            case 0x63: _wait = 882; _pos++; return;
            case 0x66: _pos++; End(); return;
            case 0x67: DataBlock(); return;
            case 0x68: _pos += 12; if (_pos > _end) End(); return;
            case 0xA0:
                if (!Has(3)) { End(); return; }
                if (_ay != null && (B(1) & 0x80) == 0) { _ay.WriteAddress((byte)(B(1) & 0x0F)); _ay.WriteData(B(2)); }
                _pos += 3; return;
            case 0xB3: if (!Has(3)) { End(); return; } GbWrite(B(1), B(2)); _pos += 3; return;
            case 0xB4: if (!Has(3)) { End(); return; } NesWrite(B(1), B(2)); _pos += 3; return;
            case 0xB9: if (!Has(3)) { End(); return; } if (_huc != null && (B(1) & 0x80) == 0) _huc.Write(B(1) & 0x0F, B(2)); _pos += 3; return;
            case 0xBB: if (!Has(3)) { End(); return; } if (_pokey != null && (B(1) & 0x80) == 0) _pokey.Write(B(1) & 0x0F, B(2)); _pos += 3; return;
            case 0xD2:
                if (!Has(4)) { End(); return; }
                if (_scc != null && (B(1) & 0x80) == 0)
                {
                    int port = B(1) & 0x7F, a = B(2);
                    int off = port switch { 0 => a & 0x7F, 1 => 0x80 + (a & 0x0F), 2 => 0x8A + Math.Min(a, 4), 3 => 0x8F, _ => -1 };
                    if (off >= 0 && !(port == 1 && a > 9)) _scc.Write(off, B(3));
                }
                _pos += 4; return;
            case 0xE0:
                if (!Has(5)) { End(); return; }
                _pcmPos = (int)Math.Min(BitConverter.ToUInt32(_d, _pos + 1), int.MaxValue);
                _pos += 5; return;
            case >= 0x70 and <= 0x7F: _wait = (op & 0x0F) + 1; _pos++; return;
            case >= 0x80 and <= 0x8F:
                // a seek may set any 32-bit position: the read is checked both ways, and the step stops at the top instead of wrapping
                // to a negative index (E0 FF FF FF 7F then two 80h would read _pcm[int.MinValue])
                if (_opn2 != null && (uint)_pcmPos < (uint)_pcm.Count) { _opn2.WriteAddress(0, 0x2A); _opn2.WriteData(0, _pcm[_pcmPos]); }
                if (_pcmPos < int.MaxValue) _pcmPos++;
                _wait = op & 0x0F; _pos++; return;
            case >= 0x90 and <= 0x95: StreamCommand(op); return;
        }
        // everything else: skipped by its length (second chips, chips not played, reserved codes)
        int len = op switch
        {
            0x30 or 0x31 or 0x3F or (>= 0x32 and <= 0x3E) => 2,
            >= 0x40 and <= 0x4E => 3,
            >= 0x54 and <= 0x5F => 3,
            >= 0xA1 and <= 0xBF => 3,
            >= 0xC0 and <= 0xDF => 4,
            >= 0xE1 and <= 0xFF => 5,
            _ => -1,
        };
        if (len < 0) { End(); return; } // an unknown command: the spec says to stop
        _pos += len;
        if (_pos > _end) End();
    }

    void End()
    {
        if (_loop >= 0 && _loopsDone < 1000)
        {
            _loopsDone++;
            _pos = _loop;
            if (_wait == 0) _wait = 1; // a loop of no time must still advance
            return;
        }
        _ended = true;
    }

    void DataBlock()
    {
        if (!Has(7)) { End(); return; }
        byte type = B(2);
        long size = BitConverter.ToUInt32(_d, _pos + 3) & 0x7FFFFFFF;
        int data = _pos + 7;
        if (data + size > _end) { End(); return; }
        if (type == 0x00 && _pcm.Count + size <= MusicLimits.MaxInflatedBytes && _loopsDone == 0)
        {
            _blocks.Add((_pcm.Count, (int)size));
            foreach (byte b in _d.AsSpan(data, (int)size)) _pcm.Add(b); // no copy of the block: the list keeps its capacity across starts
        }
        _pos = (int)(data + size);
    }

    void StreamCommand(byte op)
    {
        int len = op switch { 0x90 => 5, 0x91 => 5, 0x92 => 6, 0x93 => 11, 0x94 => 2, _ => 5 };
        if (!Has(len)) { End(); return; }
        int id = B(1);
        var s = id == 0xFF ? null : _streams[id];
        switch (op)
        {
            case 0x90: (_streams[id] ??= new Stream()).Reset(B(2) & 0x7F, B(3), B(4)); break; // reused: a log may set up a stream many times
            case 0x91: if (s != null) { s.StepSize = Math.Max((int)B(3), 1); s.StepBase = B(4); } break;
            case 0x92: if (s != null) s.Frequency = Math.Min(BitConverter.ToUInt32(_d, _pos + 2), MaxStreamHz); break;
            case 0x93:
                if (s != null)
                {
                    long off = BitConverter.ToUInt32(_d, _pos + 2);
                    byte mode = B(6);
                    long l = BitConverter.ToUInt32(_d, _pos + 7);
                    if (off != 0xFFFFFFFF) s.Pos = (int)Math.Min(off, int.MaxValue);
                    s.Left = (mode & 3) switch { 1 => (int)Math.Min(l, int.MaxValue), 3 => int.MaxValue, 2 => (int)Math.Min(l * (s.Frequency == 0 ? 1 : s.Frequency) / 1000, int.MaxValue), _ => s.Left };
                    s.Loop = (mode & 0x80) != 0; s.Running = true; s.Acc = 0;
                }
                break;
            case 0x94:
                if (id == 0xFF) { foreach (var x in _streams) if (x != null) x.Running = false; }
                else if (s != null) s.Running = false;
                break;
            case 0x95:
                if (s != null)
                {
                    int block = B(2) | B(3) << 8;
                    if (block < _blocks.Count)
                    {
                        s.Pos = _blocks[block].Start; s.Left = _blocks[block].Length;
                        s.Loop = (B(4) & 1) != 0; s.Running = true; s.Acc = 0;
                    }
                }
                break;
        }
        _pos += len;
    }

    void GbWrite(byte reg, byte v)
    {
        if (_gb == null || (reg & 0x80) != 0 || reg > 0x2F) return;
        _gb.Apu.WriteRegister((ushort)(0xFF10 + reg), v);
    }

    void NesWrite(byte reg, byte v)
    {
        if (_nes == null || (reg & 0x80) != 0) return;
        if (reg is >= 0x10 and <= 0x13) return; // the DMC's sample fetches are not played
        if (reg == 0x15) v &= 0x0F;
        if (reg <= 0x17) _nes.Apu.WriteRegister((ushort)(0x4000 + reg), v);
    }

    // ------------------------------------------------------------------ one 44.1 kHz sample

    void Sample()
    {
        float l = 0, r = 0;
        RunStreams();
        if (_sn != null)
        {
            _snAcc += _snClock / 16.0;
            float sl = 0, sr = 0; int n = 0;
            while (_snAcc >= VgmRate) { _snAcc -= VgmRate; _sn.Tick(); _sn.StereoOut(out float a, out float b); sl += a; sr += b; n++; }
            if (n == 0) { _sn.StereoOut(out sl, out sr); n = 1; }
            float g = _opn2 != null ? 0.125f : 0.35f;
            l += sl / n * g; r += sr / n * g;
        }
        if (_opn2 != null)
        {
            _opn2Acc += _opn2Clock / 144.0;
            while (_opn2Acc >= VgmRate) { _opn2Acc -= VgmRate; _opn2.Clock(); _opn2L = _opn2.Left / 32768f; _opn2R = _opn2.Right / 32768f; }
            l += _opn2L; r += _opn2R;
        }
        if (_opll != null)
        {
            _opllAcc += _opllClock / 72.0;
            while (_opllAcc >= VgmRate) { _opllAcc -= VgmRate; _opllOut = _opll.Clock(); }
            l += _opllOut * 0.8f; r += _opllOut * 0.8f;
        }
        if (_ay != null)
        {
            _ayAcc += _ayClock / 16.0;
            float s = 0; int n = 0;
            while (_ayAcc >= VgmRate) { _ayAcc -= VgmRate; _ay.Tick(); s += _ay.Output(); n++; }
            if (n == 0) { s = _ay.Output(); n = 1; }
            l += s / n * 0.5f; r += s / n * 0.5f;
        }
        if (_huc != null)
        {
            _hucAcc += _hucClock;
            int clocks = (int)(_hucAcc / VgmRate);
            _hucAcc -= (double)clocks * VgmRate;
            if (clocks > 0) { _huc.Run(clocks, out float a, out float b); l += a; r += b; }
        }
        if (_nes != null)
        {
            _nesAcc += _nesClock;
            while (_nesAcc >= VgmRate) { _nesAcc -= VgmRate; _nes.CycleCount++; _nes.Apu.Step(); }
            int n = _nes.Apu.ReadSamples(_tmp);
            if (n > 0) _nesOut = _tmp[n - 1];
            l += _nesOut; r += _nesOut;
        }
        if (_gb != null)
        {
            _gbAcc += _gbClock;
            int dots = (int)(_gbAcc / VgmRate);
            _gbAcc -= (double)dots * VgmRate;
            if (dots > 0)
            {
                _gb.Apu.Step(dots);
                _gbDiv += dots;
                while (_gbDiv >= 8192) { _gbDiv -= 8192; _gb.Apu.DivEvent(); }
            }
            int n = _gb.Apu.ReadSamplesStereo(_tmp);
            if (n > 0) { _gbL = _tmp[n * 2 - 2]; _gbR = _tmp[n * 2 - 1]; }
            l += _gbL; r += _gbR;
        }
        if (_pokey != null)
        {
            _pokeyAcc += _pokeyClock;
            while (_pokeyAcc >= VgmRate) { _pokeyAcc -= VgmRate; _pokey.Tick(); }
            float s = _pokey.TakeSample() / 60f * 0.8f;
            l += s; r += s;
        }
        if (_scc != null)
        {
            _sccAcc += _sccClock / 16.0; // the log's clock is taken as half the MSX CPU clock the chip counts at (1789772 in the logs; unverified)
            while (_sccAcc >= VgmRate) { _sccAcc -= VgmRate; _sccOut = _scc.Tick(); }
            l += _sccOut * 0.8f; r += _sccOut * 0.8f;
        }
        l *= _volume; r *= _volume;
        // DC blocker (about 10 Hz): the AY's and POKEY's outputs are not centred
        double ol = l - _dcL + _hpL * 0.9986; _dcL = l; _hpL = ol;
        double or = r - _dcR + _hpR * 0.9986; _dcR = r; _hpR = or;
        Emit((float)ol, (float)or);
    }

    /// <summary>The DAC streams' steps for one output sample. A stream steps Frequency / 44100 times a sample, but the chip only
    /// sees the sample's last write (the streams run before the chips clock in <see cref="Sample"/>), so the steps are counted and
    /// the last one written once: the work is per stream, not per step (a 4 GHz header made ~97000 steps a sample).</summary>
    void RunStreams()
    {
        foreach (var s in _streams)
        {
            if (s is not { Running: true } || s.Frequency == 0) continue;
            s.Acc += s.Frequency;
            long steps = (long)(s.Acc / VgmRate);
            s.Acc -= (double)steps * VgmRate;
            long writes = s.Left <= 0 ? 0 : s.Left == int.MaxValue ? steps : Math.Min(steps, s.Left);
            if (writes > 0)
            {
                // the last step that reads inside the block (a step past its end writes nothing, as before)
                if (_opn2 != null && s.Chip == 0x02 && s.Pos < _pcm.Count)
                {
                    long k = Math.Min(writes - 1, (_pcm.Count - 1 - s.Pos) / s.StepSize);
                    _opn2.WriteAddress(s.Port & 1, (byte)s.Reg);
                    _opn2.WriteData(s.Port & 1, _pcm[s.Pos + (int)(k * s.StepSize)]);
                }
                s.Pos = (int)Math.Min((long)s.Pos + writes * s.StepSize, int.MaxValue);
                if (s.Left != int.MaxValue) s.Left -= (int)writes;
            }
            if (s.Left <= 0) s.Running = false;
        }
    }
}
