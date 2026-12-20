namespace NesCore.Systems;

/// <summary>What a key does besides being a key: the modifiers that typing text, sticky on-screen modifiers and the drawing need
/// to know about.</summary>
public enum KeyRole : byte
{
    None,
    /// <summary>A shift key: typing a character from <see cref="KeyboardKey.ShiftChars"/> holds one of these with the key.</summary>
    Shift,
    /// <summary>A control key.</summary>
    Control,
    /// <summary>An Alt / Graph key.</summary>
    Alt,
    /// <summary>The machine's own extra modifier (the Commodore key, a Kana key).</summary>
    Meta,
}

/// <summary>
/// One key of an emulated keyboard (<see cref="InputKeyboard"/>).
/// <para><see cref="Name"/> is the key's stable name (settings, scripts, movies' tools: "A", "Return", "LeftShift", "F1"); <see cref="Label"/>
/// is the legend printed on it and <see cref="Shifted"/> the smaller one above it (the shifted character), as the drawing shows them.
/// <see cref="Bit"/> is its bit in the keyboard's block of the <see cref="InputFrame"/>. <see cref="X"/>, <see cref="Y"/>,
/// <see cref="W"/> and <see cref="H"/> place it in key units (1 = one ordinary key's pitch) for the drawing, the on-screen keyboard and the
/// setup screen.</para>
/// <para><see cref="Host"/> and <see cref="Host2"/> are the host keys (<see cref="HidKeys"/>) that press it by default: the key in
/// the same place on a PC keyboard ("positional" mapping). <see cref="Chars"/> are the characters the key types alone and
/// <see cref="ShiftChars"/> those it types with shift ("symbolic" mapping: typing and pasting text). A <see cref="Locking"/> key
/// stays down until pressed again (Shift Lock); on-screen keyboards toggle it.</para>
/// </summary>
public sealed record KeyboardKey(string Name, string Label, int Bit, float X, float Y, float W = 1, float H = 1)
{
    /// <summary>The legend above the main one (the shifted character), or null.</summary>
    public string? Shifted { get; init; }
    /// <summary>The characters the key types without shift ("a" and "A" for a letter key of a machine without lower case on
    /// its keys; "\n" for Return).</summary>
    public string Chars { get; init; } = "";
    /// <summary>The characters the key types with a <see cref="KeyRole.Shift"/> key held.</summary>
    public string ShiftChars { get; init; } = "";
    /// <summary>Default host key (<see cref="HidKeys"/>; 0 = none).</summary>
    public int Host { get; init; }
    /// <summary>A second default host key (the keypad's Enter for Return, the right shift), or 0.</summary>
    public int Host2 { get; init; }
    /// <summary>More default host keys. A host key listed by two keys presses both: the PC's Up arrow can press a machine's
    /// Shift and Cursor Down together.</summary>
    public int[] MoreHosts { get; init; } = [];

    /// <summary>Every default host key: <see cref="Host"/>, <see cref="Host2"/>, <see cref="MoreHosts"/> (zeros left out).</summary>
    public int[] DefaultHosts => [.. new[] { Host, Host2 }.Concat(MoreHosts).Where(h => h != 0).Distinct()];
    /// <summary>What the key is besides a key.</summary>
    public KeyRole Role { get; init; }
    /// <summary>A mechanically locking key (it stays down until pressed again).</summary>
    public bool Locking { get; init; }
}

/// <summary>
/// An emulated keyboard as the core describes it, part of its <see cref="InputLayout"/> (<see cref="InputLayout.Keyboard"/>): the
/// keys, where they are drawn, and where their bits live in the <see cref="InputFrame"/>: key <see cref="KeyboardKey.Bit"/> b is bit
/// (b mod 8) of byte <see cref="Offset"/> + b / 8. The keyboard is input like a pad: movies record it, netplay sends it (every
/// player's keys are combined), rewind and run-ahead replay it. The core reads the bits in <see cref="IConsoleCore.ApplyInput"/>
/// and answers its matrix scans from them; the apps generate the on-screen keyboard, the setup screen's drawing, the input
/// display, text typing and pasting from this description, so a new machine's keyboard needs nothing but its description.
/// </summary>
public sealed class InputKeyboard
{
    /// <param name="name">The device name ("Keyboard"), shown by the input display and scripts.</param>
    /// <param name="offset">The first byte of the frame the key bits use.</param>
    /// <param name="keys">The keys; names and bits unique.</param>
    public InputKeyboard(string name, int offset, IReadOnlyList<KeyboardKey> keys)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0) throw new ArgumentException("A keyboard needs keys", nameof(keys));
        int maxBit = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var bits = new HashSet<int>();
        float w = 0, h = 0;
        foreach (var k in keys)
        {
            if (k.Bit < 0 || !bits.Add(k.Bit)) throw new ArgumentException($"Key {k.Name}: bit {k.Bit} is negative or used twice", nameof(keys));
            if (string.IsNullOrEmpty(k.Name) || !names.Add(k.Name)) throw new ArgumentException($"Key name '{k.Name}' is empty or used twice", nameof(keys));
            if (k.W <= 0 || k.H <= 0 || k.X < 0 || k.Y < 0) throw new ArgumentException($"Key {k.Name} has no size", nameof(keys));
            maxBit = Math.Max(maxBit, k.Bit);
            w = Math.Max(w, k.X + k.W); h = Math.Max(h, k.Y + k.H);
        }
        Bytes = maxBit / 8 + 1;
        if (offset < 0 || offset + Bytes > InputFrame.MediaOffset)
            throw new ArgumentOutOfRangeException(nameof(offset), $"The keyboard's {Bytes} bytes at {offset} do not fit an input frame (bytes {InputFrame.MediaOffset}-{InputFrame.Size - 1} are the media command)");
        Name = name; Offset = offset; Keys = keys; Width = w; Height = h;
        _byBit = new KeyboardKey?[maxBit + 1];
        foreach (var k in keys) _byBit[k.Bit] = k;
        _byHost = new List<KeyboardKey>?[HidKeys.Count];
        foreach (var k in keys)
            foreach (int hk in k.DefaultHosts)
                if (hk is > 0 and < HidKeys.Count) (_byHost[hk] ??= []).Add(k);
    }

    readonly KeyboardKey?[] _byBit;
    readonly List<KeyboardKey>?[] _byHost;

    /// <summary>The device name.</summary>
    public string Name { get; }
    /// <summary>The first byte of the frame the key bits use.</summary>
    public int Offset { get; }
    /// <summary>Bytes the key bits use (from <see cref="Offset"/>).</summary>
    public int Bytes { get; }
    public IReadOnlyList<KeyboardKey> Keys { get; }
    /// <summary>The keyboard's size in key units (the right and bottom edges of its keys).</summary>
    public float Width { get; }
    public float Height { get; }
    /// <summary>Typing text (pasting, scripts): frames a key is held, frames between keys, and the extra pause after a line
    /// (the machine reads its keyboard about once a frame and needs time to take in a line).</summary>
    public int TypeHoldFrames { get; init; } = 2;
    public int TypeGapFrames { get; init; } = 2;
    public int TypeLineFrames { get; init; } = 10;

    /// <summary>The key with this bit, or null.</summary>
    public KeyboardKey? ByBit(int bit) => (uint)bit < (uint)_byBit.Length ? _byBit[bit] : null;

    /// <summary>The key with this name (case-insensitive), or null.</summary>
    public KeyboardKey? Find(string? name)
    {
        if (name == null) return null;
        foreach (var k in Keys) if (string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)) return k;
        return null;
    }

    /// <summary>The keys a host key presses by default (<see cref="KeyboardKey.Host"/>, <see cref="KeyboardKey.Host2"/>); empty for none.</summary>
    public IReadOnlyList<KeyboardKey> ForHost(int hid) => (uint)hid < HidKeys.Count && _byHost[hid] is { } l ? l : [];

    /// <summary>The key is down in the frame.</summary>
    public bool IsDown(in InputFrame frame, int bit) => (uint)bit < (uint)_byBit.Length && (frame[Offset + (bit >> 3)] & (1 << (bit & 7))) != 0;

    /// <summary>Presses or releases a key in the frame.</summary>
    public void Set(ref InputFrame frame, int bit, bool down)
    {
        if ((uint)bit >= (uint)_byBit.Length) return;
        int i = Offset + (bit >> 3);
        byte m = (byte)(1 << (bit & 7));
        frame[i] = down ? (byte)(frame[i] | m) : (byte)(frame[i] & ~m);
    }

    /// <summary>Any key is down in the frame.</summary>
    public bool AnyDown(in InputFrame frame)
    {
        for (int i = 0; i < Bytes; i++) if (frame[Offset + i] != 0) return true;
        return false;
    }

    /// <summary>Clears every key bit of the frame.</summary>
    public void Clear(ref InputFrame frame)
    {
        for (int i = 0; i < Bytes; i++) frame[Offset + i] = 0;
    }

    /// <summary>Copies (<paramref name="or"/> false) or adds the key bits of <paramref name="from"/> into <paramref name="to"/>.</summary>
    public void CopyKeys(in InputFrame from, ref InputFrame to, bool or)
    {
        for (int i = 0; i < Bytes; i++) to[Offset + i] = or ? (byte)(to[Offset + i] | from[Offset + i]) : from[Offset + i];
    }

    /// <summary>The keys down in the frame, in the order of <see cref="Keys"/>.</summary>
    public List<KeyboardKey> Held(in InputFrame frame)
    {
        var l = new List<KeyboardKey>();
        foreach (var k in Keys) if (IsDown(frame, k.Bit)) l.Add(k);
        return l;
    }

    /// <summary>The first key with a role, or null (the shift key that typing uses).</summary>
    public KeyboardKey? WithRole(KeyRole role)
    {
        foreach (var k in Keys) if (k.Role == role && !k.Locking) return k;
        foreach (var k in Keys) if (k.Role == role) return k;
        return null;
    }

    /// <summary>
    /// The keys to hold to type <paramref name="c"/>: a key that types it alone, else one that types it with shift (plus the shift
    /// key), else the same for the other case of a letter. Returns 0 when the keyboard cannot type it (the character is skipped).
    /// "\r" is typed as "\n" (Return); tabs as spaces when there is no Tab key.
    /// </summary>
    public int Plan(char c, Span<int> bits)
    {
        if (bits.Length < 2) throw new ArgumentException("Room for two keys is needed", nameof(bits));
        if (c == '\r') c = '\n';
        if (PlanExact(c, bits) is int n and > 0) return n;
        char other = char.IsUpper(c) ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c);
        if (other != c && PlanExact(other, bits) is int m and > 0) return m;
        if (c == '\t' && PlanExact(' ', bits) is int t and > 0) return t;
        return 0;
    }

    int PlanExact(char c, Span<int> bits)
    {
        foreach (var k in Keys) if (k.Chars.Contains(c, StringComparison.Ordinal)) { bits[0] = k.Bit; return 1; }
        var shift = WithRole(KeyRole.Shift);
        if (shift == null) return 0;
        foreach (var k in Keys)
            if (k.ShiftChars.Contains(c, StringComparison.Ordinal)) { bits[0] = shift.Bit; bits[1] = k.Bit; return 2; }
        return 0;
    }
}
