namespace N64Core;

/// <summary>
/// The save chip of known games by the two-letter id in their game code (header bytes 3Ch-3Dh), from public save-type lists
/// of the N64 library. A game not listed gets EEPROM 4 Kbit answered on the joybus, and SRAM or FlashRAM by what it first
/// touches at 08000000h (<see cref="Cartridge"/>). Each entry is unverified until the game's save has been seen working
/// (docs/cleanroom/N64.md).
/// </summary>
public static class SaveList
{
    static readonly Dictionary<string, N64SaveType> Games = Build();

    static Dictionary<string, N64SaveType> Build()
    {
        var d = new Dictionary<string, N64SaveType>(StringComparer.Ordinal);
        void Add(N64SaveType t, params string[] ids) { foreach (var id in ids) d[id] = t; }
        Add(N64SaveType.Eeprom4K,
            "SM", // Super Mario 64
            "KT", // Mario Kart 64
            "GE", // GoldenEye 007
            "FX", // Star Fox 64 / Lylat Wars
            "BK", // Banjo-Kazooie
            "WR", // Wave Race 64
            "DY", // Diddy Kong Racing
            "K4", // Kirby 64
            "TE", // 1080 Snowboarding
            "MW", // Mario Party
            "MV", // Mario Party 3 (unverified)
            "N6", // Dr. Mario 64
            "PW", // Pilotwings 64
            "BM", // Bomberman 64
            "CR", // Chameleon Twist
            "LR", // Lode Runner 3-D
            "SQ", // StarCraft 64 (unverified)
            "MO", // Monster Truck Madness (unverified)
            "WL", // Waialae Country Club
            "PG"); // Hey You, Pikachu! (unverified)
        Add(N64SaveType.Eeprom16K,
            "YS", // Yoshi's Story
            "B7", // Banjo-Tooie
            "PD", // Perfect Dark
            "DO", // Donkey Kong 64
            "M8", // Mario Tennis
            "MX", // Excitebike 64
            "FU", // Conker's Bad Fur Day
            "RZ", // Ridge Racer 64
            "EP"); // Star Wars Episode I: Racer (unverified)
        Add(N64SaveType.Sram,
            "ZL", // The Legend of Zelda: Ocarina of Time
            "FZ", // F-Zero X
            "AL", // Super Smash Bros.
            "MF", // Mario Golf
            "KA", // Fighters Destiny
            "RE", // Resident Evil 2
            "OB", // Ogre Battle 64
            "YW", // Harvest Moon 64
            "W2", // WCW/nWo Revenge (unverified)
            "TP", // Tetrisphere (unverified)
            "A2", // Virtual Pro Wrestling 2 (unverified)
            "VP"); // Virtual Pro Wrestling 64 (unverified)
        Add(N64SaveType.FlashRam,
            "ZS", // The Legend of Zelda: Majora's Mask
            "MQ", // Paper Mario
            "PF", // Pokémon Snap
            "P3", // Pokémon Stadium 2
            "PS", // Pokémon Stadium (unverified)
            "JF", // Jet Force Gemini
            "PN", // Pokémon Puzzle League
            "DP", // Dinosaur Planet (unverified)
            "CC"); // Command & Conquer
        return d;
    }

    /// <summary>The listed save type of a game code (Auto when not listed).</summary>
    public static N64SaveType Lookup(string gameCode)
    {
        if (gameCode is not { Length: 4 }) return N64SaveType.Auto;
        return Games.TryGetValue(gameCode.Substring(1, 2), out var t) ? t : N64SaveType.Auto;
    }
}
