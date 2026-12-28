using NesCore.ChipStudio;
using MsxCore;

namespace MusicCore.Studio.Chips;

/// <summary>
/// The AY-3-8910 (<see cref="Ay8910"/>, the MSX core's): three square-wave channels, a noise generator and an envelope shared by
/// them. Registers 0-13.
/// </summary>
public sealed class Ay8910Chip(double clockHz = Ay8910Chip.MsxClock) : SoundChip(ChipKind.Ay8910, 0, clockHz)
{
    /// <summary>The MSX's AY clock (Hz).</summary>
    public const double MsxClock = 1789772;
    static readonly string[] Names = ["Tone A", "Tone B", "Tone C"];

    public override string Name => "AY-3-8910";
    public override int ChannelCount => 3;
    public override string ChannelName(int channel) => Names[channel];
    public override int ChannelOfRegister(int register) => register switch { 0 or 1 or 8 => 0, 2 or 3 or 9 => 1, 4 or 5 or 10 => 2, _ => -1 };

    protected override ChipInstance NewInstance() => new Instance(this);

    protected override RegisterFile NewRegisters()
    {
        string[] n = ["A period low", "A period high", "B period low", "B period high", "C period low", "C period high", "Noise period", "Mixer", "A level", "B level", "C level", "Envelope period low", "Envelope period high", "Envelope shape"];
        return new RegisterFile(n.Select((x, i) => new RegisterInfo(i, "R" + i, x)));
    }

    sealed class Instance(Ay8910Chip chip) : ChipInstance
    {
        readonly Ay8910 _ay = new();
        readonly double _step = chip.ClockHz / 16 / Rate;
        double _acc, _dcIn, _dcOut;

        public override void Feed(int register, byte value, int keep)
        {
            if (register is < 0 or > 13 || !Kept(keep, chip.ChannelOfRegister(register))) return;
            _ay.WriteAddress((byte)register);
            _ay.WriteData(value);
        }

        public override void Sample(out float left, out float right)
        {
            _acc += _step;
            float s = 0;
            int n = 0;
            while (_acc >= 1) { _acc -= 1; _ay.Tick(); s += _ay.Output(); n++; }
            if (n == 0) { s = _ay.Output(); n = 1; }
            double x = s / n * 0.5;
            _dcOut = x - _dcIn + _dcOut * 0.9986; // the chip's output is not centred: a 10 Hz high-pass, as the console's capacitor
            _dcIn = x;
            left = right = (float)_dcOut;
        }
    }
}
