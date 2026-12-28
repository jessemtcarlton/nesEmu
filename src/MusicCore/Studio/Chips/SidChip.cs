using CommodoreCore;
using NesCore.ChipStudio;

namespace MusicCore.Studio.Chips;

/// <summary>
/// The SID (<see cref="Sid"/>, the Commodore core's, with its filter and output stage): three voices. Registers 0-18h. Variant 1
/// is the 8580, 0 the 6581.
/// </summary>
public sealed class SidChip(int variant = 0, double clockHz = SidChip.PalClock) : SoundChip(ChipKind.Sid, variant & 1, clockHz)
{
    /// <summary>The PAL C64's clock (Hz).</summary>
    public const double PalClock = 985248;

    public override string Name => Variant == 1 ? "SID 8580" : "SID 6581";
    public override int ChannelCount => 3;
    public override string ChannelName(int channel) => "Voice " + (channel + 1);
    public override int ChannelOfRegister(int register) => register < 21 ? register / 7 : -1;

    protected override ChipInstance NewInstance() => new Instance(this);

    protected override RegisterFile NewRegisters()
    {
        string[] v = ["frequency low", "frequency high", "pulse width low", "pulse width high", "control", "attack, decay", "sustain, release"];
        var r = new List<RegisterInfo>();
        for (int i = 0; i < 21; i++) r.Add(new(i, "$D4" + i.ToString("X2", System.Globalization.CultureInfo.InvariantCulture), $"Voice {i / 7 + 1} {v[i % 7]}"));
        r.Add(new(21, "$D415", "Filter cutoff low")); r.Add(new(22, "$D416", "Filter cutoff high"));
        r.Add(new(23, "$D417", "Resonance, filter routing")); r.Add(new(24, "$D418", "Filter mode, volume"));
        return new RegisterFile(r);
    }

    sealed class Instance : ChipInstance
    {
        readonly Sid _sid;
        readonly float[] _tmp = new float[64];
        readonly double _step;
        double _acc;
        float _out;

        public Instance(SidChip chip)
        {
            _sid = new Sid(chip.Variant == 1 ? SidModel.Mos8580 : SidModel.Mos6581) { ClockRate = chip.ClockHz, SampleRate = Rate };
            _step = chip.ClockHz / Rate;
        }

        public override void Feed(int register, byte value, int keep)
        {
            if (register is < 0 or > 24) return;
            if (register == 23) value = (byte)(value & (0xF8 | keep & 7));
            if (register < 21 && !Kept(keep, register / 7)) return;
            _sid.Write(register, value);
        }

        public override void Sample(out float left, out float right)
        {
            _acc += _step;
            int n = (int)_acc;
            _acc -= n;
            _sid.Clock(n);
            int got = _sid.ReadSamples(_tmp);
            if (got > 0) _out = _tmp[got - 1];
            left = right = _out;
        }
    }
}
