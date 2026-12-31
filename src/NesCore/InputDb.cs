namespace NesCore;

/// <summary>Picks controller devices for a ROM: NES 2.0 header byte 15 first, then a small list of well-known titles (by file name) for iNES 1.0 dumps.</summary>
public static class InputDb
{
    static readonly string[] Zapper =
    {
        "duck hunt", "hogan's alley", "hogans alley", "wild gunman", "gumshoe", "operation wolf", "freedom force", "gotcha", "mechanized attack",
        "barker bill", "shooting range", "laser invasion", "to the earth", "chiller", "baby boomer",
    };
    static readonly string[] PowerPad =
    {
        "world class track meet", "stadium events", "dance aerobics", "athletic world", "short order", "street cop", "super team games",
        "dance dance revolution", "aerobics studio", "family trainer",
    };
    static readonly string[] FourScoreNames =
    {
        "gauntlet ii", "super spike v'ball", "nintendo world cup", "r.c. pro-am ii", "bomberman ii", "smash t.v.", "swords and serpents", "kings of the beach",
        "harlem globetrotters", "danny sullivan", "greg norman", "monster truck rally", "m.u.l.e", "nes play action football", "roundball", "super off road",
        "top players' tennis", "super jeopardy", "four players' tennis", "nintendo world cup",
    };
    static readonly string[] Vaus = { "arkanoid" };
    /// <summary>PRG+CHR CRC32 of the Family BASIC cartridges (v2.0a, v2.1a, v3.0): their iNES headers don't name the keyboard.</summary>
    static readonly uint[] FamilyBasicCrcs = { 0xF7606810, 0x895037BC, 0xB2530AFC };

    /// <summary>The cartridge is Family BASIC (known CRC or "family basic" in the file name): it wants the keyboard.</summary>
    public static bool IsFamilyBasic(Cartridge cart) =>
        Array.IndexOf(FamilyBasicCrcs, cart.Crc) >= 0 || Array.IndexOf(FamilyBasicCrcs, cart.PrgChrCrc) >= 0
        || System.IO.Path.GetFileName(cart.Path).Contains("family basic", StringComparison.OrdinalIgnoreCase);

    static bool Has(string name, string[] list) { foreach (var k in list) if (name.Contains(k, StringComparison.Ordinal)) return true; return false; }

    /// <summary>Suggested devices, or null when nothing is known (leave the user's configuration alone).</summary>
    public static InputConfig? Suggest(Cartridge cart)
    {
        if (cart.DefaultInputDevice != 0 && InputConfig.FromHeader(cart.DefaultInputDevice) is { } h) return h;
        if (IsFamilyBasic(cart)) return new InputConfig { Expansion = ExpansionDevice.FamilyBasicKeyboard };
        string n = System.IO.Path.GetFileNameWithoutExtension(cart.Path).ToLowerInvariant();
        if (n.Length == 0 || n.Contains("hack") || n.Contains("(unl)")) return null; // hacks (e.g. "Arkanoid (J) (Pad Hack)") use standard pads
        if (Has(n, Vaus)) return n.Contains("(j)") || n.Contains("japan") || n.Contains("arkanoid ii")
            ? new InputConfig { Expansion = ExpansionDevice.ArkanoidFamicom } : new InputConfig { Port2 = PortDevice.Arkanoid };
        if (Has(n, Zapper)) return new InputConfig { Port2 = PortDevice.Zapper };
        if (n.Contains("oeka kids")) return new InputConfig { Expansion = ExpansionDevice.OekaKids };
        if (n.Contains("hyper olympic") || n.Contains("hyper sports")) return n.Contains("(j)") || n.Contains("japan")
            ? new InputConfig { Expansion = ExpansionDevice.KonamiHyperShot } : null;
        if (n.Contains("exciting boxing")) return new InputConfig { Expansion = ExpansionDevice.ExcitingBoxing };
        if (n.Contains("pachinko daisakusen")) return new InputConfig { Expansion = ExpansionDevice.Pachinko };
        if (Has(n, PowerPad) && (n.Contains("family trainer") || n.Contains("(j)") || n.Contains("japan"))) return new InputConfig { Expansion = ExpansionDevice.FamilyTrainer };
        if (Has(n, PowerPad)) return new InputConfig { Port2 = n.Contains("track meet") || n.Contains("athletic world") || n.Contains("super team games") ? PortDevice.PowerPadB : PortDevice.PowerPadA };
        if (Has(n, FourScoreNames)) return new InputConfig { FourScore = true };
        return null;
    }
}
