using NesCore;
using NesCore.Systems;

namespace SnesCore;

/// <summary>The Sufami Turbo and Satellaview: games that run through a BIOS cartridge (<see cref="SnesBoard"/>), and the BIOS's
/// identity for states, movies and netplay (<see cref="IBiosCore"/>; null for a plain cartridge).</summary>
public sealed partial class Snes : IBiosCore
{
    /// <summary>The add-on board in front of the game, or null for a plain cartridge.</summary>
    public SnesBoard? Board;

    /// <summary>A Sufami Turbo game for slot B (the host's choice, read by <see cref="Load"/>), or null for an empty slot.</summary>
    [NonState] public byte[]? SufamiSlotB;

    /// <summary>The original BIOS image the next add-on game runs on (the host's choice, read by <see cref="Load"/>), or null
    /// for BeamRacer's built-in one.</summary>
    [NonState] public byte[]? AddOnBios;

    /// <summary>The BIOS image the running add-on game uses (0 = built-in, else its CRC32).</summary>
    [NonState] uint _activeBios;

    /// <summary>The add-on the loaded game runs on.</summary>
    public SnesAddOn AddOn => Board switch { SufamiTurboBoard => SnesAddOn.SufamiTurbo, SatellaviewBoard => SnesAddOn.Satellaview, _ => SnesAddOn.None };

    /// <summary>Work RAM, for the built-in BIOSes.</summary>
    internal byte[] Wram => _wram;

    /// <summary>Loads a Sufami Turbo or Satellaview image; false (nothing changed) for any other file.</summary>
    bool LoadAddOn(byte[] file)
    {
        byte[] rom = (file.Length & 0x3FF) == 0x200 ? file.AsSpan(0x200).ToArray() : file;
        var kind = SnesAddOnBios.Detect(rom);
        if (kind == SnesAddOn.None) return false;
        SnesBoard board;
        SnesCartridge cart;
        uint crc = Crc32(file);
        if (kind == SnesAddOn.SufamiTurbo)
        {
            if (SufamiTurboBoard.IsBios(rom))
            {
                // an image of the BIOS with a game behind it (banks 20h-3Fh of a LoROM file, fullsnes "Sufami Turbo ROM Images")
                if (rom.Length > 0x100000 && SufamiTurboBoard.IsGame(rom[0x100000..])) rom = rom[0x100000..];
                else throw new InvalidDataException("This is the Sufami Turbo BIOS itself: open a Sufami Turbo game (.st) instead");
            }
            var slotB = SufamiSlotB is { } b && SufamiTurboBoard.IsGame(b) ? b : [];
            if (slotB.Length > 0) crc = Crc32([.. file, .. slotB]);
            var (bios, builtIn, id) = Pick(AddOnBios, SufamiBios.BuiltInImage);
            var sramA = new byte[SufamiTurboBoard.SramSize(rom)];
            var sramB = new byte[SufamiTurboBoard.SramSize(slotB)];
            cart = new SnesCartridge(rom, SufamiTurboBoard.Title(rom), sramA, sramA.Length > 0);
            board = new SufamiTurboBoard(bios, builtIn, id, rom, sramA, slotB, sramB);
            Array.Fill(sramB, (byte)0xFF);
        }
        else
        {
            int h = SatellaviewBoard.HeaderOffset(rom);
            var (bios, builtIn, id) = Pick(AddOnBios, SatellaviewBios.BuiltInImage);
            if (builtIn && SatellaviewBoard.IsTokenProgram(rom, h))
                throw new InvalidDataException("This Satellaview file is a program for the BS-X BIOS's own interpreter: it runs only on the original BS-X BIOS");
            var sram = new byte[SatellaviewBoard.SramSize];
            cart = new SnesCartridge(rom, SatellaviewBoard.Title(rom, h), sram, true);
            board = new SatellaviewBoard(bios, builtIn, id, rom, sram);
        }
        Cart = cart;
        Board = board;
        Coprocessor = null;
        _activeBios = board is SufamiTurboBoard st ? st.BiosId : ((SatellaviewBoard)board).BiosId;
        Cpu.WdmHook = a => Board?.Trap(this, a);
        _sram = cart.Sram;
        Pal = RegionOverride ?? false; // both add-ons were sold in Japan only
        _romCrc = crc;
        if (_sram.Length > 0) Array.Fill(_sram, (byte)0xFF);
        ApplyEnhancements(); // Snes.Enhance.cs
        PowerOn();
        return true;
    }

    static (byte[] Image, bool BuiltIn, uint Id) Pick(byte[]? original, byte[] builtIn) =>
        original == null ? (builtIn, true, BiosIds.BuiltIn) : (original, false, Crc32(original));

    // ---------------------------------------------------------------- BIOS identity (IBiosCore)

    /// <summary>0 = the built-in BIOS, else the CRC32 of the user's original; null for a plain cartridge.</summary>
    public uint? BiosId => Board == null ? null : _activeBios;

    public bool UseBios(uint id)
    {
        if (Board == null) return false;
        if (_activeBios == id) return true;
        byte[]? image = null;
        if (id != BiosIds.BuiltIn)
        {
            image = SnesAddOnBios.Find(AddOn, null);
            if (image == null || Crc32(image) != id) return false;
        }
        SetBios(image);
        return true;
    }

    /// <summary>Switches the running add-on game to an original image (null: the built-in one).</summary>
    void SetBios(byte[]? image)
    {
        switch (Board)
        {
            case SufamiTurboBoard st:
                (st.Bios, st.BuiltInBios, st.BiosId) = Pick(image, SufamiBios.BuiltInImage);
                _activeBios = st.BiosId;
                break;
            case SatellaviewBoard bs:
                (bs.Bios, bs.BuiltInBios, bs.BiosId) = Pick(image, SatellaviewBios.BuiltInImage);
                _activeBios = bs.BiosId;
                break;
        }
    }

    /// <summary>After a full state load: the state names its BIOS (the board's saved id); the game goes on with that one, or the
    /// load is refused when it is not available here.</summary>
    void AddOnStateLoaded()
    {
        if (Board == null) return;
        Board.AfterStateLoad();
        uint want = Board is SufamiTurboBoard st ? st.BiosId : ((SatellaviewBoard)Board).BiosId;
        if (want == _activeBios) return;
        if (!UseBios(want)) throw new InvalidDataException(BiosIds.Missing(ConsoleSystem.SuperNes, want, "save state"));
    }

    /// <summary>Slot B's SRAM (the second game's battery file), or null.</summary>
    public byte[]? SecondBattery => Board?.SecondBattery;
}
