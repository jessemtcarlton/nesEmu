using Mos6502Core;
using NesCore;

namespace CommodoreCore;

/// <summary>
/// The Commodore 1541 disk drive itself, for users who own its ROM: its own NMOS 6502 at 1 MHz with 2 KB of RAM, the 16 KB DOS
/// ROM (run as a black box), VIA 1 on the serial bus and VIA 2 on the disk mechanism (Drive1541.Disk.cs: stepper, motor, the GCR
/// read / write head and its SYNC and byte-ready logic). Everything a fast loader or copy protection does to a real drive works,
/// because the drive's own code runs. Memory map and port wiring from the 1541 service manual and its schematics, and the
/// documented 1541 memory map (docs/cleanroom/COMMODORE-DRIVE.md):
/// <list type="bullet">
/// <item>0000h-07FFh RAM; 1800h-180Fh VIA 1; 1C00h-1C0Fh VIA 2; C000h-FFFFh ROM. The decoding is partial: A13-A14 are not decoded
/// (0000h-1FFFh repeats up to 7FFFh), RAM repeats every 2 KB below 1800h, each VIA every 16 bytes in its 1 KB, the ROM at 8000h.</item>
/// <item>VIA 1 port B: PB0 DATA in, PB1 DATA out, PB2 CLK in, PB3 CLK out, PB4 ATN acknowledge (ATNA), PB5-6 the device number
/// jumpers (device 8 + the value), PB7 ATN in; CA1 = ATN in. The inputs read 1 when the line is low and an output bit of 1 pulls
/// its line low (7406 inverters). The ATN hardware acknowledge: DATA is also pulled while (ATN low) XOR ATNA, so a drive answers
/// ATN at once, before its code runs.</item>
/// <item>VIA 2: PB0-1 stepper phase, PB2 motor, PB3 LED, PB4 write protect sense (0 = protected), PB5-6 bit rate, PB7 SYNC (0 =
/// sync); PA the GCR byte; CA1 byte ready (also on the CPU's SO pin while CA2, SOE, is high); CB2 the head's mode (0 = write).</item>
/// </list>
/// <para>Timing: <see cref="Run"/> runs whole instructions until the given drive cycles are used up and carries the overshoot to
/// the next call, so the machine calls it with its fractional accumulator (the C64 runs at 0.985 / 1.023 MHz, the drive at 1.000)
/// as often as it can, ideally once per computer instruction: every bus access of the drive's CPU is one drive cycle, in which the
/// VIAs count and the disk turns.</para>
/// </summary>
public sealed partial class Drive1541 : IMos6502Bus
{
    /// <summary>The drive's CPU.</summary>
    public readonly Mos6502 Cpu;
    /// <summary>VIA 1 (serial bus) and VIA 2 (disk).</summary>
    public readonly Via6522 Via1 = new(), Via2 = new();
    readonly byte[] _ram = new byte[2048];
    [NonState] readonly byte[] _rom;

    [NonState] IecBus? _bus;
    int _slot = -1;
    int _budget;

    /// <param name="rom16k">The DOS ROM: 16 KB for C000h-FFFFh (on the 1541 two 8 KB chips, the C000h one first).</param>
    /// <param name="deviceNumber">8 to 11 (the jumpers).</param>
    public Drive1541(byte[] rom16k, int deviceNumber = 8)
    {
        ArgumentNullException.ThrowIfNull(rom16k);
        if (rom16k.Length != 0x4000) throw new InvalidDataException($"A 1541 ROM is 16384 bytes (C000h-FFFFh); this one has {rom16k.Length}");
        if (deviceNumber is < 8 or > 11) throw new ArgumentOutOfRangeException(nameof(deviceNumber));
        _rom = (byte[])rom16k.Clone();
        DeviceNumber = deviceNumber;
        Cpu = new Mos6502(this);
        PowerOn();
    }

    /// <summary>The device number (8-11).</summary>
    public int DeviceNumber { get; }

    /// <summary>The red activity light.</summary>
    public bool LedOn => (Via2Out & 0x08) != 0;
    /// <summary>The spindle motor runs.</summary>
    public bool MotorOn => (Via2Out & 0x04) != 0;

    /// <summary>Connects the drive to the bus (once).</summary>
    public void Attach(IecBus bus)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _slot = bus.Attach();
    }

    /// <summary>Power on: RAM cleared, chips and CPU reset, the head at track 18.</summary>
    public void PowerOn()
    {
        Array.Clear(_ram);
        _halfTrack = 36;
        LoadTrack();
        Reset();
    }

    /// <summary>The reset line (the computer's reset reaches the drive through the serial cable).</summary>
    public void Reset()
    {
        Via1.Reset(); Via2.Reset();
        Cpu.Reset();
        _budget = 0;
        Via1.PortBIn = 0xFF; Via2.PortBIn = 0xFF;
        Via2.CA1 = true; // BYTE READY idles high
        _byteReadyLow = false;
        _bus?.SetDevice(_slot, false, false);
    }

    /// <summary>Runs the drive for <paramref name="cycles"/> drive cycles (1 MHz); an instruction that goes past the end is
    /// finished and its extra cycles are taken from the next call.</summary>
    public void Run(int cycles)
    {
        _budget += cycles;
        while (_budget > 0) _budget -= Cpu.Step();
    }

    // ---------------------------------------------------------------- the bus of the drive's CPU: one call = one cycle

    byte IMos6502Bus.Read(ushort address)
    {
        SerialIn();
        byte v;
        if (address >= 0x8000) v = _rom[address & 0x3FFF];
        else
        {
            int a = address & 0x1FFF;
            v = a < 0x1800 ? _ram[a & 0x7FF] : (a & 0x400) == 0 ? Via1.Read(a) : Via2.Read(a);
        }
        EndCycle();
        return v;
    }

    void IMos6502Bus.Write(ushort address, byte value)
    {
        SerialIn();
        if (address < 0x8000)
        {
            int a = address & 0x1FFF;
            if (a < 0x1800) _ram[a & 0x7FF] = value;
            else if ((a & 0x400) == 0) Via1.Write(a, value);
            else Via2.Write(a, value);
        }
        EndCycle();
    }

    /// <summary>Port B pins as driven by the VIA (inputs float high).</summary>
    static byte PinsOut(Via6522 v) => (byte)((v.Orb & v.Ddrb) | ~v.Ddrb);
    byte Via2Out => PinsOut(Via2);

    /// <summary>The serial lines into VIA 1 (inverted: 1 = the line is low) and the device number jumpers.</summary>
    void SerialIn()
    {
        if (_bus is not { } bus) return;
        bool atn = bus.AtnLow;
        Via1.PortBIn = (byte)((bus.DataLow ? 0x01 : 0) | (bus.ClkLow ? 0x04 : 0) | (DeviceNumber - 8) << 5 | (atn ? 0x80 : 0) | 0x1A);
        Via1.SetCA1(atn);
    }

    /// <summary>The end of a cycle: the VIAs count, the disk turns, the serial outputs and the IRQ line follow.</summary>
    void EndCycle()
    {
        Via1.Tick();
        Via2.Tick();
        DiskCycle();
        if (_bus is { } bus)
        {
            byte pb = PinsOut(Via1);
            bool atnLow = bus.AtnLow, atna = (pb & 0x10) != 0;
            bus.SetDevice(_slot, (pb & 0x08) != 0, (pb & 0x02) != 0 || atnLow != atna);
        }
        Cpu.IrqLine = Via1.Irq || Via2.Irq;
    }
}
