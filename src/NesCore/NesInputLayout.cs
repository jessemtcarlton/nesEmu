using NesCore.Systems;

namespace NesCore;

/// <summary>
/// The NES's <see cref="InputFrame"/>: the bytes of <see cref="PortInput"/> (pads 1-4 one byte each at offsets 0-3, turbo,
/// light gun, paddle, Power Pad, flags at offset 11 with <see cref="PortInput.FlagReset"/> / <see cref="PortInput.FlagPower"/>).
/// Netplay: the host contributes every device and setting of its frame, a client only its pad 1 and that pad's turbo bits.
/// </summary>
public sealed class NesInputLayout : InputLayout
{
    static readonly string[] PadButtons = { "A", "B", "Select", "Start", "Up", "Down", "Left", "Right" };

    /// <summary>The one instance (the layout has no per-console settings).</summary>
    public static readonly NesInputLayout Instance = new();

    NesInputLayout() : base(new[]
    {
        new InputPort("Player 1", PadButtons, 0, 1), new InputPort("Player 2", PadButtons, 1, 1),
        new InputPort("Player 3", PadButtons, 2, 1), new InputPort("Player 4", PadButtons, 3, 1),
    }, 11, PortInput.FlagReset, PortInput.FlagPower) { }

    /// <summary>What a player contributes: the host everything its sampler produced; a client only its Pad1 and its turbo bits.</summary>
    public static PortInput ForPlayer(int player, in PortInput live) =>
        player == 0 ? live : new PortInput { Pad1 = live.Pad1, Turbo = (byte)(live.Turbo & 3) };

    /// <summary>All sides compute this from identical inputs: player 1 = the host's input (every device), player k+1 = client k's
    /// Pad1 and turbo.</summary>
    public static PortInput Merge(ReadOnlySpan<PortInput> perPlayer)
    {
        var m = perPlayer[0];
        for (int k = 1; k < perPlayer.Length && k < 4; k++)
        {
            m[k] = perPlayer[k].Pad1;
            m.Turbo = (byte)((m.Turbo & ~(3 << (2 * k))) | ((perPlayer[k].Turbo & 3) << (2 * k)));
        }
        return m;
    }

    public override InputFrame ForPlayer(int player, in InputFrame live) => ForPlayer(player, PortInput.FromFrame(live)).ToFrame();

    public override InputFrame Merge(ReadOnlySpan<InputFrame> perPlayer)
    {
        Span<PortInput> pp = stackalloc PortInput[Math.Min(perPlayer.Length, 4)];
        for (int i = 0; i < pp.Length; i++) pp[i] = PortInput.FromFrame(perPlayer[i]);
        return Merge(pp).ToFrame();
    }
}
