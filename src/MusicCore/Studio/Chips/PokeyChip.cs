using AtariCore;
using NesCore.ChipStudio;

namespace MusicCore.Studio.Chips;

/// <summary>
/// Atari's POKEY (<see cref="Pokey"/>, the Atari core's): four channels with polynomial-counter distortion. Registers 0-0Fh
/// (AUDF1-4, AUDC1-4, AUDCTL, STIMER, SKCTL at 0Fh).
/// </summary>
public sealed class PokeyChip(double clockHz = PokeyChip.NtscClock) : SoundChip(ChipKind.Pokey, 0, clockHz)
{
    /// <summary>The NTSC Atari 8-bit's clock (Hz).</summary>
    public const double NtscClock = 1789790;

    public override string Name => "POKEY";
    public override int ChannelCount => 4;
    public override string ChannelName(int channel) => "Channel " + (channel + 1);
    public override int ChannelOfRegister(int register) => register < 8 ? register >> 1 : -1;

    protected override ChipInstance NewInstance() => new Instance(this);

    protected override RegisterFile NewRegisters()
    {
        var r = new List<RegisterInfo>();
        for (int c = 0; c < 4; c++) { r.Add(new(c * 2, $"AUDF{c + 1}", $"Channel {c + 1} frequency")); r.Add(new(c * 2 + 1, $"AUDC{c + 1}", $"Channel {c + 1} distortion, volume")); }
        r.Add(new(8, "AUDCTL", "Clocks, joined channels, filters"));
        r.Add(new(9, "STIMER", "Restart the dividers"));
        r.Add(new(15, "SKCTL", "Serial and keyboard control"));
        return new RegisterFile(r);
    }

    sealed class Instance : ChipInstance
    {
        readonly Pokey _pokey = new();
        readonly PokeyChip _chip;
        readonly double _clock;
        double _acc, _dcIn, _dcOut;

        public Instance(PokeyChip chip)
        {
            _chip = chip;
            _clock = chip.ClockHz;
            _pokey.PowerOn();
            _pokey.Skctl = 3; // out of the reset state: the polynomial counters run
        }

        public override void Feed(int register, byte value, int keep)
        {
            if (register is < 0 or > 15 || register is 0x0A or 0x0B or 0x0D or 0x0E) return; // the serial, keyboard and interrupt registers are not sound
            if (!Kept(keep, _chip.ChannelOfRegister(register))) return;
            _pokey.Write(register, value);
        }

        public override void Sample(out float left, out float right)
        {
            _acc += _clock;
            while (_acc >= Rate) { _acc -= Rate; _pokey.Tick(); }
            double x = _pokey.TakeSample() / 60.0 * 0.8;
            _dcOut = x - _dcIn + _dcOut * 0.9986;
            _dcIn = x;
            left = right = (float)_dcOut;
        }
    }
}
