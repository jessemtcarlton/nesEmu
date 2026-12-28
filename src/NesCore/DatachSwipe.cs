namespace NesCore;

/// <summary>
/// What the apps share for the Datach barcode reader (<see cref="DatachBarcode"/>): the swipe as a user asks for it (refused
/// during netplay, where the other side would not see it), the list of numbers swiped before, and a made-up number for a game
/// that takes any barcode. The apps keep the list in their settings.
/// </summary>
public static class DatachSwipe
{
    /// <summary>Most numbers the recent list keeps.</summary>
    public const int MaxRecent = 12;

    /// <summary>Swipes <paramref name="text"/> through the reader of the game in <paramref name="nes"/> (call under the
    /// emulation lock); the message for the user. <paramref name="ok"/>: the swipe started (the number, made whole, is then in
    /// <paramref name="code"/>).</summary>
    public static string Swipe(Nes nes, string? text, bool netplay, out bool ok, out string code)
    {
        ArgumentNullException.ThrowIfNull(nes);
        ok = false; code = "";
        if (netplay) return "Barcodes cannot be swiped during netplay.";
        if (nes.Barcode is not { } reader) return "This game has no barcode reader (only Datach games do).";
        try { code = DatachBarcode.Normalize(text); }
        catch (FormatException e) { return e.Message; }
        reader.Swipe(code);
        ok = true;
        return $"Barcode {code} swiped.";
    }

    /// <summary>The recent list with <paramref name="code"/> first (no repeats, at most <see cref="MaxRecent"/>).</summary>
    public static List<string> AddRecent(IEnumerable<string>? recent, string code)
    {
        var l = new List<string> { code };
        foreach (var c in recent ?? []) if (c != code && l.Count < MaxRecent && IsValid(c)) l.Add(c);
        return l;
    }

    /// <summary>True for a whole 13- or 8-digit number with its right check digit.</summary>
    public static bool IsValid(string? code)
    {
        try { return DatachBarcode.Normalize(code) == code; }
        catch (FormatException) { return false; }
    }

    /// <summary>A made-up EAN-13 (a Japanese 49 prefix, random digits, its check digit), for games that take any barcode.</summary>
    public static string Random(Random rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        var d = new char[12];
        d[0] = '4'; d[1] = '9';
        for (int i = 2; i < 12; i++) d[i] = (char)('0' + rng.Next(10));
        return new string(d) + (char)('0' + DatachBarcode.CheckDigit(d));
    }
}
