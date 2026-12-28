using System.Globalization;
using System.Text;
using AtariCore;
using Mos6502Core;
using NesCore.Music;
using NesCore.Systems;

namespace MusicCore;

/// <summary>
/// SAP rips of Atari 8-bit music (the SAP format as published by its authors with the ASAP player's documentation): "SAP", then
/// text tags, one a line (AUTHOR, NAME, DATE in quotes; SONGS, DEFSONG (0-based), STEREO, NTSC, TYPE, FASTPLAY (scan lines
/// between PLAYER calls), INIT, MUSIC, PLAYER (hex addresses), TIME m:ss.xxx [LOOP] once per song), then an Atari DOS binary
/// (FFh FFh, then blocks of start, end, bytes).
///
/// Types played: B (INIT with the song in A, then PLAYER every FASTPLAY lines) and C (the CMC player: PLAYER+3 with A = 70h and
/// the MUSIC address in X / Y, PLAYER+3 with A = 0 and the song in X, then PLAYER+6 every FASTPLAY lines). Types D, S and R (players
/// that run in the main program or replay register dumps) are refused with a message. The machine is the 6502, 64 KB of RAM and
/// one or two POKEYs (D200h, and D210h for STEREO); a scan line is 114 CPU cycles.
/// </summary>
public sealed class SapEngine : MusicEngine, IMos6502Bus
{
    const int LineCycles = 114;
    const ushort Sentinel = 0x0000;
    readonly byte[] _ram = new byte[0x10000];
    readonly byte[] _image = new byte[0x10000];
    readonly char _type;
    readonly int _init = -1, _music = -1, _player = -1, _songs = 1, _def, _fastplay;
    readonly bool _stereo, _ntsc;
    readonly List<(int LengthMs, bool Loop)> _times = [];
    readonly Mos6502 _cpu;
    readonly Pokey[] _pokey;
    bool _inRoutine;
    long _cycle, _nextPlay;
    readonly double _clock;
    double _dcL, _dcR, _hpL, _hpR;

    public SapEngine(byte[] d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (d.Length < 5 || !d.AsSpan(0, 3).SequenceEqual("SAP"u8)) throw new InvalidDataException("Not a SAP file.");
        // the text part ends at the binary's FFh FFh
        int bin = d.AsSpan().IndexOf((byte)0xFF);
        if (bin < 0 || bin + 1 >= d.Length || d[bin + 1] != 0xFF) throw new InvalidDataException("The SAP file has no Atari binary part.");
        if (bin > 64 * 1024) throw new InvalidDataException("The SAP header is too long.");
        string text = Encoding.Latin1.GetString(d, 0, bin);
        int lines = 0;
        foreach (var raw in text.Split('\n'))
        {
            if (++lines > 2048) throw new InvalidDataException("The SAP header has too many lines.");
            string line = raw.TrimEnd('\r').Trim();
            int sp = line.IndexOf(' ', StringComparison.Ordinal);
            string key = (sp < 0 ? line : line[..sp]).ToUpperInvariant(), val = sp < 0 ? "" : line[(sp + 1)..].Trim();
            switch (key)
            {
                case "AUTHOR": Tags.Artist = Quoted(val); break;
                case "NAME": Tags.Title = Quoted(val); Tags.Game = Tags.Title; break;
                case "DATE": Tags.Copyright = Quoted(val); break;
                case "SONGS": if (int.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) _songs = Math.Clamp(n, 1, MusicLimits.MaxTracks); break;
                case "DEFSONG": if (int.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out int ds)) _def = Math.Max(ds, 0); break;
                case "STEREO": _stereo = true; break;
                case "NTSC": _ntsc = true; break;
                case "TYPE": _type = val.Length > 0 ? char.ToUpperInvariant(val[0]) : '?'; break;
                case "FASTPLAY": if (int.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out int fp)) _fastplay = Math.Clamp(fp, 1, 312 * 4); break;
                case "INIT": _init = Hex(val); break;
                case "MUSIC": _music = Hex(val); break;
                case "PLAYER": _player = Hex(val); break;
                case "TIME":
                    if (_times.Count < MusicLimits.MaxTracks)
                    {
                        string t = val.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                        _times.Add((MusicPlaylist.ParseTime(t), val.Contains("LOOP", StringComparison.OrdinalIgnoreCase)));
                    }
                    break;
            }
        }
        _def = Math.Min(_def, _songs - 1);
        if (_type is 'D' or 'S' or 'R') throw new InvalidDataException($"SAP type {_type} (a player that runs in the main program or a register dump) is not supported.");
        if (_type is not ('B' or 'C')) throw new InvalidDataException("The SAP file's TYPE is missing or unknown.");
        if (_player < 0 || (_type == 'B' && _init < 0) || (_type == 'C' && _music < 0)) throw new InvalidDataException("The SAP header lacks an address its type needs.");
        if (_fastplay == 0) _fastplay = _ntsc ? 262 : 312;
        // the binary
        int at = bin, blocks = 0;
        while (at + 4 <= d.Length && blocks++ < 4096)
        {
            int start = d[at] | d[at + 1] << 8;
            if (start == 0xFFFF) { at += 2; continue; }
            int end = d[at + 2] | d[at + 3] << 8;
            at += 4;
            if (end < start) throw new InvalidDataException("A SAP binary block ends before it starts.");
            int len = end - start + 1;
            if (at + len > d.Length) throw new InvalidDataException("A SAP binary block is cut short.");
            d.AsSpan(at, len).CopyTo(_image.AsSpan(start));
            at += len;
        }
        _clock = _ntsc ? 1789772.5 : 1773447;
        _pokey = new Pokey[_stereo ? 2 : 1];
        for (int i = 0; i < _pokey.Length; i++) _pokey[i] = new Pokey();
        _cpu = new Mos6502(this);
        Tags.Format = "SAP";
        Tags.System = ConsoleSystem.Atari8Bit;
        Tags.Chips = _stereo ? "2 x POKEY" : "POKEY";
    }

    static string Quoted(string v)
    {
        v = v.Trim().Trim('"');
        return v.Length > MusicLimits.MaxTextChars ? v[..MusicLimits.MaxTextChars] : v;
    }

    static int Hex(string v) => int.TryParse(v, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int a) && a is >= 0 and <= 0xFFFF ? a : -1;

    public override int TrackCount => _songs;
    public override int DefaultTrack => _def;

    public override MusicTrackInfo Track(int track)
    {
        if (track < _times.Count && _times[track].LengthMs > 0) return new("", _times[track].LengthMs, _times[track].Loop ? 4000 : 0);
        return base.Track(track);
    }

    protected override void StartTrack(int track)
    {
        InputRate = _clock / 28; // a sample every 28 CPU cycles (about 63 kHz)
        _image.CopyTo(_ram, 0);
        foreach (var p in _pokey) { p.PowerOn(); p.Skctl = 3; }
        _cpu.PowerOn();
        _cpu.S = 0xFF;
        _cycle = 0; _nextPlay = 0;
        _dcL = _dcR = _hpL = _hpR = 0;
        _sampleAcc = 0;
        if (_type == 'B') Call(_init, (byte)track, 0, 0);
        else
        {
            Call(_player + 3, 0x70, (byte)_music, (byte)(_music >> 8));
            RunRoutine();
            Call(_player + 3, 0x00, (byte)track, 0);
        }
        RunRoutine();
    }

    /// <summary>Runs a routine to its return, at most two seconds of CPU time (a routine that never returns is cut off).</summary>
    void RunRoutine()
    {
        long limit = _cycle + (long)_clock * 2;
        while (_inRoutine && _cycle < limit)
        {
            if (_cpu.PC == Sentinel) { _inRoutine = false; break; }
            Tick(_cpu.Step());
        }
        _inRoutine = false;
    }

    void Call(int addr, byte a, byte x, byte y)
    {
        _cpu.A = a; _cpu.X = x; _cpu.Y = y;
        ushort r = unchecked((ushort)(Sentinel - 1));
        _ram[0x100 + _cpu.S] = (byte)(r >> 8); _cpu.S--;
        _ram[0x100 + _cpu.S] = (byte)r; _cpu.S--;
        _cpu.Jump((ushort)addr);
        _inRoutine = true;
    }

    int PlayAddress => _type == 'C' ? _player + 6 : _player;

    protected override void Generate()
    {
        long end = _cycle + (long)_fastplay * LineCycles;
        while (_cycle < end)
        {
            if (_inRoutine && _cpu.PC == Sentinel) _inRoutine = false;
            if (!_inRoutine && _cycle >= _nextPlay)
            {
                Call(PlayAddress, 0, 0, 0);
                _nextPlay += (long)_fastplay * LineCycles;
            }
            Tick(_inRoutine ? _cpu.Step() : (int)Math.Clamp(_nextPlay - _cycle, 1, 28));
        }
    }

    int _sampleAcc;

    void Tick(int c)
    {
        _cycle += c;
        for (int i = 0; i < c; i++)
        {
            foreach (var p in _pokey) p.Tick();
            if (++_sampleAcc < 28) continue;
            _sampleAcc = 0;
            float l = _pokey[0].TakeSample() / 60f, r = _pokey.Length > 1 ? _pokey[1].TakeSample() / 60f : l;
            double ol = l - _dcL + _hpL * 0.9995; _dcL = l; _hpL = ol;
            double or = r - _dcR + _hpR * 0.9995; _dcR = r; _hpR = or;
            Emit((float)ol, (float)or);
        }
    }

    public byte Read(ushort a)
    {
        if ((a & 0xFF00) == 0xD200)
        {
            int chip = _stereo && (a & 0x10) != 0 ? 1 : 0;
            return _pokey[chip].Read(a & 0x0F);
        }
        if (a == 0xD40B) return (byte)(_cycle / LineCycles % (_ntsc ? 262 : 312) / 2); // VCOUNT
        return _ram[a];
    }

    public void Write(ushort a, byte v)
    {
        if ((a & 0xFF00) == 0xD200)
        {
            int chip = _stereo && (a & 0x10) != 0 ? 1 : 0;
            _pokey[chip].Write(a & 0x0F, v);
            return;
        }
        if ((a & 0xFF00) == 0xD400) return; // ANTIC: WSYNC and the rest do nothing here
        _ram[a] = v;
    }
}
