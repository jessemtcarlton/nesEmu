namespace NesEmu;

/// <summary>
/// The controllers of a platform (Windows: XInput and Raw Input HID in src/NesEmu/InputDevices.cs; SDL elsewhere), in the
/// normalized layout of <see cref="PadState"/>. <see cref="Input"/> reads them once per emulated frame.
/// </summary>
public interface IPadBackend
{
    /// <summary>Connected controllers. Replaced, never mutated: safe to keep.</summary>
    PadDevice[] Connected { get; }

    /// <summary>Changes whenever a controller connects or disconnects.</summary>
    int Version { get; }

    /// <summary>Why some controllers are unavailable, for the status line; empty when all is well.</summary>
    string Status { get; }

    /// <summary>Reads the controllers that are polled rather than event-driven (any thread).</summary>
    void Poll();

    /// <summary>The player each controller drives changed (index = <see cref="Connected"/>): player lights, light bars.</summary>
    void ShowPlayers(PadDevice[] devs, int[][] assign, bool on);

    /// <summary>Sets a controller's motors (0-1); false when it cannot rumble.</summary>
    bool Rumble(PadDevice d, float strong, float weak);

    /// <summary>Rumble, lights and reconfiguring a controller are allowed (off in test runs, so they never touch a real pad).</summary>
    bool AllowOutput { get; }
}
