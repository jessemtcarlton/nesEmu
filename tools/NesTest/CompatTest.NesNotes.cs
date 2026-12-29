using NesCore;

// The NES sweep's per-game starts: games the scripted pad (ScriptedInput) cannot get past, each with the input it needs and
// where that came from. A game without a note gets the scripted pad alone. The devices come from the header's expansion device
// byte (InputConfig.FromHeader), as Choose devices by the game does in the apps.
static partial class CompatTest
{
    /// <summary>A note's input for frame f: it changes the frame's input (and may act on the console, a disk swap).</summary>
    delegate void SweepStart(int f, Nes nes, ref PortInput input);

    static readonly byte[] VegasPlan = Plan(2700, (900, Controller.Start), (1150, Controller.A), (1300, Controller.Down), (1360, Controller.A),
        (1500, Controller.A), (1560, Controller.Down), (1620, Controller.Down), (1680, Controller.Down), (1740, Controller.Down),
        (1800, Controller.Right), (1860, Controller.Right), (1920, Controller.Right), (1980, Controller.Right), (2040, Controller.Right),
        (2100, Controller.Right), (2160, Controller.Right), (2220, Controller.A), (2320, Controller.Up), (2380, Controller.A), (2480, Controller.A), (2580, Controller.A),
        (2680, Controller.Start));

    /// <summary>A pad for the first <paramref name="frames"/> frames: each press held 8 frames, nothing else.</summary>
    static byte[] Plan(int frames, params (int Frame, byte Buttons)[] presses)
    {
        var b = new byte[frames];
        foreach (var (f, k) in presses) for (int i = f; i < f + 8 && i < frames; i++) b[i] = k;
        return b;
    }

    static void MahjongStart(int f, Nes nes, ref PortInput p)
    {
        int b = (p.Pad1 & Controller.Start) != 0 ? 1 << JissenMahjong.Start : 0;
        if ((p.Pad1 & Controller.A) != 0) b |= 1; // tile A
        JissenMahjong.ToInput(ref p, b);
    }

    /// <summary>Per game (the file name without its extension): the start the scripted pad cannot do, and its source.</summary>
    static readonly Dictionary<string, (SweepStart Start, string Source)> NesSweepNotes = new(StringComparer.Ordinal)
    {
        // its title screen waits for Start on controller 2 (its manual); with it Super Mario Bros. starts in the sweep
        ["Nintendo World Championships 1990 (USA) (Competition Cart)"] = (static (int f, Nes _, ref PortInput p) =>
        {
            if (f >= 240 && f % 600 < 8) p.Pad2 |= Controller.Start;
        }, "its manual: Start on controller 2"),
        // its name screen wants a name registered and chosen (seen in the game): Start, STORY, Down to "register", A, one letter,
        // Down 4 and Right 7 to (END), A, then Up, A and A to choose it, Start; the scripted pad takes over after that
        ["Vegas Connection - Casino kara Ai o Komete (Japan)"] = (static (int f, Nes _, ref PortInput p) =>
        {
            if (f < VegasPlan.Length) p.Pad1 = VegasPlan[f];
        }, "the name screen; seen in the game"),
        // both read only the Jissen Mahjong controller (the header plugs it in): the scripted Start and A go to its Start and
        // its first tile
        ["Ide Yousuke Meijin no Jissen Mahjong (Japan) (Rev 1)"] = (MahjongStart, "the header's expansion device"),
        ["Ide Yousuke Meijin no Jissen Mahjong II (Japan)"] = (MahjongStart, "the header's expansion device"),
        // the game asks on screen for side B once side A has loaded: the sweep turns the disk over when it does
        ["Konamic Ice Hockey (Japan)"] = (static (int f, Nes nes, ref PortInput _) =>
        {
            if (f == 700 && nes.Cart?.Mapper is NesCore.Mappers.FdsMapper fds && fds.CurrentSide == 0) fds.SwitchSide(1);
        }, "the game's own request for side B"),
    };
}
