using NesCore;
using NesCore.Media;

namespace MdCore;

// The Mega Drive's side of the Sega CD: with a disc loaded the add-on is attached (Mcd) and takes the 68000's space below
// 400000h (the boot ROM, the program RAM bank, Word RAM), the RAM cartridge at 400000h-7FFFFFh and the registers at
// A12000h-A1202Fh. The game's "cartridge" is the disc's boot header (its first 512 bytes) so that the title, the serial and the
// regions are read as for a cartridge; its CRC is the disc's identity (CdImage.Id).
public sealed partial class Md
{
    /// <summary>68000 master clocks between the sub CPU's catch-ups (a quarter of a line).</summary>
    const int McdSlice = MdVdp.LineClocks / 4;

    /// <summary>The Sega CD, when a disc is loaded.</summary>
    [field: StateNullable] // DetachMcd takes it away (a Mega CD unit closed in the middle of a session)
    public MegaCd? Mcd { get; private set; }

    /// <summary>The boot ROM for the next disc (null = by <see cref="McdBiosFile.Mode"/>).</summary>
    [NonState] public McdBios? McdBiosOverride;
    /// <summary>The RAM cartridge's size for the next disc (0 = none).</summary>
    [NonState] public int McdCartRamSize;

    /// <summary>The 68000's work RAM (the HLE BIOS loads the IP into it).</summary>
    internal byte[] WorkRam => _ram;

    /// <summary>Loads a Sega CD disc and powers on. Throws <see cref="InvalidDataException"/> when the disc is not a Sega CD game,
    /// <see cref="McdBiosMissingException"/> when the original BIOS is required and missing.</summary>
    public void LoadDisc(CdImage disc, string? fileName = null) =>
        LoadDiscs([disc], [(Path.GetFileNameWithoutExtension(fileName ?? "Disc"), Path.GetFileName(fileName ?? "disc.cue"))], 0, fileName);

    /// <summary>Loads a game of one or more discs (a multi-disc set, in order) with disc <paramref name="first"/> in the drive, and
    /// powers on. The core owns the discs from here (it closes them when another game is loaded). <paramref name="names"/>: each
    /// disc's name for menus and its file name. Throws like <see cref="LoadDisc"/> (the discs are not closed then).</summary>
    public void LoadDiscs(IReadOnlyList<CdImage> discs, IReadOnlyList<(string Name, string FileName)> names, int first, string? fileName)
    {
        ArgumentNullException.ThrowIfNull(discs);
        ArgumentNullException.ThrowIfNull(names);
        if (discs.Count == 0 || names.Count != discs.Count || (uint)first >= (uint)discs.Count) throw new ArgumentException("No disc to load", nameof(discs));
        var disc = discs[first];
        if (!MegaCd.IsSegaCdDisc(disc)) throw new InvalidDataException("This disc is not a Sega CD / Mega-CD game (its first sector has no SEGADISCSYSTEM header).");
        var boot = new byte[CdImage.UserDataSize];
        disc.ReadUser(disc.FirstDataTrack!.Start, boot);
        var head = boot.AsSpan(0, 0x200).ToArray();
        head.AsSpan(0x1B0, 16).Clear(); // a disc has no cartridge save RAM
        var cart = MdCartridge.Parse(head);
        // the security block at the IP's start tells a disc's region better than its header (Snatcher's names only Japan)
        var region = RegionOverride ?? MegaCd.SecurityRegion(disc) ?? MdRegions.Pick(cart.RegionBits, fileName);
        var bios = McdBiosOverride ?? McdBiosFile.ForGame(fileName, region);
        Cart = cart;
        SetupMars(false, null);
        if (Mcd != null && !ReferenceEquals(Mcd.Discs.Count > 0 ? Mcd.Discs[0] : null, discs[0])) Mcd.CloseDiscs();
        Mcd ??= new MegaCd(this);
        Mcd.UseBios(bios);
        Mcd.CartRamSize = McdCartRamSize;
        Mcd.SetupCartRam();
        Mcd.SetDiscs(discs, names, first);
        _rom = [];
        _romCrc = discs[0].Id; // the game: its first disc (a disc swap keeps the game)
        Japanese = region == MdRegion.Japan;
        Pal = region == MdRegion.Europe;
        Vdp.Pal = Pal;
        SetupSave();
        Array.Clear(FrameBuffer);
        (FrameWidth, FrameHeight) = (320, 224);
        ApplyEnhancements(); // Md.Enhance.cs
        PowerOn();
    }

    /// <summary>Takes the Sega CD off and closes its discs' files (the app moved to another console's game).</summary>
    public void CloseDiscs() => DetachMcd();

    void DetachMcd()
    {
        if (Mcd == null) return;
        Mcd.HleDetach();
        Mcd.CloseDiscs();
        Mcd = null;
    }

    /// <summary>Runs the 68000 in slices after each of which the sub CPU catches up.</summary>
    void RunWithMcd(MegaCd mcd, long until)
    {
        while (Cpu.Cycles * 7 < until)
        {
            Run68k(Math.Min(until, Cpu.Cycles * 7 + McdSlice));
            mcd.CatchUp(Now);
        }
    }

    /// <summary>Runs the sound up to master clock <paramref name="t"/> (the sub CPU's PCM register writes are heard from their
    /// time).</summary>
    internal void RunAudioTo(long t) => RunAudio(t);
}
