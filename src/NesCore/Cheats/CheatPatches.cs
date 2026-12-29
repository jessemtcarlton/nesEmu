namespace NesCore;

/// <summary>
/// The ROM codes of a running game as the console applies them: per byte address, the value the CPU reads instead and an
/// optional compare byte (the code applies only while the cartridge returns that byte there). Built by
/// <see cref="CheatSet.Changed"/>; read by the cores' cartridge read paths (<see cref="Systems.ICheatCore"/>). A miss costs one
/// array read: a flag per value of the address's low 16 bits says whether any code may match.
/// </summary>
public sealed class CheatPatches
{
    readonly bool[] _maybe = new bool[0x10000];
    readonly int[] _address;
    readonly byte[] _value;
    readonly int[] _compare;
    readonly int[] _pair;

    /// <param name="patches">The byte patches: address as the core's CPU sees it, the value, the compare byte or -1, and the
    /// index of the patch for the other byte of the same halfword whose compare must match too (a 16-bit code with a compare),
    /// or -1. When two patches have the same address and compare, the first one wins.</param>
    public CheatPatches(IReadOnlyList<(int Address, byte Value, int Compare, int Pair)> patches)
    {
        ArgumentNullException.ThrowIfNull(patches);
        _address = new int[patches.Count];
        _value = new byte[patches.Count];
        _compare = new int[patches.Count];
        _pair = new int[patches.Count];
        for (int i = 0; i < patches.Count; i++)
        {
            (_address[i], _value[i], _compare[i], _pair[i]) = patches[i];
            _maybe[patches[i].Address & 0xFFFF] = true;
        }
    }

    /// <summary>How many byte patches there are.</summary>
    public int Count => _address.Length;

    /// <summary>The byte the CPU reads at <paramref name="address"/> when the cartridge returns <paramref name="value"/>. An 8-bit
    /// read checks only this byte's compare.</summary>
    public byte Apply(int address, byte value)
    {
        if (!_maybe[address & 0xFFFF]) return value;
        int i = Find(address, value);
        return i < 0 ? value : _value[i];
    }

    /// <summary>A 16-bit read of a big-endian bus (the 68000: the byte at the even address is the high one).</summary>
    public ushort ApplyBig16(int address, ushort value)
    {
        if (!_maybe[address & 0xFFFF] && !_maybe[(address + 1) & 0xFFFF]) return value;
        byte hi = (byte)(value >> 8), lo = (byte)value;
        Pair(address, hi, lo, out int h, out int l);
        return (ushort)((h < 0 ? hi : _value[h]) << 8 | (l < 0 ? lo : _value[l]));
    }

    /// <summary>A 16-bit read of a little-endian bus (the ARM7: the byte at the even address is the low one).</summary>
    public ushort ApplyLittle16(int address, ushort value)
    {
        if (!_maybe[address & 0xFFFF] && !_maybe[(address + 1) & 0xFFFF]) return value;
        byte lo = (byte)value, hi = (byte)(value >> 8);
        Pair(address, lo, hi, out int l, out int h);
        return (ushort)((l < 0 ? lo : _value[l]) | (h < 0 ? hi : _value[h]) << 8);
    }

    /// <summary>The patches for the two bytes of a halfword read (the byte at <paramref name="address"/> and the next one); a
    /// patch whose pair in this halfword did not match its compare is dropped.</summary>
    void Pair(int address, byte first, byte second, out int a, out int b)
    {
        int i = Find(address, first), j = Find(address + 1, second);
        a = i >= 0 && _pair[i] >= 0 && _address[_pair[i]] == address + 1 && j != _pair[i] ? -1 : i;
        b = j >= 0 && _pair[j] >= 0 && _address[_pair[j]] == address && i != _pair[j] ? -1 : j;
    }

    int Find(int address, byte value)
    {
        for (int i = 0; i < _address.Length; i++)
            if (_address[i] == address && (_compare[i] < 0 || _compare[i] == value)) return i;
        return -1;
    }
}
