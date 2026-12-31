using NesCore;
using NesCore.Systems;
using NesEmu;
using Ps1Core;

// The desktop's input code (BeamRacer.Host Input.Apply) driving a PlayStation: players 3-8 on two multitaps through the device
// sampler (DeviceSampler.SetPort, then Fill into the layout's ports), and pad 2's right stick through the sampler's tail, into a
// core whose multitap sockets and pad 2 then read them.
static partial class FrontendTest
{
    /// <summary>A platform with the keys of <see cref="Held"/> down and the window in front; no controllers.</summary>
    sealed class KeysPlatform : IHostPlatform
    {
        readonly MediaHostileTest.HeadlessPlatform _rest = new();
        public readonly HashSet<int> Held = [];
        sealed class Reader(HashSet<int> held) : KeyReader { public override bool Down(int vk) => held.Contains(vk); }
        public KeysPlatform() => Keys = new Reader(Held);
        public KeyReader Keys { get; }
        public bool AppActive() => true;
        public bool CursorPosition(out int x, out int y) => _rest.CursorPosition(out x, out y);
        public IPadBackend Pads => _rest.Pads;
        public IPositionalKeys PositionalKeys => _rest.PositionalKeys;
        public IHostAudio OpenAudio(int preferredRate) => _rest.OpenAudio(preferredRate);
        public IHostCamera CreateCamera(int width, int height) => _rest.CreateCamera(width, height);
        public NesCore.Video.IVideoSink CreateVideoWriter(string path) => _rest.CreateVideoWriter(path);
        public bool CompositorRefresh(out double hz) => _rest.CompositorRefresh(out hz);
    }

    /// <summary>The frame the desktop makes for the PlayStation with keyboard profile 1 driving only <paramref name="player"/>, the
    /// keys of <paramref name="rows"/> held and multitaps in both ports (Input.Apply, then the host's ForCore steps).</summary>
    static InputFrame DesktopPs1Frame(int player, params NesButton[] rows)
    {
        var m = InputMap.Defaults();
        for (int p = 0; p < InputMap.Players; p++) { m.Player[p].Keyboard = 0; m.Player[p].Controller = ""; }
        m.Player[player].Keyboard = 1;
        var platform = new KeysPlatform();
        foreach (var r in rows) platform.Held.Add(m.Keyboard[0][(int)r, 0].Code);
        var dev = new DeviceSampler();
        var input = new Input(platform) { DeviceSink = dev, Resolver = new InputResolver(m) };
        var s = new InputSampler();
        input.Apply(s, new InputConfig(), false, ConsoleSystem.PlayStation);
        dev.SetPlug(0, Sio.PlugMultitap);
        dev.SetPlug(1, Sio.PlugMultitap);
        var q = Ps1PadFrame.Frame(s.Sample());
        q.Tail = InputTail.WithKeysAndMedia(q.Tail, new InputTail(), null); // the host's WithTail (no keyboard, no media command)
        var f = q.ToFrame();
        dev.Fill(ref f, Ps1InputLayout.Instance); // the host's WithDevices
        return f;
    }

    static void DesktopPs1Multitap()
    {
        // wire bits (psx-spx "Controllers"): Up 4, L1 10; the multitap's long reply holds each socket's keys, 0 = pressed
        const ushort Pressed = unchecked((ushort)(~(1 << 4 | 1 << 10) | 0x06)), Idle = 0xFFFF;
        for (int player = 2; player < 8; player++)
        {
            var f = DesktopPs1Frame(player, NesButton.Up, NesButton.PsL1);
            var ps = InputDevTest.Ps1With(f);
            bool others = true;
            for (int o = 0; o < 8; o++)
                if (o != player && o > 1) others &= InputDevTest.Ps1SocketKeys(ps.Machine, o / 4, o % 4) == Idle;
            ushort got = InputDevTest.Ps1SocketKeys(ps.Machine, player / 4, player % 4);
            Check($"desktop: PlayStation player {player + 1}'s Up and L1 reach multitap {player / 4 + 1}'s socket {(char)('A' + player % 4)}", got == Pressed && others, $"keys {got:X4}");
        }
        // pad 2's right stick: profile 1's right stick keys (I up) for player 2 push it all the way, into bytes 51-52
        var g = DesktopPs1Frame(1, NesButton.PsRStickUp);
        var p2 = new Playstation();
        Ps1Test.Boot(p2.Machine, 0x1000FFFF, 0);
        p2.ApplyInput(g);
        Check("desktop: player 2's right stick up reaches pad 2's right stick", (sbyte)g[Ps1InputLayout.Pad2RightStickByte + 1] == -127 && p2.Machine.Sio.Sticks[5] == 0x80 - 127,
            $"byte 52 {(sbyte)g[52]}, wire {p2.Machine.Sio.Sticks[5]:X2}");
    }
}
