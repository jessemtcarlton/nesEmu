using System.Globalization;
using MdCore;
using NesCore.ChipStudio;

namespace MusicCore.Studio.Chips;

/// <summary>
/// The YM2612 (<see cref="Ym2612"/>, the Mega Drive core's), clocked at its input clock / 144 per output sample of the chip.
/// Register = part x 100h + address. The key-on register 28h is shown and restored per channel.
/// </summary>
public sealed class Ym2612Chip(double clockHz = Ym2612Chip.NtscClock) : SoundChip(ChipKind.Ym2612, 0, clockHz)
{
    /// <summary>The NTSC Mega Drive's YM2612 clock (Hz).</summary>
    public const double NtscClock = 7670453;
    const int KeyBase = 0x1000;

    public override string Name => "YM2612";
    public override int ChannelCount => 6;
    public override string ChannelName(int channel) => channel == 5 ? "FM 6 / DAC" : "FM " + (channel + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>The channel of key-on code <paramref name="code"/> (28h's low three bits), -1 for the two unused codes.</summary>
    public static int ChannelOfKeyCode(int code) => (code & 7) switch { 0 => 0, 1 => 1, 2 => 2, 4 => 3, 5 => 4, 6 => 5, _ => -1 };

    /// <summary>The key-on code of channel <paramref name="channel"/>.</summary>
    public static int KeyCode(int channel) => channel < 3 ? channel : channel + 1;

    public override int ChannelOfRegister(int register) => Route(register, 0);

    static int Route(int register, byte value)
    {
        int part = register >> 8 & 1, a = register & 0xFF;
        if (part == 0 && a == 0x28) return ChannelOfKeyCode(value);
        if (part == 0 && a is 0x2A or 0x2B) return 5;
        if (a is >= 0x30 and <= 0x9F || a is >= 0xA0 and <= 0xA2 || a is >= 0xA4 and <= 0xA6 || a is >= 0xB0 and <= 0xB2 || a is >= 0xB4 and <= 0xB6)
            return (a & 3) == 3 ? -2 : part * 3 + (a & 3);
        if (part == 0 && a is >= 0xA8 and <= 0xAE) return 2; // channel 3's per-operator frequencies
        return -1;
    }

    protected override ChipInstance NewInstance() => new Instance(this);

    protected override RegisterFile NewRegisters()
    {
        var r = new List<RegisterInfo>();
        string[] op = ["DT, MUL", "TL", "RS, AR", "AM, D1R", "D2R", "SL, RR", "SSG-EG"];
        void A(int id, string name) => r.Add(new(id, (id >> 8).ToString(CultureInfo.InvariantCulture) + ":" + (id & 0xFF).ToString("X2", CultureInfo.InvariantCulture), name));
        A(0x22, "LFO"); A(0x24, "Timer A high"); A(0x25, "Timer A low"); A(0x26, "Timer B"); A(0x27, "Channel 3 mode, timers");
        A(0x2A, "DAC data"); A(0x2B, "DAC enable");
        for (int ch = 0; ch < 6; ch++) r.Add(new(KeyBase + ch, "28h/" + (ch + 1).ToString(CultureInfo.InvariantCulture), $"FM {ch + 1} key on"));
        for (int part = 0; part < 2; part++)
            for (int c = 0; c < 3; c++)
            {
                int ch = part * 3 + c;
                for (int g = 0; g < 7; g++)
                    for (int o = 0; o < 4; o++)
                        A(part << 8 | (0x30 + g * 0x10 + o * 4 + c), $"FM {ch + 1} op {new[] { 1, 3, 2, 4 }[o]} {op[g]}");
                A(part << 8 | (0xA4 + c), $"FM {ch + 1} block, F-number high");
                A(part << 8 | (0xA0 + c), $"FM {ch + 1} F-number low");
                A(part << 8 | (0xB0 + c), $"FM {ch + 1} feedback, algorithm");
                A(part << 8 | (0xB4 + c), $"FM {ch + 1} pan, AMS, FMS");
            }
        for (int i = 0; i < 3; i++) { A(0xAC + i, $"FM 3 op {i + 1} block, F-number high"); A(0xA8 + i, $"FM 3 op {i + 1} F-number low"); }
        return new YmRegisters(r);
    }

    sealed class YmRegisters(IEnumerable<RegisterInfo> r) : RegisterFile(r)
    {
        public override void Record(int register, byte value)
        {
            if (register == 0x28) { int ch = ChannelOfKeyCode(value); if (ch >= 0) Set(KeyBase + ch, value); return; }
            Set(register, value);
        }

        public override IEnumerable<(int Register, byte Value)> Restore()
        {
            foreach (int i in WrittenInOrder())
            {
                int id = Info(i).Id;
                yield return (id >= KeyBase ? 0x28 : id, (byte)Value(i));
            }
        }
    }

    sealed class Instance(Ym2612Chip chip) : ChipInstance
    {
        readonly Ym2612 _ym = new() { Ladder = false };
        readonly double _step = chip.ClockHz / 144 / Rate;
        double _acc;
        float _l, _r;

        public override void Feed(int register, byte value, int keep)
        {
            int ch = Route(register, value);
            if (ch == -2 || !Kept(keep, ch)) return;
            int part = register >> 8 & 1;
            _ym.WriteAddress(part, (byte)register);
            _ym.WriteData(part, value);
        }

        public override void Sample(out float left, out float right)
        {
            _acc += _step;
            while (_acc >= 1) { _acc -= 1; _ym.Clock(); _l = _ym.Left / 32768f; _r = _ym.Right / 32768f; }
            left = _l; right = _r;
        }
    }
}
