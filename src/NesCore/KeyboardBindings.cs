using System.Text;
using NesCore.Systems;

namespace NesCore;

/// <summary>
/// The user's mapping of host keys (<see cref="HidKeys"/>) to one emulated keyboard's keys: the keyboard's defaults
/// (<see cref="KeyboardKey.Host"/>, <see cref="KeyboardKey.Host2"/>, the key in the same place on a PC) with the user's changes on
/// top. Stored per system as text, <c>Name=hid,hid;Name2=;...</c> (hex ids; an empty list unbinds the key; keys not listed keep
/// their defaults), so a keyboard that gains keys later keeps working with old settings.
/// </summary>
public sealed class KeyboardBindings
{
    readonly Dictionary<string, int[]> _changed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The bindings with no changes.</summary>
    public static KeyboardBindings Defaults => new();

    /// <summary>The host keys bound to a key (its defaults unless the user changed them).</summary>
    public int[] For(KeyboardKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (_changed.TryGetValue(key.Name, out var l)) return l;
        return key.Host2 != 0 ? [key.Host, key.Host2] : key.Host != 0 ? [key.Host] : [];
    }

    /// <summary>Binds a key to these host keys (empty = no host key); binding its defaults removes the change.</summary>
    public void Set(KeyboardKey key, IReadOnlyList<int> hosts)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(hosts);
        var l = hosts.Where(h => h is > 0 and < HidKeys.Count).Distinct().ToArray();
        int[] def = key.Host2 != 0 ? [key.Host, key.Host2] : key.Host != 0 ? [key.Host] : [];
        if (l.SequenceEqual(def)) _changed.Remove(key.Name); else _changed[key.Name] = l;
    }

    /// <summary>Back to the keyboard's defaults.</summary>
    public void Reset() => _changed.Clear();

    /// <summary>Nothing changed from the defaults.</summary>
    public bool IsDefault => _changed.Count == 0;

    /// <summary>For each host key, the bits of the emulated keys it presses (index = <see cref="HidKeys"/> id; null = none).</summary>
    public int[]?[] Resolve(InputKeyboard keyboard)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        var lists = new List<int>?[HidKeys.Count];
        foreach (var k in keyboard.Keys)
            foreach (int h in For(k))
                if (h is > 0 and < HidKeys.Count) (lists[h] ??= []).Add(k.Bit);
        var r = new int[]?[HidKeys.Count];
        for (int i = 0; i < r.Length; i++) r[i] = lists[i]?.ToArray();
        return r;
    }

    /// <summary>The text form (see the class summary); "" when nothing changed.</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var (name, hosts) in _changed.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (sb.Length > 0) sb.Append(';');
            sb.Append(name).Append('=').Append(string.Join(",", hosts.Select(h => h.ToString("X2", System.Globalization.CultureInfo.InvariantCulture))));
        }
        return sb.ToString();
    }

    /// <summary>Reads the text form; parts that do not parse are skipped (settings files are user-editable).</summary>
    public static KeyboardBindings Parse(string? text)
    {
        var b = new KeyboardBindings();
        if (string.IsNullOrWhiteSpace(text)) return b;
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0 || b._changed.Count >= 512) continue;
            var hosts = new List<int>();
            foreach (var h in part[(eq + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (int.TryParse(h, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out int v) && v is > 0 and < HidKeys.Count)
                    hosts.Add(v);
            string name = part[..eq].Trim();
            if (name.Length is > 0 and <= 32) b._changed[name] = [.. hosts.Distinct()];
        }
        return b;
    }

    public KeyboardBindings Clone() => Parse(ToString());
}
