using NesCore;

namespace GbCore.Mbcs;

/// <summary>
/// A cartridge: ROM, optional RAM, and the memory bank controller that maps them into 0x0000-0x7FFF and 0xA000-0xBFFF
/// (Pan Docs "MBCs"). ROM reads go through two precomputed bank offsets so the common path has no virtual call; writes to the
/// ROM area and RAM accesses are virtual (one call per access, as with the NES mappers).
/// </summary>
public abstract class Mbc
{
    /// <summary>The ROM, padded to a power of two of at least 32 KiB (not part of save states: excluded by <see cref="GameBoy"/>).</summary>
    public readonly byte[] Rom;
    /// <summary>Cartridge RAM (battery-backed when <see cref="HasBattery"/>), never null (empty when there is none). A new cartridge's
    /// RAM holds 0xFF. The SRAM of a real cartridge that never had a battery holds no particular pattern, but all zeros is the one
    /// pattern a plain-sum save checksum accepts (zero data, zero sum): Famista 3 took it for a save, read records without their 0xFF
    /// terminators, ran its string copy through I/O and HRAM and crashed. 0xFF fails the check, so the game formats its save as on a
    /// first boot, and stays deterministic for movies and baselines.</summary>
    public byte[] Ram;
    [NonState] public readonly bool HasBattery;
    /// <summary>The cartridge counts the console's clock (<see cref="MCycle"/> is called every M-cycle): MBC3's clock, the camera.</summary>
    [NonState] internal bool Clocked;
    /// <summary>ROM offset of the bank seen at 0x0000-0x3FFF and at 0x4000-0x7FFF.</summary>
    protected int Bank0Offset, BankXOffset;
    /// <summary>RAM offset of the bank seen at 0xA000-0xBFFF (only meaningful while <see cref="RamEnabled"/>).</summary>
    protected int RamOffset;
    protected bool RamEnabled;
    /// <summary>Number of 16 KiB ROM banks minus one (a mask: the bank count is a power of two).</summary>
    protected readonly int RomBankMask;

    protected Mbc(byte[] rom, int ramSize, bool battery)
    {
        Rom = rom;
        Ram = new byte[ramSize];
        Array.Fill(Ram, (byte)0xFF);
        HasBattery = battery;
        RomBankMask = rom.Length / 0x4000 - 1;
        BankXOffset = 0x4000;
    }

    /// <summary>Builds the mapper for a parsed header. The ROM array is padded here (mirrored, like a smaller chip on a larger bus).</summary>
    public static Mbc Create(byte[] rom, GbCartridgeHeader header)
    {
        var padded = Pad(rom);
        return header.Mapper switch
        {
            GbMapperKind.Mbc1 => new Mbc1(padded, header.RamSize, header.HasBattery, Mbc1.IsMulticart(padded)),
            GbMapperKind.Mbc2 => new Mbc2(padded, header.HasBattery),
            GbMapperKind.Mbc3 => new Mbc3(padded, header.RamSize, header.HasBattery, header.HasRtc),
            GbMapperKind.Mbc5 => new Mbc5(padded, header.RamSize, header.HasBattery, header.HasRumble),
            GbMapperKind.HuC1 => new HuC1(padded, header.RamSize, header.HasBattery),
            GbMapperKind.Mbc7 => new Mbc7(padded, header.HasBattery),
            GbMapperKind.Camera => new PocketCamera(padded, header.RamSize, header.HasBattery),
            _ => new RomOnly(padded, header.RamSize, header.HasBattery),
        };
    }

    /// <summary>The ROM grown to a power of two of at least 32 KiB by repeating it (a 48 KiB file maps like 64 KiB with a mirror).</summary>
    static byte[] Pad(byte[] rom)
    {
        if (rom.Length > 8 << 20) throw new InvalidDataException("Game Boy ROM is larger than 8 MiB");
        int size = 0x8000;
        while (size < rom.Length) size <<= 1;
        if (size == rom.Length) return rom;
        var p = new byte[size];
        for (int i = 0; i < size; i += rom.Length) Array.Copy(rom, 0, p, i, Math.Min(rom.Length, size - i));
        return p;
    }

    /// <summary>The ROM offset the CPU reads at <paramref name="addr"/> now (0x0000-0x7FFF), or -1 elsewhere: the debugger's bank-aware
    /// source lines and symbols.</summary>
    public int RomOffsetOf(ushort addr) => addr < 0x4000 ? Bank0Offset + addr : addr < 0x8000 ? BankXOffset + (addr - 0x4000) : -1;

    /// <summary>The cartridge RAM area answers now (enabled, and there is RAM): strict mode warns about accesses while it does not.</summary>
    public bool RamAnswers => RamEnabled && Ram.Length > 0;


    /// <summary>A read of 0x0000-0x7FFF.</summary>
    public byte ReadRom(ushort addr) => addr < 0x4000 ? Rom[Bank0Offset + addr] : Rom[BankXOffset + (addr - 0x4000)];

    /// <summary>A write to 0x0000-0x7FFF (the MBC's registers).</summary>
    public abstract void WriteRom(ushort addr, byte value);

    /// <summary>A read of 0xA000-0xBFFF. Disabled or missing RAM reads as 0xFF (pulled-up external bus, GBCTR 3.1).</summary>
    public virtual byte ReadRam(ushort addr)
    {
        if (!RamEnabled || Ram.Length == 0) return 0xFF;
        return Ram[(RamOffset + (addr - 0xA000)) & (Ram.Length - 1)];
    }

    /// <summary>The RAM byte currently mapped at 0xA000-0xBFFF, enabled or not (debuggers, achievements); 0xFF with no RAM.</summary>
    public byte PeekRam(ushort addr) => Ram.Length == 0 ? (byte)0xFF : Ram[(RamOffset + (addr - 0xA000)) & (Ram.Length - 1)];

    /// <summary>Changes the RAM byte currently mapped at 0xA000-0xBFFF without going through the MBC.</summary>
    public void PokeRam(ushort addr, byte value)
    {
        if (Ram.Length != 0) Ram[(RamOffset + (addr - 0xA000)) & (Ram.Length - 1)] = value;
    }

    /// <summary>A write to 0xA000-0xBFFF.</summary>
    public virtual void WriteRam(ushort addr, byte value)
    {
        if (!RamEnabled || Ram.Length == 0) return;
        Ram[(RamOffset + (addr - 0xA000)) & (Ram.Length - 1)] = value;
    }

    /// <summary>Power cycle: the MBC registers as at power on (bank 1 at 0x4000, RAM disabled), RAM without a battery back to the
    /// new cartridge's 0xFF (so a power cycle is deterministic for movies), battery RAM and the clock kept. A new cartridge is already
    /// in this state.</summary>
    public virtual void PowerOn()
    {
        if (!HasBattery) Array.Fill(Ram, (byte)0xFF);
        RamEnabled = false;
        Bank0Offset = 0;
        BankXOffset = (1 & RomBankMask) * 0x4000;
        RamOffset = 0;
    }

    /// <summary>One M-cycle of the console (only when <see cref="Clocked"/>): <paramref name="dots"/> 4.194304 MHz clocks, 4 at
    /// normal speed and 2 at double speed; the cartridge's PHI clock ticks once either way.</summary>
    public virtual void MCycle(int dots) { }

    /// <summary>Called once per second of emulated time (RTC carts).</summary>
    public virtual void ClockSecond() { }

    /// <summary>Whether the cartridge's motor is on (MBC5 rumble carts).</summary>
    public virtual bool Rumble => false;

    /// <summary>Banking state is consistent with the ROM and RAM sizes (save-state check: no offset may index outside them).</summary>
    public virtual bool StateIsConsistent() =>
        Bank0Offset >= 0 && Bank0Offset + 0x4000 <= Rom.Length && BankXOffset >= 0 && BankXOffset + 0x4000 <= Rom.Length && RamOffset >= 0
        && (Ram.Length == 0 || (Ram.Length & (Ram.Length - 1)) == 0 || this is Mbc2);

    /// <summary>The bytes a battery save holds (RAM, plus the clock for MBC3+TIMER).</summary>
    public virtual byte[] SaveBattery() => (byte[])Ram.Clone();

    /// <summary>Loads a battery save made by <see cref="SaveBattery"/> (or another emulator's .sav of the same layout).
    /// Shorter files fill what they cover; extra bytes are ignored unless the mapper knows them.</summary>
    public virtual void LoadBattery(ReadOnlySpan<byte> data)
    {
        data[..Math.Min(data.Length, Ram.Length)].CopyTo(Ram);
    }
}
