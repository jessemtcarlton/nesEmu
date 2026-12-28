using System.Globalization;
using NesCore.ChipStudio;
using SnesCore;

namespace MusicCore.Studio.Chips;

/// <summary>
/// The Super NES S-DSP and its 64 KB of sound RAM, on the Super NES core's sound unit (<see cref="SnesApu"/>) with the SPC700
/// halted: the DSP runs from the RAM alone. Registers 0-7Fh are the DSP's; 10000h + address writes a byte of sound RAM (the
/// samples, the directory, the echo buffer).
/// </summary>
public sealed class SDspChip(double clockHz = SDspChip.SmpClock) : SoundChip(ChipKind.SDsp, 0, clockHz)
{
    /// <summary>The SPC700's clock the DSP is stepped by: one DSP sample per 32 cycles (Hz).</summary>
    public const double SmpClock = 1024000;
    /// <summary>Where sound RAM starts in the register numbering.</summary>
    public const int RamBase = 0x10000;

    public override string Name => "S-DSP";
    public override int ChannelCount => 8;
    public override string ChannelName(int channel) => "Voice " + (channel + 1).ToString(CultureInfo.InvariantCulture);
    public override int ChannelOfRegister(int register) => register < 0x80 && (register & 0xF) <= 9 ? register >> 4 : -1;

    protected override ChipInstance NewInstance() => new Instance(this);

    protected override RegisterFile NewRegisters()
    {
        string[] voice = ["VOL L", "VOL R", "P low", "P high", "SRCN", "ADSR1", "ADSR2", "GAIN", "ENVX", "OUTX"];
        var globals = new Dictionary<int, string>
        {
            [0x0C] = "MVOL L", [0x1C] = "MVOL R", [0x2C] = "EVOL L", [0x3C] = "EVOL R", [0x4C] = "KON", [0x5C] = "KOFF", [0x6C] = "FLG",
            [0x7C] = "ENDX", [0x0D] = "EFB", [0x2D] = "PMON", [0x3D] = "NON", [0x4D] = "EON", [0x5D] = "DIR", [0x6D] = "ESA", [0x7D] = "EDL",
        };
        var r = new List<RegisterInfo>();
        for (int a = 0; a < 0x80; a++)
        {
            int lo = a & 0xF;
            string? n = lo <= 9 ? $"Voice {(a >> 4) + 1} {voice[lo]}" : lo == 0xF ? $"FIR {a >> 4}" : globals.GetValueOrDefault(a);
            if (n != null) r.Add(new(a, "$" + a.ToString("X2", CultureInfo.InvariantCulture), n));
        }
        return new DspRegisters(r);
    }

    /// <summary>The DSP registers and the sound RAM (kept apart: 64 KB is not a list to show).</summary>
    public sealed class DspRegisters : RegisterFile
    {
        /// <summary>The sound RAM as written.</summary>
        public byte[] Ram { get; } = new byte[0x10000];
        readonly bool[] _ramKnown = new bool[0x10000];
        int _keyed; // the voices keyed on and not since keyed off (KON and KOFF are strobes: their last value is not the state)

        internal DspRegisters(IEnumerable<RegisterInfo> r) : base(r) { }

        public override void Record(int register, byte value)
        {
            if (register >= RamBase) { int a = register - RamBase & 0xFFFF; Ram[a] = value; _ramKnown[a] = true; return; }
            int r = register & 0x7F;
            if (r == 0x4C) _keyed |= value;
            else if (r == 0x5C) _keyed &= ~value;
            Set(r, value);
        }

        /// <summary>The RAM first (samples before the voices that play them), then the registers; KOFF cleared, and KON last for
        /// every voice still keyed on.</summary>
        public override IEnumerable<(int Register, byte Value)> Restore()
        {
            for (int a = 0; a < Ram.Length; a++) if (_ramKnown[a]) yield return (RamBase + a, Ram[a]);
            foreach (int i in WrittenInOrder())
            {
                int id = Info(i).Id;
                if (id is 0x4C or 0x5C or 0x7C || (id & 0xF) is 8 or 9) continue;
                yield return (id, (byte)Value(i));
            }
            yield return (0x5C, 0);
            if (_keyed != 0) yield return (0x4C, (byte)_keyed);
        }

        public override void Clear()
        {
            base.Clear();
            Array.Clear(Ram);
            Array.Clear(_ramKnown);
            _keyed = 0;
        }
    }

    sealed class Instance : ChipInstance
    {
        readonly SnesApu _apu = new();
        readonly float[] _tmp = new float[64];
        readonly double _step;
        double _acc;
        float _l, _r;

        public Instance(SDspChip chip)
        {
            _apu.Reset();
            _apu.Smp.Halted = true; // no program: the DSP plays from the RAM as it is written
            _apu.SampleRate = Rate;
            _step = chip.ClockHz / Rate;
            _apu.Dsp.Write(0x6C, 0x20); // FLG after reset mutes and resets the voices; the chip's state before a game's first write
        }

        public override void Feed(int register, byte value, int keep)
        {
            if (register >= RamBase) { _apu.Ram[register - RamBase & 0xFFFF] = value; return; }
            int a = register & 0x7F;
            if ((a & 0xF) <= 9 && !Kept(keep, a >> 4)) return;
            if (a is 0x4C or 0x2D or 0x3D or 0x4D) value = (byte)(value & keep);
            _apu.Dsp.Write(a, value);
        }

        public override void Sample(out float left, out float right)
        {
            _acc += _step;
            int n = (int)_acc;
            _acc -= n;
            if (n > 0) _apu.RunTo(_apu.Cycles + n);
            int got = _apu.ReadSamples(_tmp);
            if (got > 0) { _l = _tmp[got - 2]; _r = _tmp[got - 1]; }
            left = _l; right = _r;
        }
    }
}
