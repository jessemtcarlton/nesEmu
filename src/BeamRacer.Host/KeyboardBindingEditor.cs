using NesCore;
using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// The Controllers window's Keyboard tab in both desktop apps (the Windows app's KeyboardBindingControl, the cross-platform
/// app's KeyboardBindingView): the emulated keyboard's keys (from the core's <see cref="InputKeyboard"/>) and the PC keys
/// bound to each, by position (<see cref="HidKeys"/> usages). Click a key, then press the PC key for it (Esc cancels; one PC
/// key presses one machine key, so it leaves the key that had it); Clear and Default per key; Reset all. Every action returns
/// the status line. The views only draw the keys and pass clicks and keys here.
/// </summary>
public sealed class KeyboardBindingEditor(InputKeyboard keyboard, KeyboardBindings? bindings)
{
    public const string TabName = "Keyboard";
    public const string ViewTip = "Click a key, then press the PC key for it; Esc cancels. Right-click a key, or press the Menu key over it, to clear it or reset it.";
    public const string ResetTip = "Put every key of the computer keyboard back to its default.";
    public const string ClearItem = "Clear (no PC key)", DefaultItem = "Default";
    public const string WaitingText = "press…";

    /// <summary>The tab's help line for this machine.</summary>
    public static string Help(ConsoleSystem console) =>
        $"The {ConsoleSystems.Name(console)} keyboard: each key shows the PC keys that press it (by position on the PC keyboard). Click a key and press "
        + "the PC key for it; right-click (or, with no key waiting, the Menu key or Shift+F10) clears a key or goes back to its default. Keys bound to pads or hotkeys only reach the machine while the keyboard is captured (Scroll Lock).";

    public InputKeyboard Keyboard { get; } = keyboard ?? throw new ArgumentNullException(nameof(keyboard));

    /// <summary>The bindings as edited.</summary>
    public KeyboardBindings Bindings { get; private set; } = (bindings ?? KeyboardBindings.Defaults).Clone();

    /// <summary>The key waiting for its PC key, or null.</summary>
    public KeyboardKey? Waiting { get; private set; }

    /// <summary>The line under a key: its PC keys ("-" for none, "press…" while it waits).</summary>
    public string BoundText(KeyboardKey k)
    {
        var hosts = Bindings.For(k);
        return k == Waiting ? WaitingText : hosts.Length == 0 ? "-" : string.Join(" ", hosts.Select(HidKeys.Name));
    }

    public bool IsBound(KeyboardKey k) => Bindings.For(k).Length > 0;

    /// <summary>The key under a point, in key units (the keyboard is <see cref="InputKeyboard.Width"/> by <see cref="InputKeyboard.Height"/>).</summary>
    public KeyboardKey? KeyAt(float x, float y) => Keyboard.Keys.FirstOrDefault(k => x >= k.X && x < k.X + k.W && y >= k.Y && y < k.Y + k.H);

    public string Wait(KeyboardKey k)
    {
        ArgumentNullException.ThrowIfNull(k);
        Waiting = k;
        return $"Press the PC key for {k.Label} (Esc cancels)";
    }

    public void StopWaiting() => Waiting = null;

    public string Clear(KeyboardKey k)
    {
        ArgumentNullException.ThrowIfNull(k);
        Bindings.Set(k, []);
        Waiting = null;
        return $"{k.Label}: no PC key";
    }

    public string Default(KeyboardKey k)
    {
        ArgumentNullException.ThrowIfNull(k);
        Bindings.Set(k, k.DefaultHosts);
        Waiting = null;
        return $"{k.Label}: back to {string.Join(" / ", Bindings.For(k).Select(HidKeys.Name))}";
    }

    public string ResetAll()
    {
        Bindings = KeyboardBindings.Defaults;
        Waiting = null;
        return "Keyboard: every key back to its default PC key";
    }

    /// <summary>A PC key went down while a key waits: <paramref name="escape"/> cancels, a usage of 0 cannot be used, any other
    /// binds (taken from the key that had it). Null when no key waits (the key is not for this tab).</summary>
    public string? Take(int hid, bool escape)
    {
        if (Waiting is not { } k) return null;
        if (escape) { Waiting = null; return "Cancelled"; }
        if (hid == 0) return "That key cannot be used";
        foreach (var other in Keyboard.Keys)
            if (other != k && Bindings.For(other).Contains(hid)) Bindings.Set(other, [.. Bindings.For(other).Where(h => h != hid)]);
        Bindings.Set(k, [hid]);
        Waiting = null;
        return $"{k.Label} = {HidKeys.Name(hid)}";
    }
}
