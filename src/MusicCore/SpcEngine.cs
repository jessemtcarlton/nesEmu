using System.Globalization;
using NesCore.Music;
using NesCore.Systems;
using SnesCore;

namespace MusicCore;

/// <summary>
/// SPC rips: a snapshot of the Super NES sound unit (the SPC700's 64 KB of RAM and registers, the S-DSP's 128 registers), played
/// on the Super NES core's SPC700 and S-DSP (<see cref="SnesApu"/>). The SPC file format (v0.30, as documented with the SNES
/// sound rippers' tools): "SNES-SPC700 Sound File Data v0.30", 26 26, a byte 26 when an ID666 tag follows (27: none), the minor
/// version; at 25h PC, A, X, Y, PSW, SP; the ID666 tag at 2Eh (song 32, game 32, dumper 16, comment 32, then the date, the
/// seconds to play and the fade in ms, as text or as binary numbers, the artist 32); at 100h the 64 KB of RAM, at 10100h the
/// 128 DSP registers, at 101C0h the 64 bytes of RAM under the IPL ROM. One track per file. The CPU continues where the snapshot
/// stopped; the voices that were sounding start again from their key-on register (their envelope and sample position are not in
/// the file).
/// </summary>
public sealed class SpcEngine : MusicEngine
{
    const int RamAt = 0x100, DspAt = 0x10100, ExtraAt = 0x101C0, MinSize = 0x10180;
    readonly SnesApu _apu = new();
    readonly byte[] _file;
    readonly int _lengthMs = -1, _fadeMs = -1;
    readonly float[] _buf = new float[8192];

    public SpcEngine(byte[] d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (d.Length < MinSize || !d.AsSpan(0, 27).SequenceEqual("SNES-SPC700 Sound File Data"u8))
            throw new InvalidDataException(d.Length < MinSize ? "The SPC file is cut short (it must hold 64 KB of RAM and the DSP registers)." : "Not an SPC file.");
        _file = d;
        Tags.Format = "SPC";
        Tags.System = ConsoleSystem.SuperNes;
        Tags.Chips = "SPC700 + S-DSP";
        if (d[0x23] == 26)
        {
            Tags.Title = FixedText(d.AsSpan(0x2E, 32));
            Tags.Game = FixedText(d.AsSpan(0x4E, 32));
            Tags.Ripper = FixedText(d.AsSpan(0x6E, 16));
            Tags.Comment = FixedText(d.AsSpan(0x7E, 32));
            if (IsTextTag(d))
            {
                _lengthMs = TextNumber(d.AsSpan(0xA9, 3)) is int s and > 0 ? s * 1000 : -1;
                _fadeMs = TextNumber(d.AsSpan(0xAC, 5)) is int f and >= 0 ? f : -1;
                Tags.Artist = FixedText(d.AsSpan(0xB1, 32));
            }
            else
            {
                int s = d[0xA9] | d[0xAA] << 8 | d[0xAB] << 16;
                long f = BitConverter.ToUInt32(d, 0xAC);
                _lengthMs = s > 0 ? (int)Math.Min(s * 1000L, MusicLimits.MaxTrackMs) : -1;
                _fadeMs = f > 0 ? (int)Math.Min(f, MusicLimits.MaxTrackMs) : -1;
                Tags.Artist = FixedText(d.AsSpan(0xB0, 32));
            }
            if (_lengthMs > MusicLimits.MaxTrackMs) _lengthMs = MusicLimits.MaxTrackMs;
        }
    }

    /// <summary>A text ID666 tag (the date, seconds and fade fields hold digits, '/' or nothing) rather than a binary one. The
    /// format has no flag for it; this is how the fields' contents tell them apart.</summary>
    static bool IsTextTag(byte[] d)
    {
        bool digit = false;
        for (int i = 0x9E; i < 0xB1; i++)
        {
            byte c = d[i];
            if (c is >= (byte)'0' and <= (byte)'9') { if (i >= 0xA9) digit = true; continue; }
            if (c is 0 or (byte)'/' or (byte)'-' or (byte)' ') continue;
            return false;
        }
        return digit || d.AsSpan(0xA9, 8).IndexOfAnyExcept((byte)0) < 0 && d[0xB0] == 0 && d[0xB1] != 0;
    }

    static int? TextNumber(ReadOnlySpan<byte> f)
    {
        int n = f.IndexOf((byte)0);
        if (n >= 0) f = f[..n];
        return int.TryParse(System.Text.Encoding.ASCII.GetString(f).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : null;
    }

    public override int TrackCount => 1;
    public override MusicTrackInfo Track(int track) => new(Tags.Title, _lengthMs, _fadeMs);

    protected override void StartTrack(int track)
    {
        var d = _file;
        _apu.Reset();
        _apu.SampleRate = OutputRate;
        d.AsSpan(RamAt, 0x10000).CopyTo(_apu.Ram);
        byte control = d[RamAt + 0xF1];
        if ((control & 0x80) != 0 && d.Length >= ExtraAt + 0x40) d.AsSpan(ExtraAt, 0x40).CopyTo(_apu.Ram.AsSpan(0xFFC0));
        // the I/O registers as the snapshot's RAM holds them: timers' targets, then CONTROL (starting the timers), the DSP address
        for (int t = 0; t < 3; t++) _apu.Write((ushort)(0xFA + t), d[RamAt + 0xFA + t]);
        _apu.Write(0xF1, (byte)(control & 0x87)); // not the port-clearing bits
        for (int r = 0; r < 128; r++) if (r is not (0x4C or 0x5C)) _apu.Dsp.Write(r, d[DspAt + r]);
        _apu.Dsp.Write(0x5C, 0);              // key-off nothing
        _apu.Dsp.Write(0x4C, d[DspAt + 0x4C]); // the voices keyed on in the snapshot start again
        _apu.Write(0xF2, d[RamAt + 0xF2]);
        for (int p = 0; p < 4; p++) _apu.PortIn[p] = d[RamAt + 0xF4 + p];
        // the I/O writes above stored into RAM too: put the snapshot's bytes back
        d.AsSpan(RamAt + 0xF0, 16).CopyTo(_apu.Ram.AsSpan(0xF0));
        var cpu = _apu.Smp;
        cpu.PC = (ushort)(d[0x25] | d[0x26] << 8);
        cpu.A = d[0x27]; cpu.X = d[0x28]; cpu.Y = d[0x29]; cpu.Psw = d[0x2A]; cpu.SP = d[0x2B];
        cpu.Halted = false;
        _apu.Cycles = 0;
        _apu.ClearAudio();
    }

    protected override void Generate()
    {
        _apu.RunTo(_apu.Cycles + 16384); // 16 ms of the 1.024 MHz SPC700
        int n;
        while ((n = _apu.ReadSamples(_buf)) > 0)
            for (int i = 0; i + 1 < n; i += 2) EmitOutput(_buf[i], _buf[i + 1]);
    }
}
