namespace GwCore;

/// <summary>
/// Which input line of the chip each <see cref="GwInputLayout"/> button closes. A line is a key-matrix position (strobe * 4 + K
/// line, see <see cref="GwCpu.KeyMatrix"/>), <see cref="LineBa"/> or <see cref="LineBeta"/>. No public document says how a
/// unit's buttons are wired (an SM-5A LCD game example putting Left on R3 / K1, Right on R3 / K4 and the game and clock keys
/// on R4 was noted from the 1986 data book, page not recorded: unverified), so every table here was found by pressing each line on the running game program and watching what it
/// did (inferred by trying, GWCORE.md): the line that switches the display to the clock is "Time"; of the two that start a game
/// with sound, the one whose game steps faster at the start is "Game B", the other "Game A"; the lines whose presses move a
/// figure that stays moved are the movement keys. Which of a pair is left and which right is a guess, except where a
/// game's artwork map shows it (Mickey Mouse ~ Egg, Parachute, Turtle Bridge).
/// </summary>
public static class GwKeyMap
{
    /// <summary>The BA (SM510) / alpha (SM-5A) input.</summary>
    public const byte LineBa = 0x80;
    /// <summary>The beta input.</summary>
    public const byte LineBeta = 0x81;
    /// <summary>No line.</summary>
    public const byte None = 0xFF;

    // button order: Left, Right, Up, Down, Game A, Game B, Time, Alarm, Action
    // SM510: movement on S1 K1-K4, Time / Game B / Game A / Alarm on S2 K1-K4 (Lifeboat, Squish, Tropical Fish)
    static readonly byte[] Sm510Default = [0x00, 0x01, 0x02, 0x03, 0x06, 0x05, 0x04, 0x07, LineBa];
    // Donkey Kong: movement on S2, controls on S3, the jump on S1 K4 (a press makes the figure rise and come back)
    static readonly byte[] Sm510DonkeyKong = [0x04, 0x05, 0x06, 0x07, 0x0A, 0x09, 0x08, 0x0B, 0x03];
    // Green House: movement on S2, controls on S3, Action on BA (a BA press changes the picture; S1 K4 does nothing)
    static readonly byte[] Sm510GreenHouse = [0x04, 0x05, 0x06, 0x07, 0x0A, 0x09, 0x08, 0x0B, LineBa];
    static readonly byte[] Sm510OilPanic = [0x00, 0x03, 0x01, 0x02, 0x06, 0x05, 0x04, 0x07, LineBa];       // moves on S1 K1 / K4
    static readonly byte[] Sm510RainShower = [0x02, 0x03, 0x00, 0x01, 0x06, 0x05, 0x04, 0x07, LineBa];     // moves on S1 K3 / K4
    // Turtle Bridge: S1 K1, K2 and K3 all walk the hero right, S1 K4 walks him left (found while making its map, GWARTWORK.md)
    static readonly byte[] Sm510TurtleBridge = [0x03, 0x01, 0x02, 0x00, 0x06, 0x05, 0x04, 0x07, LineBa];
    // SM-5A: movement on R3, Time / Game B / Game A / Alarm on R4 K1-K4 (Mickey Mouse ~ Egg: four positions on K1-K4).
    // Chef, Octopus, Parachute have no Action line: beta (Action before) is Left on Octopus and Parachute, and does nothing on Chef;
    // Parachute's Right is alpha (the boat goes back across with it), Octopus keeps R3 K4 (not checked against a map).
    static readonly byte[] Sm5aDefault = [0x00, 0x03, 0x01, 0x02, 0x06, 0x05, 0x04, 0x07, LineBeta];
    static readonly byte[] Sm5aChef = [0x02, 0x03, 0x00, 0x01, 0x06, 0x05, 0x04, 0x07, None];                // moves on R3 K3 / K4
    static readonly byte[] Sm5aBetaLeft = [LineBeta, 0x03, 0x01, 0x02, 0x06, 0x05, 0x04, 0x07, None];       // beta and R3 K4
    // Parachute: beta moves the boat one way and alpha the other; R3 K4 lights the alarm figures instead (GWARTWORK.md)
    static readonly byte[] Sm5aParachute = [LineBeta, LineBa, 0x01, 0x02, 0x06, 0x05, 0x04, 0x07, None];

    /// <summary>The lines of the 9 buttons for the game with ROM CRC <paramref name="crc"/> on <paramref name="chip"/>.</summary>
    public static ReadOnlySpan<byte> For(GwChip chip, uint crc) => crc switch
    {
        0x5180CBF8 => Sm510DonkeyKong,                   // Donkey Kong (multi screen)
        0x4DF12B4D => Sm510GreenHouse,                   // Green House
        0x31C288C9 => Sm510OilPanic,                     // Oil Panic
        0x51A2C5C4 => Sm510RainShower,                   // Rain Shower
        0x284E7224 => Sm510TurtleBridge,                 // Turtle Bridge
        0x2806AB39 => Sm5aChef,                          // Chef
        0xBD27781D => Sm5aBetaLeft,                      // Octopus
        0x392B545E => Sm5aParachute,                     // Parachute
        _ => chip == GwChip.Sm510 ? Sm510Default : Sm5aDefault,
    };

    /// <summary>Sets the chip's inputs from the button mask <paramref name="buttons"/> (<see cref="GwInputLayout"/> bits).</summary>
    public static void Apply(GwCpu cpu, ReadOnlySpan<byte> lines, uint buttons)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        uint matrix = 0;
        bool ba = false, beta = false;
        for (int i = 0; i < lines.Length && i < 32; i++)
        {
            if ((buttons & (1u << i)) == 0) continue;
            byte line = lines[i];
            if (line < 32) matrix |= 1u << line;
            else if (line == LineBa) ba = true;
            else if (line == LineBeta) beta = true;
        }
        cpu.KeyMatrix = matrix;
        cpu.KeyBa = ba;
        cpu.KeyBeta = beta;
    }
}
