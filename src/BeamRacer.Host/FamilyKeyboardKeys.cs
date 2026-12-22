using NesCore;

namespace NesEmu;

/// <summary>
/// The PC keyboard as the Family BASIC keyboard while keyboard mode is on (Input &gt; Family BASIC keyboard mode). Keys go by
/// position on a US keyboard where the Japanese layout puts the same cap there: letters and digits; - = become - ^; [ ] become
/// @ [; ; ' become ; :; , . / stay; \ is ¥; ` is KANA; the 102nd key (and Page Down) is _ and Page Up is ]. Shift, Ctrl = CTR,
/// Alt = GRPH, Enter = RETURN, Esc = ESC, End and Pause = STOP, Home = CLR HOME, Insert = INS, Backspace and Delete = DEL,
/// the arrows, F1-F8, Space.
/// </summary>
public static class FamilyKeyboardKeys
{
    /// <summary>(virtual-key code, Family BASIC key cap) pairs.</summary>
    static readonly (int Vk, string Key)[] Pairs = BuildPairs();

    /// <summary>Family BASIC key code per virtual-key code (0 = not mapped).</summary>
    static readonly int[] ByVk = BuildTable();

    static (int, string)[] BuildPairs()
    {
        var l = new List<(int, string)>();
        for (int i = 0; i < 26; i++) l.Add((Vk.A + i, ((char)('A' + i)).ToString()));
        for (int i = 0; i < 10; i++) l.Add((Vk.D0 + i, ((char)('0' + i)).ToString()));
        for (int i = 0; i < 8; i++) l.Add((Vk.F1 + i, "F" + (i + 1)));
        l.AddRange(new (int, string)[]
        {
            (0xBD, "-"), (0xBB, "^"), (0xDB, "@"), (0xDD, "["), (0xBA, ";"), (0xDE, ":"), (0xBC, ","), (0xBE, "."), (0xBF, "/"),
            (Vk.Oem5, "¥"), (Vk.Oemtilde, "KANA"), (0xE2, "_"), (0x22, "_"), (0x21, "]"),
            (Vk.LShift, "LSHIFT"), (Vk.RShift, "RSHIFT"), (Vk.LControl, "CTR"), (Vk.RControl, "CTR"), (Vk.LMenu, "GRPH"), (Vk.RMenu, "GRPH"),
            (Vk.Return, "RETURN"), (Vk.Escape, "ESC"), (0x23, "STOP"), (0x13, "STOP"), (0x24, "CLR HOME"), (0x2D, "INS"),
            (Vk.Back, "DEL"), (Vk.Delete, "DEL"), (Vk.Space, "SPACE"), (Vk.Left, "LEFT"), (Vk.Right, "RIGHT"), (Vk.Up, "UP"), (Vk.Down, "DOWN"),
        });
        return [.. l];
    }

    static int[] BuildTable()
    {
        var t = new int[256];
        foreach (var (vk, key) in Pairs) t[vk] = FamilyKeyboard.Code(key);
        return t;
    }

    /// <summary>The Family BASIC key code of a virtual-key code, 0 if none.</summary>
    public static int CodeOf(int vk) => vk is >= 0 and < 256 ? ByVk[vk] : 0;

    /// <summary>Collects the held keys (a key reader's view of the PC keyboard) into <paramref name="codes"/>; returns how many
    /// (at most its length). No allocation: called every frame.</summary>
    public static int Held(KeyReader keys, Span<int> codes)
    {
        int n = 0;
        foreach (var (vk, _) in Pairs)
        {
            if (n >= codes.Length) break;
            if (!keys.Down(vk)) continue;
            int c = ByVk[vk];
            if (c != 0 && !codes[..n].Contains(c)) codes[n++] = c;
        }
        return n;
    }
}
