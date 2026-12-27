using NesCore;
using NesCore.Media;

namespace PceCore;

// A CD-ROM² game: the disc in the CD unit and BeamRacer's System Card in the HuCard slot (the card is what the console runs from
// at power on, as with the real System Card; its RAM and the unit's are in PceCd).
public sealed partial class Pce
{
    /// <summary>The CD unit for the next disc: a Super System Card (3.0: 192 KB more) and an Arcade Card (2 MB). Both on by
    /// default; a 2.x card is what games made for it saw.</summary>
    [NonState] public bool CdSuperCard = true, CdArcadeCard = true;

    /// <summary>
    /// Loads a CD-ROM² disc (the console takes ownership of <paramref name="disc"/> and closes it with the next game) and powers
    /// on. <paramref name="regionName"/> picks the console's region as for a HuCard. Throws <see cref="InvalidDataException"/> for a
    /// disc without a data track (a music CD); the running game is then untouched.
    /// </summary>
    public void LoadCd(CdImage disc, string? regionName = null)
    {
        ArgumentNullException.ThrowIfNull(disc);
        if (disc.FirstDataTrack == null) throw new InvalidDataException($"{disc.Name} has no data track: it is not a PC Engine CD-ROM² disc.");
        var cart = PceCartridge.Load(SystemCard.Card(), false);
        var old = Cd;
        _cart = cart;
        _rom = cart.Rom;
        _romCrc = disc.Id;
        SuperGrafx = false;
        _ram = new byte[0x2000];
        _cardRam = [];
        Array.Clear(_bram);
        _bramUsed = false;
        TurboGrafx = TurboGrafxOverride ?? IsExportName(regionName);
        Cd = new PceCd(this, disc, CdSuperCard, CdArcadeCard);
        if (old != null && !ReferenceEquals(old.Disc, disc)) old.Disc.Dispose();
        _memory = null;
        ApplyEnhancements();
        PowerOn();
    }

    /// <summary>Closes the disc (with the next HuCard, or when the host closes the game).</summary>
    public void CloseCd()
    {
        if (Cd == null) return;
        Cd.Disc.Dispose();
        Cd = null;
        _memory = null;
    }

    partial void RemapCd() => Cd?.Map(_readMap, _readOff, _writeMap, _writeOff);
}
