namespace MusicCore.Studio;

/// <summary>
/// A chip's registers as they were last written (most sound chips cannot be read back): what the chip debugger shows, what a
/// capture starts from and what a rebuilt chip instance is given (<see cref="Restore"/>). A chip with an address latch (the SN76489,
/// the HuC6280's channel select, the Namco 163, the Sunsoft 5B) keeps logical registers and turns the raw writes into them in
/// <see cref="Record"/>; <see cref="Restore"/> turns them back into the raw writes that set a fresh chip to the same values.
/// </summary>
public class RegisterFile
{
    readonly RegisterInfo[] _info;
    readonly Dictionary<int, int> _slot = [];
    readonly int[] _value;
    readonly long[] _order;
    long _seq;

    /// <summary>A file of the registers <paramref name="registers"/>, none written yet.</summary>
    public RegisterFile(IEnumerable<RegisterInfo> registers)
    {
        _info = [.. registers];
        for (int i = 0; i < _info.Length; i++) _slot[_info[i].Id] = i;
        _value = new int[_info.Length];
        _order = new long[_info.Length];
    }

    /// <summary>Registers in the file.</summary>
    public int Count => _info.Length;
    /// <summary>Register <paramref name="index"/>'s description.</summary>
    public RegisterInfo Info(int index) => _info[index];
    /// <summary>Register <paramref name="index"/>'s value (0 until written).</summary>
    public int Value(int index) => _value[index];
    /// <summary>True once register <paramref name="index"/> has been written.</summary>
    public bool Known(int index) => _order[index] != 0;
    /// <summary>The row of register <paramref name="id"/>, or -1 when the chip has no such register.</summary>
    public int Slot(int id) => _slot.TryGetValue(id, out int i) ? i : -1;
    /// <summary>The value of the register numbered <paramref name="id"/>, or -1 when it was never written or is not in the file.</summary>
    public int ValueOf(int id) => _slot.TryGetValue(id, out int i) && _order[i] != 0 ? _value[i] : -1;

    /// <summary>Takes in one raw write (the chip's numbering).</summary>
    public virtual void Record(int register, byte value) => Set(register, value);

    /// <summary>Stores <paramref name="value"/> in the register numbered <paramref name="id"/> (ignored when it is not in the file).</summary>
    protected void Set(int id, int value)
    {
        if (!_slot.TryGetValue(id, out int i)) return;
        _value[i] = value;
        _order[i] = ++_seq;
    }

    /// <summary>The raw writes that put a fresh chip into the state written so far, in the order the registers were last written.</summary>
    public virtual IEnumerable<(int Register, byte Value)> Restore()
    {
        foreach (int i in WrittenInOrder()) yield return (_info[i].Id, (byte)_value[i]);
    }

    /// <summary>The written registers' indices, oldest write first.</summary>
    protected IEnumerable<int> WrittenInOrder() =>
        Enumerable.Range(0, _info.Length).Where(i => _order[i] != 0).OrderBy(i => _order[i]);

    /// <summary>Forgets every value.</summary>
    public virtual void Clear()
    {
        Array.Clear(_value);
        Array.Clear(_order);
        _seq = 0;
    }

    /// <summary>The value shown with as many hex digits as the register holds.</summary>
    public string Hex(int index) => _value[index].ToString("X" + ((_info[index].Bits + 3) / 4), System.Globalization.CultureInfo.InvariantCulture);
}
