using NesCore.Systems;

namespace NesCore;

// Nintendo 64 GameShark / Action Replay codes.
public static partial class CheatCodes
{
    /// <summary>
    /// Nintendo 64 GameShark XXXXXXXX YYYY (12 hex digits): the first byte is the code type, the next three an RDRAM offset
    /// (EnHacklopedia "Nintendo 64 GameShark" code types, docs/cleanroom/CHEATS.md). 80 / A0 write the byte YY (of 00YY) and
    /// 81 / A1 the halfword YYYY to RDRAM before every frame (A0 / A1 through the uncached segment: the same memory). DE (the
    /// boot address) and EE (Expansion Pak off) only set the device up: accepted, nothing to apply. The conditional (D0-D3),
    /// boot-time (F0, F1, 2A), button (88, 89) and repeat (50) codes have no form in the cheat list and are refused.
    /// </summary>
    static bool TryN64(string s, out Cheat? cheat, out string error)
    {
        string d = s.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        if (d.Length != 12 || !AllHex(d)) return Fail(out cheat, out error, "Nintendo 64 GameShark codes are XXXXXXXX YYYY (12 hex digits)");
        int type = (int)Num(d, 0, 2);
        long addr = Num(d, 2, 6), value = Num(d, 8, 4);
        string code = d[..8] + " " + d[8..];
        error = "";
        switch (type)
        {
            case 0x80 or 0xA0:
                if (value > 0xFF) return Fail(out cheat, out error, $"An {type:X2} code writes one byte: its value is 00YY (this one has {value:X4})");
                if (addr >= 0x800000) return Fail(out cheat, out error, $"The code names {addr:X6}, past the 8 MB of RDRAM");
                cheat = Ram(code, addr, value, 1, bigEndian: true);
                return true;
            case 0x81 or 0xA1:
                if ((addr & 1) != 0) return Fail(out cheat, out error, $"An {type:X2} code writes a halfword at an even address; this one names {addr:X6}");
                if (addr >= 0x800000) return Fail(out cheat, out error, $"The code names {addr:X6}, past the 8 MB of RDRAM");
                cheat = Ram(code, addr, value, 2, bigEndian: true);
                return true;
            case 0xDE or 0xEE:
                cheat = Nothing(code);
                return true;
            case >= 0xD0 and <= 0xD3:
                return Fail(out cheat, out error, "Conditional GameShark codes (D0-D3) are not supported");
            case 0xF0 or 0xF1 or 0x2A:
                return Fail(out cheat, out error, "Boot-time GameShark codes (F0, F1, 2A) are not supported");
            case 0x88 or 0x89:
                return Fail(out cheat, out error, "GameShark button codes (88, 89) are not supported");
            case 0x50:
                return Fail(out cheat, out error, "GameShark repeat codes (50) are not supported");
            default:
                return Fail(out cheat, out error, $"{type:X2} is not a Nintendo 64 GameShark code type (80, 81, A0, A1)");
        }
    }
}
