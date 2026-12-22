using System.Text;
using NesCore;

namespace SnesCore;

/// <summary>
/// The Sufami Turbo adapter (fullsnes "SNES Cart Sufami Turbo"): a BIOS ROM in banks 00-1F, the mini-cartridge in slot A
/// (ROM in banks 20-3F, SRAM in 60-63) that is played, and an optional second one in slot B (ROM 40-5F, SRAM 70-73) that
/// games can read ("linking"). Everything mirrors into banks 80-FF. The BIOS is either the user's original image or
/// <see cref="SufamiBios"/>, BeamRacer's own replacement.
/// </summary>
public sealed class SufamiTurboBoard : SnesBoard
{
    /// <summary>Size of the adapter's BIOS ROM.</summary>
    public const int BiosSize = 0x40000;

    [NonState] internal byte[] Bios;
    [NonState] internal bool BuiltInBios;
    [NonState] internal readonly byte[] RomA;
    [NonState] internal readonly byte[] RomB;
    /// <summary>Slot A's SRAM (the game's battery file; the same array as the console's cartridge RAM).</summary>
    internal readonly byte[] SramA;
    /// <summary>Slot B's SRAM (the second game's battery file).</summary>
    internal readonly byte[] SramB;
    /// <summary>The BIOS the state was made with (<see cref="NesCore.Systems.IBiosCore.BiosId"/>).</summary>
    internal uint BiosId;

    internal SufamiTurboBoard(byte[] bios, bool builtIn, uint biosId, byte[] romA, byte[] sramA, byte[] romB, byte[] sramB)
    {
        Bios = bios; BuiltInBios = builtIn; BiosId = biosId;
        RomA = romA; SramA = sramA; RomB = romB; SramB = sramB;
    }

    /// <summary>The 14-byte ID every game starts with.</summary>
    internal static ReadOnlySpan<byte> GameId => "BANDAI SFC-ADX"u8;
    /// <summary>The ID of a used SRAM page (fullsnes "Sufami Turbo SRAM File Header").</summary>
    internal static ReadOnlySpan<byte> SramId => "SFC-ADX BACKUP"u8;

    /// <summary>A mini-cartridge image: starts with the game ID and is not the adapter's BIOS.</summary>
    public static bool IsGame(byte[] rom) =>
        rom.Length >= 0x40 && rom.AsSpan(0, 14).SequenceEqual(GameId) && !IsBios(rom);

    /// <summary>The adapter's BIOS (its header title at 7FC0h; the copier header removed already).</summary>
    public static bool IsBios(byte[] rom) =>
        rom.Length >= 0x8000 && rom.AsSpan(0x7FC0, 19).SequenceEqual("ADD-ON BASE CASSETE"u8);

    /// <summary>The game's SRAM size from its header (37h: 2 KiB units, 128 KiB at most).</summary>
    internal static int SramSize(byte[] rom) => rom.Length < 0x40 ? 0 : Math.Min(rom[0x37], (byte)64) * 0x800;

    /// <summary>The title in the game's header (10h, 14 bytes; Japanese half-width kana shown as '?').</summary>
    public static string Title(byte[] rom)
    {
        var sb = new StringBuilder(14);
        for (int i = 0x10; i < 0x1E && i < rom.Length; i++) sb.Append(rom[i] is >= 0x20 and < 0x7F ? (char)rom[i] : '?');
        return sb.ToString().Trim();
    }

    static byte Mirror(byte[] a, int offset) => a.Length == 0 ? (byte)0 : a[offset % a.Length];

    public override byte Read(uint address, byte openBus)
    {
        int bank = (int)(address >> 16) & 0x7F, a = (int)(address & 0xFFFF);
        if (a >= 0x8000)
        {
            int off = a - 0x8000;
            switch (bank >> 5)
            {
                case 0: return Bios[((bank & 0x1F) * 0x8000 + off) % Bios.Length];
                case 1: return RomA.Length == 0 ? openBus : Mirror(RomA, (bank & 0x1F) * 0x8000 + off);
                case 2: return RomB.Length == 0 ? openBus : Mirror(RomB, (bank & 0x1F) * 0x8000 + off);
            }
        }
        if (SramAt(bank, a) is { } s) return s.Ram[s.Offset];
        return openBus;
    }

    /// <summary>SRAM A at 60-63:8000-FFFF, SRAM B at 70-73:8000-FFFF (some games use 70:0000-7FFF too, fullsnes "Memory
    /// Notes"), mirrored inside each slot's size.</summary>
    (byte[] Ram, int Offset)? SramAt(int bank, int a)
    {
        byte[] ram;
        if (bank is >= 0x60 and <= 0x63) ram = SramA;
        else if (bank is >= 0x70 and <= 0x73) ram = SramB;
        else return null;
        if (ram.Length == 0) return null;
        int off = a >= 0x8000 ? (bank & 3) * 0x8000 + (a - 0x8000) : (bank & 3) * 0x8000 + a;
        return (ram, off % ram.Length);
    }

    public override void Write(uint address, byte value)
    {
        if (SramAt((int)(address >> 16) & 0x7F, (int)(address & 0xFFFF)) is { } s) s.Ram[s.Offset] = value;
    }

    public override void Poke(uint address, byte value) => Write(address, value);

    public override byte[]? SecondBattery => SramB.Length > 0 ? SramB : null;

    internal override void Trap(Snes snes, uint address)
    {
        if (!BuiltInBios || ((address >> 16) & 0x60) != 0 || (address & 0x8000) == 0) return; // only from the built-in BIOS
        SufamiBios.Trap(snes, this, Bios[(int)(address & 0x7FFF)]);
    }

    /// <summary>The 24-bit address of a 2 KiB SRAM page of a slot (16 pages per 32 KiB bank, from 60:8000 / 70:8000).</summary>
    internal static uint PageAddress(int slot, int page) =>
        (uint)((slot == 0 ? 0x60 : 0x70) + (page >> 4)) << 16 | (uint)(0x8000 + (page & 15) * 0x800);
}
