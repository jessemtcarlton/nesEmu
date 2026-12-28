using AtariCore;
using CommodoreCore;
using GbCore;
using MdCore;
using MusicCore.Studio.Chips;
using MsxCore;
using NesCore;
using NesCore.ChipStudio;
using NesCore.Mappers;
using NesCore.Nsf;
using NesCore.Systems;
using PceCore;
using SmsCore;
using SnesCore;

namespace MusicCore.Studio;

/// <summary>
/// A sound chip inside a running core, as the chip debugger reaches it: which chip, its clock, the core's clock that times its
/// writes, how to attach a listener to the chip class's <c>WriteSink</c>, and how a write's address becomes the chip's register
/// number (the NES offers every CPU write: only the sound registers are kept).
/// </summary>
public sealed class LiveChip
{
    /// <summary>Which chip.</summary>
    public required ChipKind Kind { get; init; }
    /// <summary>The chip's options (the NES board's expansion chip).</summary>
    public int Variant { get; init; }
    /// <summary>"Mega Drive YM2612".</summary>
    public required string Name { get; init; }
    /// <summary>The chip's clock (Hz).</summary>
    public required double ClockHz { get; init; }
    /// <summary>What a tick of <see cref="Now"/> is (Hz).</summary>
    public required double TickHz { get; init; }
    /// <summary>The core's time now, in ticks.</summary>
    public required Func<long> Now { get; init; }
    /// <summary>Attaches a listener to the chip (null detaches).</summary>
    public required Action<IChipWriteSink?> Attach { get; init; }
    /// <summary>A write's address as the chip's register, or -1 to leave it out. Null: every write as it comes.</summary>
    public Func<int, int>? Register { get; init; }
    /// <summary>Puts what can be read back from the chip now into a register file (the S-DSP's registers and sound RAM). Null: nothing
    /// can be read, and the register file holds only the writes seen since the debugger attached.</summary>
    public Action<RegisterFile>? Seed { get; init; }
}

/// <summary>The sound chips of a running core.</summary>
public static class LiveChips
{
    /// <summary>The chips <paramref name="core"/> has that the chip debugger knows; empty for any other core.</summary>
    public static List<LiveChip> Find(IConsoleCore? core)
    {
        var r = new List<LiveChip>();
        switch (core)
        {
            case Nes nes when nes.IsLoaded:
                r.Add(NesChip(nes));
                break;
            case GameBoy gb:
                r.Add(new LiveChip
                {
                    Kind = ChipKind.GbApu, Name = "Game Boy APU", ClockHz = GbApuChip.DotClock, TickHz = GbApuChip.DotClock,
                    Now = () => gb.ChipClockDots, Attach = s => gb.Apu.WriteSink = s,
                });
                break;
            case Sms sms:
                r.Add(new LiveChip
                {
                    Kind = ChipKind.Sn76489, Name = "SN76489", ClockHz = sms.Pal ? Sms.PalClock : Sms.NtscClock, TickHz = sms.Pal ? Sms.PalClock : Sms.NtscClock,
                    Now = () => sms.Cpu.Cycles, Attach = s => sms.Psg.WriteSink = s,
                });
                break;
            case Md md:
            {
                double master = md.Pal ? Md.PalMaster : Md.NtscMaster;
                r.Add(new LiveChip
                {
                    Kind = ChipKind.Ym2612, Name = "YM2612", ClockHz = master / 7, TickHz = master / 7,
                    Now = () => md.Cpu.Cycles, Attach = s => md.Ym.WriteSink = s,
                });
                r.Add(new LiveChip
                {
                    Kind = ChipKind.Sn76489, Name = "SN76489 (PSG)", ClockHz = master / 15, TickHz = master / 7,
                    Now = () => md.Cpu.Cycles, Attach = s => md.Psg.WriteSink = s,
                });
                break;
            }
            case Pce pce:
                r.Add(new LiveChip
                {
                    Kind = ChipKind.HuC6280, Name = "HuC6280 PSG", ClockHz = HuC6280Chip.PsgClock, TickHz = Pce.MasterClock,
                    Now = () => pce.ChipClock, Attach = s => pce.Psg.WriteSink = s,
                });
                break;
            case Snes snes:
                r.Add(new LiveChip
                {
                    Kind = ChipKind.SDsp, Name = "S-DSP", ClockHz = SDspChip.SmpClock, TickHz = SDspChip.SmpClock,
                    Now = () => snes.Apu.Cycles, Attach = s => snes.Apu.Dsp.WriteSink = s,
                    Seed = f =>
                    {
                        for (int a = 0; a < 0x10000; a++) f.Record(SDspChip.RamBase + a, snes.Apu.Ram[a]);
                        for (int a = 0; a < 0x80; a++) f.Record(a, snes.Apu.Dsp.Read(a));
                    },
                });
                break;
            case Msx msx:
                r.Add(new LiveChip
                {
                    Kind = ChipKind.Ay8910, Name = "AY-3-8910", ClockHz = Ay8910Chip.MsxClock, TickHz = Ay8910Chip.MsxClock * 2,
                    Now = () => msx.Cpu.Cycles, Attach = s => msx.Psg.WriteSink = s,
                    Seed = f => { for (int a = 0; a < 14; a++) f.Record(a, msx.Psg.Regs[a]); },
                });
                break;
            case C64 c64:
                r.Add(new LiveChip
                {
                    Kind = ChipKind.Sid, Variant = c64.Sid.Model == SidModel.Mos8580 ? 1 : 0, Name = c64.Sid.Model == SidModel.Mos8580 ? "SID 8580" : "SID 6581",
                    ClockHz = c64.Sid.ClockRate, TickHz = c64.Sid.ClockRate, Now = () => c64.Cpu.Cycles, Attach = s => c64.Sid.WriteSink = s,
                    Seed = f => { for (int a = 0; a < 25; a++) f.Record(a, c64.Sid.Peek(a)); },
                });
                break;
            case AnticMachine a8:
                r.Add(new LiveChip
                {
                    Kind = ChipKind.Pokey, Name = "POKEY", ClockHz = PokeyChip.NtscClock, TickHz = PokeyChip.NtscClock,
                    Now = () => a8.Cpu.Cycles, Attach = s => a8.Pokey.WriteSink = s,
                    Register = reg => reg is 0x0A or 0x0B or 0x0D or 0x0E ? -1 : reg,
                    Seed = f =>
                    {
                        for (int c = 0; c < 4; c++) { f.Record(c * 2, a8.Pokey.Audf[c]); f.Record(c * 2 + 1, a8.Pokey.Audc[c]); }
                        f.Record(8, a8.Pokey.Audctl);
                        f.Record(15, a8.Pokey.Skctl);
                    },
                });
                break;
        }
        return r;
    }

    /// <summary>The NES's sound chips: the 2A03 and the board's expansion chip, from the CPU writes to their registers.</summary>
    static LiveChip NesChip(Nes nes)
    {
        var chips = nes.Mapper switch
        {
            MapperVrc6 => NsfChips.Vrc6,
            Mapper005 => NsfChips.Mmc5,
            Mapper019 => NsfChips.N163,
            Mapper069 => NsfChips.Sunsoft5B,
            FdsMapper => NsfChips.Fds,
            NsfMapper n => n.Nsf.Chips,
            _ => NsfChips.None,
        };
        int variant = (int)chips & Apu2A03Chip.ExpansionMask;
        bool vrc6b = chips == NsfChips.Vrc6 && nes.Cart?.MapperNumber == 26;
        double clock = nes.Region == Region.Pal ? 1662607 : nes.Region == Region.Dendy ? 1773448 : Apu2A03Chip.NtscClock;
        return new LiveChip
        {
            Kind = ChipKind.Apu2A03, Variant = variant, Name = Apu2A03Chip.NameOf(variant), ClockHz = clock, TickHz = clock,
            Now = () => nes.CycleCount, Attach = s => nes.SoundWriteSink = s,
            Register = a => NesRegister(a, variant, vrc6b),
        };
    }

    /// <summary>A CPU write's address as a 2A03 register (the expansion chips' registers in their canonical place), -1 for anything else.</summary>
    public static int NesRegister(int a, int variant, bool vrc6b = false)
    {
        if (a is >= 0x4000 and <= 0x4013 or 0x4015 or 0x4017) return a;
        if ((variant & (int)NsfChips.Fds) != 0 && a is >= 0x4040 and <= 0x408A) return a;
        if ((variant & (int)NsfChips.Mmc5) != 0 && a is >= 0x5000 and <= 0x5015) return a;
        if ((variant & (int)NsfChips.Vrc6) != 0 && a is >= 0x9000 and <= 0xBFFF)
        {
            int r = a & 0xF003;
            if (vrc6b) r = (r & 0xF000) | (r & 1) << 1 | (r >> 1 & 1); // VRC6b (mapper 26) has A0 and A1 swapped
            return (r & 0xFFF) == 3 && r != 0x9003 ? -1 : r;
        }
        if ((variant & (int)NsfChips.N163) != 0 && a is >= 0x4800 and <= 0x4FFF) return 0x4800;
        if ((variant & (int)NsfChips.N163) != 0 && a >= 0xF800) return 0xF800;
        if ((variant & (int)NsfChips.Sunsoft5B) != 0 && a is >= 0xC000 and <= 0xDFFF) return 0xC000;
        if ((variant & (int)NsfChips.Sunsoft5B) != 0 && a >= 0xE000) return 0xE000;
        return -1;
    }
}
