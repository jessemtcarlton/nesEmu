using System.Globalization;
using NesCore;
using NesCore.ChipStudio;
using NesCore.Nsf;

namespace MusicCore.Studio.Chips;

/// <summary>
/// The 2A03 and the expansion chips an NSF can carry (VRC6, MMC5, Namco 163, Sunsoft 5B, FDS), played on the NES core's own APU
/// and expansion classes inside a private NES with an NSF board and no program (the board routes the writes to the chips and
/// clocks them, as in the NSF player). Registers are CPU addresses; the Namco 163's 128 bytes of RAM and the 5B's sixteen
/// registers, reached through an address port, are kept as logical registers. The DMC plays what is written to $4011 (its sample
/// fetches need the CPU's bus and are not made).
/// </summary>
public sealed class Apu2A03Chip : SoundChip
{
    /// <summary>NTSC CPU clock (Hz).</summary>
    public const double NtscClock = 1789773;
    internal const int N163Base = 0x10000, S5bBase = 0x10100;
    readonly string[] _channels;
    readonly int _vrc6, _mmc5, _n163, _s5b, _fds;

    /// <summary>A 2A03 with the expansion chips in <paramref name="variant"/> (<see cref="NsfChips"/> bits; VRC7 is not offered).</summary>
    public Apu2A03Chip(int variant = 0, double clockHz = NtscClock) : base(ChipKind.Apu2A03, variant & ExpansionMask, clockHz)
    {
        var names = new List<string> { "Pulse 1", "Pulse 2", "Triangle", "Noise", "DMC" };
        int Add(NsfChips chip, params string[] n)
        {
            if ((Variant & (int)chip) == 0) return -1;
            int at = names.Count;
            names.AddRange(n);
            return at;
        }
        _vrc6 = Add(NsfChips.Vrc6, "VRC6 pulse 1", "VRC6 pulse 2", "VRC6 saw");
        _mmc5 = Add(NsfChips.Mmc5, "MMC5 pulse 1", "MMC5 pulse 2", "MMC5 PCM");
        _n163 = Add(NsfChips.N163, "N163 1", "N163 2", "N163 3", "N163 4", "N163 5", "N163 6", "N163 7", "N163 8");
        _s5b = Add(NsfChips.Sunsoft5B, "5B A", "5B B", "5B C");
        _fds = Add(NsfChips.Fds, "FDS");
        _channels = [.. names];
    }

    /// <summary>The expansion chips this class plays.</summary>
    public const int ExpansionMask = (int)(NsfChips.Vrc6 | NsfChips.Mmc5 | NsfChips.N163 | NsfChips.Sunsoft5B | NsfChips.Fds);

    /// <summary>"2A03", "2A03 + VRC6 + FDS".</summary>
    public static string NameOf(int variant)
    {
        var parts = new List<string> { "2A03" };
        if ((variant & (int)NsfChips.Vrc6) != 0) parts.Add("VRC6");
        if ((variant & (int)NsfChips.Mmc5) != 0) parts.Add("MMC5");
        if ((variant & (int)NsfChips.N163) != 0) parts.Add("N163");
        if ((variant & (int)NsfChips.Sunsoft5B) != 0) parts.Add("5B");
        if ((variant & (int)NsfChips.Fds) != 0) parts.Add("FDS");
        return string.Join(" + ", parts);
    }

    public override string Name => NameOf(Variant);
    public override int ChannelCount => _channels.Length;
    public override string ChannelName(int channel) => _channels[channel];

    /// <summary>First channel of each expansion chip (-1 when absent).</summary>
    public int Vrc6Channel => _vrc6;
    /// <inheritdoc cref="Vrc6Channel"/>
    public int Mmc5Channel => _mmc5;
    /// <inheritdoc cref="Vrc6Channel"/>
    public int N163Channel => _n163;
    /// <inheritdoc cref="Vrc6Channel"/>
    public int S5bChannel => _s5b;
    /// <inheritdoc cref="Vrc6Channel"/>
    public int FdsChannel => _fds;

    public override int ChannelOfRegister(int register) => Route(register, -1);

    /// <summary>The channel register <paramref name="a"/> belongs to (-1: shared); <paramref name="n163Addr"/> is the Namco 163's
    /// address for a $4800 data write, <paramref name="s5bReg"/> the 5B's latched register for an $E000 one.</summary>
    int Route(int a, int n163Addr, int s5bReg = -1)
    {
        switch (a)
        {
            case >= 0x4000 and <= 0x4013: return (a - 0x4000) >> 2;
            case >= 0x4040 and <= 0x4097: return _fds;
            case >= 0x5000 and <= 0x5003 when _mmc5 >= 0: return _mmc5;
            case >= 0x5004 and <= 0x5007 when _mmc5 >= 0: return _mmc5 + 1;
            case 0x5010 or 0x5011 when _mmc5 >= 0: return _mmc5 + 2;
            case >= 0x9000 and <= 0x9002 when _vrc6 >= 0: return _vrc6;
            case >= 0xA000 and <= 0xA002 when _vrc6 >= 0: return _vrc6 + 1;
            case >= 0xB000 and <= 0xB002 when _vrc6 >= 0: return _vrc6 + 2;
            case >= 0x4800 and <= 0x4FFF when _n163 >= 0 && n163Addr >= 0x40: return _n163 + ((0x7F - n163Addr) >> 3);
            case >= 0xE000 when _s5b >= 0 && s5bReg >= 0 && !(_n163 >= 0 && a >= 0xF800):
                return s5bReg switch { 0 or 1 or 8 => _s5b, 2 or 3 or 9 => _s5b + 1, 4 or 5 or 10 => _s5b + 2, _ => -1 };
            default: return -1;
        }
    }

    protected override ChipInstance NewInstance() => new Instance(this);

    protected override RegisterFile NewRegisters()
    {
        var r = new List<RegisterInfo>();
        void A(int a, string name) => r.Add(new(a, "$" + a.ToString("X4", CultureInfo.InvariantCulture), name));
        for (int p = 0; p < 2; p++)
        {
            int b = 0x4000 + p * 4; string n = "Pulse " + (p + 1);
            A(b, n + " duty, volume"); A(b + 1, n + " sweep"); A(b + 2, n + " period low"); A(b + 3, n + " period high, length");
        }
        A(0x4008, "Triangle linear counter"); A(0x400A, "Triangle period low"); A(0x400B, "Triangle period high, length");
        A(0x400C, "Noise volume"); A(0x400E, "Noise mode, period"); A(0x400F, "Noise length");
        A(0x4010, "DMC rate, loop"); A(0x4011, "DMC level"); A(0x4012, "DMC sample address"); A(0x4013, "DMC sample length");
        A(0x4015, "Channel enable"); A(0x4017, "Frame counter");
        if (_vrc6 >= 0)
        {
            for (int g = 0; g < 3; g++)
            {
                int b = 0x9000 + g * 0x1000; string n = g < 2 ? "VRC6 pulse " + (g + 1) : "VRC6 saw";
                A(b, n + (g < 2 ? " duty, volume" : " rate")); A(b + 1, n + " period low"); A(b + 2, n + " period high, enable");
            }
            A(0x9003, "VRC6 frequency control");
        }
        if (_mmc5 >= 0)
        {
            A(0x5000, "MMC5 pulse 1 duty, volume"); A(0x5002, "MMC5 pulse 1 period low"); A(0x5003, "MMC5 pulse 1 period high");
            A(0x5004, "MMC5 pulse 2 duty, volume"); A(0x5006, "MMC5 pulse 2 period low"); A(0x5007, "MMC5 pulse 2 period high");
            A(0x5010, "MMC5 PCM mode"); A(0x5011, "MMC5 PCM level"); A(0x5015, "MMC5 channel enable");
        }
        if (_fds >= 0)
        {
            for (int i = 0; i < 64; i++) A(0x4040 + i, "FDS wave " + i);
            A(0x4080, "FDS volume envelope"); A(0x4082, "FDS period low"); A(0x4083, "FDS period high, halt");
            A(0x4084, "FDS mod envelope"); A(0x4085, "FDS mod counter"); A(0x4086, "FDS mod period low"); A(0x4087, "FDS mod period high");
            A(0x4088, "FDS mod table"); A(0x4089, "FDS wave write, master volume"); A(0x408A, "FDS envelope speed");
        }
        if (_n163 >= 0)
            for (int i = 0; i < 128; i++)
            {
                string what = i < 0x40 ? "wave / channel RAM" : $"channel {8 - ((i - 0x40) >> 3)} {(i & 7) switch { 0 => "period low", 2 => "period mid", 4 => "period high, length", 6 => "wave address", 7 => i == 0x7F ? "volume, channel count" : "volume", _ => "phase" }}";
                r.Add(new(N163Base + i, "N163 " + i.ToString("X2", CultureInfo.InvariantCulture), what));
            }
        if (_s5b >= 0)
        {
            string[] n = ["A period low", "A period high", "B period low", "B period high", "C period low", "C period high", "noise period", "mixer", "A volume", "B volume", "C volume", "envelope period low", "envelope period high", "envelope shape", "I/O A", "I/O B"];
            for (int i = 0; i < 16; i++) r.Add(new(S5bBase + i, "5B R" + i.ToString(CultureInfo.InvariantCulture), "5B " + n[i]));
        }
        return new Registers2A03(r, _n163 >= 0, _s5b >= 0);
    }

    /// <summary>The 2A03's register file: the Namco 163's RAM and the 5B's registers behind their address ports.</summary>
    sealed class Registers2A03(IEnumerable<RegisterInfo> regs, bool n163, bool s5b) : RegisterFile(regs)
    {
        int _nAddr, _sLatch;
        bool _nInc;

        public override void Record(int register, byte value)
        {
            if (n163 && register >= 0xF800) { _nAddr = value & 0x7F; _nInc = value >= 0x80; return; }
            if (n163 && register is >= 0x4800 and <= 0x4FFF)
            {
                Set(N163Base + _nAddr, value);
                if (_nInc) _nAddr = (_nAddr + 1) & 0x7F;
                return;
            }
            if (s5b && register is >= 0xC000 and <= 0xDFFF) { _sLatch = value & 0x0F; return; }
            if (s5b && register >= 0xE000) { Set(S5bBase + _sLatch, value); return; }
            Set(register, value);
        }

        public override IEnumerable<(int Register, byte Value)> Restore()
        {
            bool fdsWave = false;
            foreach (int i in WrittenInOrder())
            {
                int id = Info(i).Id;
                byte v = (byte)Value(i);
                if (id >= S5bBase) { yield return (0xC000, (byte)(id - S5bBase)); yield return (0xE000, v); continue; }
                if (id >= N163Base) { yield return (0xF800, (byte)(id - N163Base)); yield return (0x4800, v); continue; }
                if (id is >= 0x4040 and <= 0x407F && !fdsWave) { fdsWave = true; yield return (0x4089, 0x80); } // wave RAM takes writes only while enabled
                yield return (id, v);
            }
            if (fdsWave) yield return (0x4089, (byte)Math.Max(0, ValueOf(0x4089)));
        }

        public override void Clear()
        {
            base.Clear();
            _nAddr = _sLatch = 0;
            _nInc = false;
        }
    }

    /// <summary>A private NES with an NSF board for the chips: no program runs, the APU and the board are clocked by hand.</summary>
    sealed class Instance : ChipInstance
    {
        readonly Apu2A03Chip _chip;
        readonly Nes _nes = new();
        readonly float[] _tmp = new float[64];
        readonly double _step;
        double _acc;
        float _out;
        int _nAddr, _sLatch;
        bool _nInc;

        public Instance(Apu2A03Chip chip)
        {
            _chip = chip;
            var prg = new byte[0x1000];
            prg[0] = 0x60; // init and play: RTS
            var nsf = NsfFile.BuildNsf(prg, 0x8000, 0x8000, 0x8000, chips: (NsfChips)chip.Variant);
            _nes.LoadCartridge(Cartridge.FromNsf(_nes, nsf));
            _nes.Apu.SampleRate = Rate;
            _step = chip.ClockHz / Rate;
            // the power-on state a game finds: frame IRQ off, the FDS's sound on
            _nes.DebugWriteWithSideEffects(0x4017, 0x40);
            if (chip._fds >= 0) _nes.DebugWriteWithSideEffects(0x4023, 0x83);
        }

        public override void Feed(int register, byte value, int keep)
        {
            int a = register;
            if (a > 0xFFFF) return;
            int ch;
            if (_chip._n163 >= 0 && a >= 0xF800) { _nAddr = value & 0x7F; _nInc = value >= 0x80; ch = -1; }
            else if (_chip._n163 >= 0 && a is >= 0x4800 and <= 0x4FFF)
            {
                ch = _chip.Route(a, _nAddr);
                // every write goes in (the address port counts on); a channel left out gets volume 0
                if (!Kept(keep, ch) && (_nAddr & 7) == 7) value &= 0xF0;
                ch = -1;
                if (_nInc) _nAddr = (_nAddr + 1) & 0x7F;
            }
            else if (_chip._s5b >= 0 && a is >= 0xC000 and <= 0xDFFF) { _sLatch = value & 0x0F; ch = -1; }
            else ch = _chip.Route(a, -1, _sLatch);
            if (a == 0x4015) value = (byte)(value & (0xE0 | keep & 0x1F));
            if (a == 0x5015 && _chip._mmc5 >= 0) value = (byte)(value & (0xFC | keep >> _chip._mmc5 & 3));
            if (!Kept(keep, ch)) return;
            _nes.DebugWriteWithSideEffects((ushort)a, value);
        }

        public override void Sample(out float left, out float right)
        {
            _acc += _step;
            var mapper = _nes.Mapper;
            while (_acc >= 1)
            {
                _acc -= 1;
                _nes.CycleCount++;
                mapper.CpuCycle();
                _nes.Apu.Step();
            }
            int n = _nes.Apu.ReadSamples(_tmp);
            if (n > 0) _out = _tmp[n - 1];
            left = right = _out;
        }
    }
}
