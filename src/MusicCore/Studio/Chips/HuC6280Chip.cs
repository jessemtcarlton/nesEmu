using System.Globalization;
using NesCore.ChipStudio;
using PceCore;

namespace MusicCore.Studio.Chips;

/// <summary>
/// The HuC6280's PSG (<see cref="Psg"/>, the PC Engine core's): six channels of 32-step waves, noise on channels 5 and 6.
/// Registers 0-9; the register file keeps each channel's registers and wave behind the channel select (register 0).
/// </summary>
public sealed class HuC6280Chip(double clockHz = HuC6280Chip.PsgClock) : SoundChip(ChipKind.HuC6280, 0, clockHz)
{
    /// <summary>The PSG's clock (Hz).</summary>
    public const double PsgClock = 3579545;
    internal const int ChannelBase = 0x100, WaveBase = 0x200;

    public override string Name => "HuC6280 PSG";
    public override int ChannelCount => 6;
    public override string ChannelName(int channel) => "Wave " + (channel + 1).ToString(CultureInfo.InvariantCulture);

    protected override ChipInstance NewInstance() => new Instance(this);

    protected override RegisterFile NewRegisters()
    {
        var r = new List<RegisterInfo> { new(1, "R1", "Main balance"), new(8, "R8", "LFO frequency"), new(9, "R9", "LFO control") };
        string[] n = ["", "", "frequency low", "frequency high", "control, volume", "balance", "DDA level", "noise"];
        for (int c = 0; c < 6; c++)
        {
            for (int k = 2; k <= 7; k++)
                if (k != 7 || c >= 4) r.Add(new(ChannelBase + c * 16 + k, $"{c + 1}:R{k}", $"Wave {c + 1} {n[k]}", k == 6 ? 5 : 8));
            for (int i = 0; i < 32; i++) r.Add(new(WaveBase + c * 32 + i, $"{c + 1}:W{i:D2}", $"Wave {c + 1} sample {i}", 5));
        }
        return new HuRegisters(r);
    }

    /// <summary>The select register and each channel's wave write position, as the chip keeps them.</summary>
    struct Latch
    {
        public int Select;
        public int[] Index;
        public int[] Control;

        public static Latch New() => new() { Index = new int[6], Control = new int[6] };

        /// <summary>Follows a write; returns the channel it is for (-1: none or every channel) and the wave slot it fills (-1: none).</summary>
        public int Take(int reg, byte v, out int waveSlot)
        {
            waveSlot = -1;
            reg &= 0xF;
            if (reg == 0) { Select = v & 7; return -1; }
            if (reg is 1 or 8 or 9 || reg > 9 || Select >= 6) return -1;
            int c = Select;
            if (reg == 4)
            {
                if (((Control[c] & 0x40) != 0 && (v & 0x40) == 0) || (v & 0xC0) == 0x40) Index[c] = 0;
                Control[c] = v;
            }
            if (reg == 6 && (Control[c] & 0xC0) == 0) { waveSlot = Index[c]; Index[c] = (Index[c] + 1) & 31; }
            return c;
        }
    }

    sealed class HuRegisters : RegisterFile
    {
        Latch _latch = Latch.New();

        public HuRegisters(IEnumerable<RegisterInfo> r) : base(r) { }

        public override void Record(int register, byte value)
        {
            int reg = register & 0xF;
            int c = _latch.Take(reg, value, out int slot);
            if (reg is 1 or 8 or 9) { Set(reg, value); return; }
            if (c < 0 || reg < 2) return;
            if (slot >= 0) Set(WaveBase + c * 32 + slot, value & 0x1F);
            else Set(ChannelBase + c * 16 + reg, reg == 6 ? value & 0x1F : value);
        }

        public override IEnumerable<(int Register, byte Value)> Restore()
        {
            for (int g = 0; g < 3; g++) if (ValueOf(new[] { 1, 8, 9 }[g]) is int v and >= 0) yield return (new[] { 1, 8, 9 }[g], (byte)v);
            for (int c = 0; c < 6; c++)
            {
                int Reg(int k) => ValueOf(ChannelBase + c * 16 + k);
                bool any = false;
                for (int k = 2; k <= 7 && !any; k++) any = Reg(k) >= 0;
                for (int i = 0; i < 32 && !any; i++) any = ValueOf(WaveBase + c * 32 + i) >= 0;
                if (!any) continue;
                yield return (0, (byte)c);
                yield return (4, 0x40); // DDA on with the channel off: the wave write position goes back to 0
                yield return (4, 0x00);
                for (int i = 0; i < 32; i++) yield return (6, (byte)Math.Max(0, ValueOf(WaveBase + c * 32 + i)));
                foreach (int k in new[] { 2, 3, 5, 7 }) if (Reg(k) >= 0) yield return (k, (byte)Reg(k));
                if (Reg(4) >= 0) yield return (4, (byte)Reg(4));
                if (Reg(4) >= 0 && (Reg(4) & 0x40) != 0 && Reg(6) >= 0) yield return (6, (byte)Reg(6));
            }
        }

        public override void Clear() { base.Clear(); _latch = Latch.New(); }
    }

    sealed class Instance(HuC6280Chip chip) : ChipInstance
    {
        readonly Psg _psg = new();
        readonly double _clock = chip.ClockHz;
        Latch _latch = Latch.New();
        double _acc;

        public override void Feed(int register, byte value, int keep)
        {
            int c = _latch.Take(register, value, out _);
            if (!Kept(keep, c)) return;
            _psg.Write(register & 0xF, value);
        }

        public override void Sample(out float left, out float right)
        {
            _acc += _clock;
            int clocks = (int)(_acc / Rate);
            _acc -= (double)clocks * Rate;
            if (clocks > 0) _psg.Run(clocks, out left, out right);
            else left = right = 0;
        }
    }
}
