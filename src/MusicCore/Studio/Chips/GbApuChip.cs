using System.Globalization;
using GbCore;
using NesCore.ChipStudio;

namespace MusicCore.Studio.Chips;

/// <summary>
/// The Game Boy's sound, on the Game Boy core's APU inside a private Game Boy with nothing else running (its frame sequencer is
/// clocked every 8192 dots, as the timer's DIV bit does). Registers FF10h-FF3Fh.
/// </summary>
public sealed class GbApuChip(double clockHz = GbApuChip.DotClock) : SoundChip(ChipKind.GbApu, 0, clockHz)
{
    /// <summary>The APU's base clock (Hz).</summary>
    public const double DotClock = 4194304;
    static readonly string[] Names = ["Pulse 1", "Pulse 2", "Wave", "Noise"];

    public override string Name => "Game Boy APU";
    public override int ChannelCount => 4;
    public override string ChannelName(int channel) => Names[channel];

    public override int ChannelOfRegister(int register) => register switch
    {
        >= 0xFF10 and <= 0xFF14 => 0,
        >= 0xFF15 and <= 0xFF19 => 1,
        >= 0xFF1A and <= 0xFF1E or >= 0xFF30 and <= 0xFF3F => 2,
        >= 0xFF1F and <= 0xFF23 => 3,
        _ => -1,
    };

    protected override ChipInstance NewInstance() => new Instance(this);

    protected override RegisterFile NewRegisters()
    {
        string[] n =
        [
            "NR10 pulse 1 sweep", "NR11 pulse 1 duty, length", "NR12 pulse 1 envelope", "NR13 pulse 1 period low", "NR14 pulse 1 trigger, period high",
            "", "NR21 pulse 2 duty, length", "NR22 pulse 2 envelope", "NR23 pulse 2 period low", "NR24 pulse 2 trigger, period high",
            "NR30 wave on", "NR31 wave length", "NR32 wave level", "NR33 wave period low", "NR34 wave trigger, period high",
            "", "NR41 noise length", "NR42 noise envelope", "NR43 noise clock, width", "NR44 noise trigger",
            "NR50 master volume", "NR51 panning", "NR52 sound on",
        ];
        var r = new List<RegisterInfo>();
        for (int i = 0; i < n.Length; i++)
            if (n[i].Length > 0) r.Add(new(0xFF10 + i, "$FF" + (0x10 + i).ToString("X2", CultureInfo.InvariantCulture), n[i]));
        for (int i = 0; i < 16; i++) r.Add(new(0xFF30 + i, "$FF" + (0x30 + i).ToString("X2", CultureInfo.InvariantCulture), "Wave RAM " + i));
        return new GbRegisters(r);
    }

    /// <summary>Restores power first, then the wave RAM with the wave channel's DAC off (the DMG keeps the CPU out of it while the
    /// channel plays), then the rest in order.</summary>
    sealed class GbRegisters(IEnumerable<RegisterInfo> r) : RegisterFile(r)
    {
        public override IEnumerable<(int Register, byte Value)> Restore()
        {
            yield return (0xFF26, (byte)Math.Max(0x80, ValueOf(0xFF26)));
            yield return (0xFF1A, 0);
            for (int i = 0; i < 16; i++) if (ValueOf(0xFF30 + i) is int w and >= 0) yield return (0xFF30 + i, (byte)w);
            foreach (int i in WrittenInOrder())
            {
                int id = Info(i).Id;
                if (id is 0xFF26 or >= 0xFF30) continue;
                // a channel sounds only once triggered: its last NRx4 write may have been a pitch change without the trigger bit
                yield return (id, (byte)(id is 0xFF14 or 0xFF19 or 0xFF1E or 0xFF23 ? Value(i) | 0x80 : Value(i)));
            }
        }
    }

    sealed class Instance : ChipInstance
    {
        readonly GameBoy _gb = new();
        readonly GbApuChip _chip;
        readonly float[] _tmp = new float[64];
        readonly double _step;
        double _acc;
        int _div;
        float _l, _r;

        public Instance(GbApuChip chip)
        {
            _chip = chip;
            _gb.Apu.Reset();
            _gb.Apu.SampleRate = Rate;
            _step = chip.ClockHz / Rate;
        }

        public override void Feed(int register, byte value, int keep)
        {
            if (register is < 0xFF10 or > 0xFF3F) return;
            if (register == 0xFF25) value = (byte)(value & ((keep & 0xF) | (keep & 0xF) << 4));
            if (!Kept(keep, _chip.ChannelOfRegister(register))) return;
            _gb.Apu.WriteRegister((ushort)register, value);
        }

        public override void Sample(out float left, out float right)
        {
            _acc += _step;
            int dots = (int)_acc;
            _acc -= dots;
            if (dots > 0)
            {
                _gb.Apu.Step(dots);
                _div += dots;
                while (_div >= 8192) { _div -= 8192; _gb.Apu.DivEvent(); }
            }
            int n = _gb.Apu.ReadSamplesStereo(_tmp);
            if (n > 0) { _l = _tmp[n * 2 - 2]; _r = _tmp[n * 2 - 1]; }
            left = _l; right = _r;
        }
    }
}
