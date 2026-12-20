namespace GwCore;

/// <summary>
/// Which input line of the chip each <see cref="GwInputLayout"/> button closes. A line is a key-matrix position (strobe * 4 + K
/// line, see <see cref="GwCpu.KeyMatrix"/>), <see cref="LineBa"/> or <see cref="LineBeta"/>. No public document says how a
/// unit's buttons are wired, so the positions were found by pressing each one on the running game program and watching what it
/// did (GWCORE.md): the line that starts a game with sound became "Game A" / "Game B", the one that switches the display to
/// the clock "Time". The movement buttons' direction names are a guess (the first four lines of the other strobe).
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
    static readonly byte[] Sm510Default = [0x00, 0x01, 0x02, 0x03, 0x05, 0x06, 0x04, 0x07, LineBa];   // S1 movement, S2 controls
    static readonly byte[] Sm510ControlsOnS3 = [0x00, 0x01, 0x02, 0x03, 0x09, 0x0A, 0x08, 0x0B, LineBa];
    static readonly byte[] Sm5aDefault = [0x00, 0x01, 0x02, 0x03, 0x05, 0x06, 0x04, 0x07, LineBeta];  // R3 movement, R4 controls
    static readonly byte[] Sm5aOctopus = [0x00, 0x01, 0x02, 0x03, 0x07, 0x06, 0x04, 0x05, LineBeta];

    /// <summary>The lines of the 9 buttons for the game with ROM CRC <paramref name="crc"/> on <paramref name="chip"/>.</summary>
    public static ReadOnlySpan<byte> For(GwChip chip, uint crc) => crc switch
    {
        0x5180CBF8 or 0x4DF12B4D => Sm510ControlsOnS3,   // Donkey Kong (multi screen), Green House: controls strobed by S3
        0xBD27781D => Sm5aOctopus,                       // Octopus: the game starts from K4
        _ => chip == GwChip.Sm510 ? Sm510Default : Sm5aDefault,
    };

    /// <summary>The K lines that must read 1 at the first key read after ACL for the game with ROM CRC <paramref name="crc"/>.
    /// Parachute's program reads K once right after ACL and, if no line is 1, stays in a loop that lights every segment and never
    /// reads the keys again; with any line at 1 it goes on to the clock and the games. Why the unit's K lines read 1 at that
    /// moment is not documented (a key held through ACL has the same effect), so the core sets K1 for that one read.</summary>
    public static int AclKeys(uint crc) => crc == 0x392B545E ? 1 : 0;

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
