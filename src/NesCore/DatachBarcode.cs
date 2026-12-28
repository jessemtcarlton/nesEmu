namespace NesCore;

/// <summary>
/// The Datach Joint ROM System's barcode reader (NESdev wiki "INES Mapper 157": the reader's serial data on CPU D3 of
/// $6000-$7FFF reads, a sequence of light and dark periods as a barcode passes its sensor). A swipe turns an EAN-13 or EAN-8
/// number into its bars (<see cref="Encode"/>, the EAN symbology of GS1's General Specifications) and plays them out one module
/// every <see cref="CyclesPerModule"/> CPU cycles, between light quiet zones. What the wiki leaves open was found by swiping at
/// the games (docs/site/errata.md, "Datach barcode reader"): D3 is 1 while light (a space or the quiet zone) is under the
/// sensor and 0 while dark (a bar) is, and 0 while nothing passes it (no card: nothing reflects).
/// </summary>
public sealed class DatachBarcode
{
    /// <summary>The longest symbol (EAN-13: 95 modules) with its quiet zones.</summary>
    public const int MaxModules = 95 + 2 * QuietModules;
    /// <summary>Light modules before and after the bars (GS1 asks for at least 11 and 7). Dragon Ball Z reads a swipe with 8 and
    /// not with 5.</summary>
    public const int QuietModules = 12;
    /// <summary>CPU cycles one module (the narrowest bar or space) passes the sensor in. The wiki gives no speed; Dragon Ball Z
    /// takes a swipe at 1700 to 4500 cycles a module and not at 1500 or 5200: 2500 is a swipe of about a sixth of a second for an
    /// EAN-13 (unverified on hardware).</summary>
    public const int CyclesPerModule = 2500;

    readonly byte[] _modules = new byte[MaxModules];
    int _count;
    // CPU cycles since the swipe began (-1: nothing under the sensor)
    int _cycle = -1;

    /// <summary>A swipe is passing the sensor.</summary>
    public bool Busy => _cycle >= 0;

    /// <summary>Starts a swipe of <paramref name="digits"/> (see <see cref="Encode"/>; throws <see cref="FormatException"/> for a
    /// number it refuses). A swipe still passing is replaced.</summary>
    public void Swipe(string digits)
    {
        var bars = Encode(digits);
        Array.Clear(_modules);
        bars.CopyTo(_modules, QuietModules);
        _count = bars.Length + 2 * QuietModules;
        _cycle = 0;
    }

    /// <summary>One CPU cycle.</summary>
    public void Tick()
    {
        if (_cycle < 0) return;
        if (++_cycle >= _count * CyclesPerModule) _cycle = -1;
    }

    /// <summary>The level on D3 now: 1 light, 0 dark or nothing under the sensor.</summary>
    public int Level => _cycle >= 0 && _modules[_cycle / CyclesPerModule] == 0 ? 1 : 0;

    static readonly string[] LCode = ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"];
    // the G set of the left half: the R set reversed; the R set: the L set inverted
    static readonly string[] Parity = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];

    static string RCode(int d) => string.Concat(LCode[d].Select(c => c == '0' ? '1' : '0'));
    static string GCode(int d) => new([.. RCode(d).Reverse()]);

    /// <summary>The check digit of the digits before it: weights 3 and 1 alternating from the rightmost digit (3).</summary>
    public static int CheckDigit(ReadOnlySpan<char> body)
    {
        int sum = 0;
        for (int i = 0; i < body.Length; i++) sum += (body[body.Length - 1 - i] - '0') * (i % 2 == 0 ? 3 : 1);
        return (10 - sum % 10) % 10;
    }

    /// <summary>The number as a user typed it, made whole: spaces and dashes dropped, a 12- or 7-digit number given its check
    /// digit. Throws <see cref="FormatException"/> for anything that is not 8 or 13 digits with the right check digit.</summary>
    public static string Normalize(string? text)
    {
        var d = new string((text ?? "").Where(c => c is not (' ' or '-')).ToArray());
        if (d.Length == 0 || !d.All(char.IsAsciiDigit)) throw new FormatException("A barcode number is 13 or 8 digits (0-9).");
        if (d.Length is 12 or 7) d += (char)('0' + CheckDigit(d));
        if (d.Length is not (13 or 8)) throw new FormatException($"A barcode number is 13 or 8 digits; this one has {d.Length}.");
        int check = CheckDigit(d.AsSpan(0, d.Length - 1));
        if (d[^1] - '0' != check) throw new FormatException($"The last digit (the check digit) of {d} should be {check}.");
        return d;
    }

    /// <summary>The bars of an EAN-13 (95 modules) or EAN-8 (67) number, 1 = dark: guard 101, the left digits (EAN-13: the
    /// second to seventh, in the L and G sets as the first digit chooses), centre guard 01010, the right digits in the R set,
    /// guard 101. The number goes through <see cref="Normalize"/> first.</summary>
    public static byte[] Encode(string? text)
    {
        string d = Normalize(text);
        var s = new System.Text.StringBuilder("101");
        if (d.Length == 13)
        {
            string par = Parity[d[0] - '0'];
            for (int i = 0; i < 6; i++) s.Append(par[i] == 'L' ? LCode[d[1 + i] - '0'] : GCode(d[1 + i] - '0'));
            s.Append("01010");
            for (int i = 7; i < 13; i++) s.Append(RCode(d[i] - '0'));
        }
        else
        {
            for (int i = 0; i < 4; i++) s.Append(LCode[d[i] - '0']);
            s.Append("01010");
            for (int i = 4; i < 8; i++) s.Append(RCode(d[i] - '0'));
        }
        s.Append("101");
        return [.. s.ToString().Select(c => (byte)(c - '0'))];
    }
}
