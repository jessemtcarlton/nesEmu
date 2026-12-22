namespace MsxCore;

/// <summary>
/// A small Z80 code writer for the few routines of BeamRacer's firmware that must be real Z80 code (the interrupt handler, the
/// wait loops, the inter-slot call returns): the instructions they use, with labels resolved when the code is finished.
/// Opcodes from Zilog's Z80 user manual.
/// </summary>
sealed class Z80Emitter
{
    readonly byte[] _rom;
    readonly int _base;
    readonly Dictionary<string, int> _labels = [];
    readonly List<(int At, string Label, bool Relative)> _fixups = [];

    /// <summary>The address the next byte goes to.</summary>
    public int Pc { get; set; }

    public Z80Emitter(byte[] rom, int baseAddress)
    {
        _rom = rom;
        _base = baseAddress;
    }

    public Z80Emitter Org(int address) { Pc = address; return this; }

    public Z80Emitter Label(string name)
    {
        _labels.Add(name, Pc);
        return this;
    }

    /// <summary>The address of a label (after <see cref="Finish"/> for forward ones).</summary>
    public int this[string label] => _labels[label];

    public Z80Emitter Db(params byte[] bytes)
    {
        foreach (byte b in bytes) _rom[Pc++ - _base] = b;
        return this;
    }

    public Z80Emitter Dw(int word) => Db((byte)word, (byte)(word >> 8));

    Z80Emitter Word(string label)
    {
        _fixups.Add((Pc, label, false));
        return Db(0, 0);
    }

    // ---------------------------------------------------------------- instructions

    public Z80Emitter Nop() => Db(0x00);
    public Z80Emitter Di() => Db(0xF3);
    public Z80Emitter Ei() => Db(0xFB);
    public Z80Emitter Halt() => Db(0x76);
    public Z80Emitter Ret() => Db(0xC9);
    public Z80Emitter Exx() => Db(0xD9);
    public Z80Emitter ExAf() => Db(0x08);
    public Z80Emitter Im1() => Db(0xED, 0x56);
    public Z80Emitter AndA() => Db(0xA7);
    public Z80Emitter XorA() => Db(0xAF);
    public Z80Emitter LdA(byte n) => Db(0x3E, n);
    public Z80Emitter LdMemA(int address) => Db(0x32).Dw(address);
    public Z80Emitter LdAMem(int address) => Db(0x3A).Dw(address);
    public Z80Emitter LdSp(int value) => Db(0x31).Dw(value);
    public Z80Emitter InA(byte port) => Db(0xDB, port);
    public Z80Emitter OutA(byte port) => Db(0xD3, port);

    /// <summary>PUSH of HL, DE, BC, AF, IX or IY.</summary>
    public Z80Emitter Push(string rr) => rr switch
    {
        "BC" => Db(0xC5), "DE" => Db(0xD5), "HL" => Db(0xE5), "AF" => Db(0xF5), "IX" => Db(0xDD, 0xE5), "IY" => Db(0xFD, 0xE5),
        _ => throw new ArgumentException(rr, nameof(rr)),
    };

    public Z80Emitter Pop(string rr) => rr switch
    {
        "BC" => Db(0xC1), "DE" => Db(0xD1), "HL" => Db(0xE1), "AF" => Db(0xF1), "IX" => Db(0xDD, 0xE1), "IY" => Db(0xFD, 0xE1),
        _ => throw new ArgumentException(rr, nameof(rr)),
    };

    public Z80Emitter Call(int address) => Db(0xCD).Dw(address);
    public Z80Emitter Call(string label) { Db(0xCD); return Word(label); }
    public Z80Emitter Jp(int address) => Db(0xC3).Dw(address);
    public Z80Emitter Jp(string label) { Db(0xC3); return Word(label); }
    /// <summary>JP P,label (sign clear).</summary>
    public Z80Emitter JpP(string label) { Db(0xF2); return Word(label); }
    /// <summary>JP Z,label.</summary>
    public Z80Emitter JpZ(string label) { Db(0xCA); return Word(label); }
    /// <summary>JR label.</summary>
    public Z80Emitter Jr(string label)
    {
        Db(0x18);
        _fixups.Add((Pc, label, true));
        return Db(0);
    }

    /// <summary>Resolves the labels.</summary>
    public void Finish()
    {
        foreach (var (at, label, rel) in _fixups)
        {
            int target = _labels[label];
            if (rel)
            {
                int d = target - (at + 1);
                if (d is < -128 or > 127) throw new InvalidOperationException($"JR to {label} out of range");
                _rom[at - _base] = (byte)d;
            }
            else
            {
                _rom[at - _base] = (byte)target;
                _rom[at + 1 - _base] = (byte)(target >> 8);
            }
        }
        _fixups.Clear();
    }
}
