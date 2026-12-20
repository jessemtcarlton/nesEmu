namespace SmsCore;

/// <summary>Which console of the Sega 8-bit family the core runs as. The Mark III is a Master System with
/// <see cref="Sms.Japanese"/> set (the first VDP revision, the FM unit's port).</summary>
public enum SmsModel : byte
{
    /// <summary>SG-1000 / SG-1000 II / SC-3000: TMS9918A video, SN76489 sound, 1 KB of RAM (2 KB on the SC-3000).</summary>
    Sg1000 = 0,
    /// <summary>Master System (and Mark III): the Sega VDP with mode 4, 8 KB of RAM, two pads, Pause on NMI.</summary>
    MasterSystem = 1,
    /// <summary>Game Gear: the Master System with a 160x144 window of the picture, a 12-bit palette, stereo sound and Start.</summary>
    GameGear = 2,
}

/// <summary>The cartridge's banking hardware.</summary>
public enum SmsMapper : byte
{
    /// <summary>Up to 48 KB at 0000h-BFFFh, no banking (SG-1000 games and small Master System games; SG-1000 carts that bring
    /// extra RAM get it here too).</summary>
    None,
    /// <summary>The Sega mapper: FFFCh-FFFFh, 16 KB slots, the first 1 KB fixed, up to 32 KB of battery RAM.</summary>
    Sega,
    /// <summary>Codemasters: bank registers at 0000h / 4000h / 8000h; Ernie Els Golf's 8 KB RAM at A000h.</summary>
    Codemasters,
    /// <summary>Korean: slot 2 selected at A000h.</summary>
    Korean,
    /// <summary>Korean MSX ports: 8 KB banks at 4000h-BFFFh selected at 0000h-0003h.</summary>
    Msx,
    /// <summary>Nemesis: the MSX mapper with the last 8 KB fixed at 0000h.</summary>
    Nemesis,
}
