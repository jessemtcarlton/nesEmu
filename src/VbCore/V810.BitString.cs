namespace VbCore;

// Bit-string instructions (opcode 011111, Format II with a 5-bit sub-opcode). Source string: word address r30, bit offset r27;
// destination: r29 / r26; length r28; searches count skipped bits in r29. Each invocation handles one destination word (bitwise
// operations) or one source word (searches) and updates the registers; PC moves on only when r28 reaches zero, so interrupts are
// taken between words with the instruction's own address as the restore PC.
public sealed partial class V810
{
    /// <summary>One invocation of a bit-string instruction at <paramref name="pc"/> (PC is already back at it); returns cycles.</summary>
    int BitString(int sub, uint pc)
    {
        if (sub is >= 0 and <= 3) return Search(sub, pc);
        if (sub is < 8 or > 15) { Illegal(pc); return 4; }
        R[30] &= ~3u; R[29] &= ~3u; R[27] &= 31; R[26] &= 31;
        uint len = R[28];
        if (len == 0) { PC = pc + 2; return 4; }
        int dOff = (int)R[26], sOff = (int)R[27];
        int n = (int)Math.Min((uint)(32 - dOff), len);
        uint dst = _bus.Read32(R[29]);
        ulong pair = _bus.Read32(R[30]);
        if (sOff + n > 32) pair |= (ulong)_bus.Read32(R[30] + 4) << 32;
        uint mask = n == 32 ? 0xFFFFFFFF : (1u << n) - 1;
        uint s = ((uint)(pair >> sOff) & mask) << dOff;
        uint m = mask << dOff;
        uint res = sub switch
        {
            8 => dst | s,
            9 => dst & s,
            10 => dst ^ s,
            11 => s,
            12 => dst | ~s,
            13 => dst & ~s,
            14 => dst ^ ~s,
            _ => ~s,
        };
        _bus.Write32(R[29], (dst & ~m) | (res & m));
        R[28] = len - (uint)n;
        if (dOff + n == 32) { R[26] = 0; R[29] += 4; }
        else R[26] = (uint)(dOff + n);
        if (sOff + n >= 32) { R[27] = (uint)(sOff + n - 32); R[30] += 4; }
        else R[27] = (uint)(sOff + n);
        if (R[28] == 0) PC = pc + 2;
        return 6 + 3 * 4;
    }

    int Search(int sub, uint pc)
    {
        R[30] &= ~3u; R[27] &= 31;
        Psw |= FlagZ;
        if (R[28] == 0) { PC = pc + 2; return 4; }
        bool down = (sub & 1) != 0;
        uint want = (uint)(sub >> 1) & 1;
        uint word = _bus.Read32(R[30]);
        int off = (int)R[27];
        bool found = false;
        while (R[28] > 0)
        {
            uint bit = (word >> off) & 1;
            R[28]--;
            if (bit == want) found = true;
            else R[29]++;
            bool wrapped;
            if (down)
            {
                wrapped = off == 0;
                off = wrapped ? 31 : off - 1;
                if (wrapped) R[30] -= 4;
            }
            else
            {
                wrapped = off == 31;
                off = wrapped ? 0 : off + 1;
                if (wrapped) R[30] += 4;
            }
            if (found || wrapped) break;
        }
        R[27] = (uint)off;
        if (found) Psw &= ~FlagZ;
        if (found || R[28] == 0) PC = pc + 2;
        return 13;
    }
}
