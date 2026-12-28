using NesCore.ChipStudio;
using SmsCore;

namespace MusicCore.Studio.Chips;

/// <summary>
/// The SN76489 as the Sega consoles have it (<see cref="SmsPsg"/>: 16-bit noise, Game Gear stereo). Register 0 takes the bytes
/// written to the chip, register 1 the Game Gear's stereo byte. The register file shows the logical registers behind the latch:
/// the three tone periods, the noise control and the four attenuations.
/// </summary>
public sealed class Sn76489Chip(double clockHz = Sn76489Chip.NtscClock) : SoundChip(ChipKind.Sn76489, 0, clockHz)
{
    /// <summary>The Master System's clock (Hz).</summary>
    public const double NtscClock = 3579545;
    static readonly string[] Names = ["Tone 1", "Tone 2", "Tone 3", "Noise"];

    public override string Name => "SN76489";
    public override int ChannelCount => 4;
    public override string ChannelName(int channel) => Names[channel];

    protected override ChipInstance NewInstance() => new Instance(this);

    protected override RegisterFile NewRegisters() => new SnRegisters(
    [
        new(0, "T1", "Tone 1 period", 10), new(1, "T2", "Tone 2 period", 10), new(2, "T3", "Tone 3 period", 10), new(3, "N", "Noise control", 3),
        new(4, "V1", "Tone 1 attenuation", 4), new(5, "V2", "Tone 2 attenuation", 4), new(6, "V3", "Tone 3 attenuation", 4), new(7, "VN", "Noise attenuation", 4),
        new(8, "GG", "Game Gear stereo"),
    ]);

    /// <summary>The latch: channel and type of the last latch byte, kept to place data bytes.</summary>
    struct Latch
    {
        public int Channel;
        public bool Volume;

        /// <summary>Takes a byte; returns the logical register it changes and the new value given the old one.</summary>
        public int Take(byte v, out bool isLatch)
        {
            isLatch = (v & 0x80) != 0;
            if (isLatch) { Channel = (v >> 5) & 3; Volume = (v & 0x10) != 0; }
            return Volume ? 4 + Channel : Channel;
        }
    }

    sealed class SnRegisters(IEnumerable<RegisterInfo> r) : RegisterFile(r)
    {
        Latch _latch;

        public override void Record(int register, byte value)
        {
            if (register == 1) { Set(8, value); return; }
            int reg = _latch.Take(value, out bool latch);
            int old = Math.Max(0, ValueOf(reg));
            int nv = reg >= 3
                ? value & (reg == 3 ? 7 : 0xF)
                : latch ? (old & 0x3F0) | (value & 0xF) : (old & 0xF) | (value & 0x3F) << 4;
            Set(reg, nv);
        }

        public override IEnumerable<(int Register, byte Value)> Restore()
        {
            foreach (int i in WrittenInOrder())
            {
                int id = Info(i).Id, v = Value(i);
                if (id == 8) { yield return (1, (byte)v); continue; }
                if (id < 3) { yield return (0, (byte)(0x80 | id << 5 | (v & 0xF))); yield return (0, (byte)(v >> 4 & 0x3F)); continue; }
                if (id == 3) { yield return (0, (byte)(0xE0 | (v & 7))); continue; }
                yield return (0, (byte)(0x90 | (id - 4) << 5 | (v & 0xF)));
            }
        }

        public override void Clear() { base.Clear(); _latch = default; }
    }

    sealed class Instance(Sn76489Chip chip) : ChipInstance
    {
        readonly SmsPsg _psg = new();
        readonly double _step = chip.ClockHz / 16 / Rate;
        Latch _latch;
        double _acc;

        public override void Feed(int register, byte value, int keep)
        {
            if (register == 1) { _psg.Stereo = (byte)(value & ((keep & 0xF) | (keep & 0xF) << 4)); return; }
            if (register != 0) return;
            int reg = _latch.Take(value, out _);
            // tone 3's period also sets the noise's rate in mode 3: the noise's solo instance takes it too
            bool kept = reg switch { 2 => Kept(keep, 2) || Kept(keep, 3), 3 => Kept(keep, 3), >= 4 => Kept(keep, reg - 4), _ => Kept(keep, reg) };
            if (kept) _psg.Write(value);
        }

        public override void Sample(out float left, out float right)
        {
            _acc += _step;
            float sl = 0, sr = 0;
            int n = 0;
            while (_acc >= 1) { _acc -= 1; _psg.Tick(); _psg.StereoOut(out float a, out float b); sl += a; sr += b; n++; }
            if (n == 0) { _psg.StereoOut(out sl, out sr); n = 1; }
            left = sl / n * 0.35f; right = sr / n * 0.35f;
        }
    }
}
