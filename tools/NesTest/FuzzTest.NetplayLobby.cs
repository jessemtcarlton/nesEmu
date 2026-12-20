using System.Text;
using GbCore;
using NesCore;
using NesCore.NetplayContent;
using NesCore.Systems;

/// <summary>
/// fuzz target "netplaylobby": protocol 8's lobby messages (Join, Hello, Request on the host; Game and Chunk on a joiner) mutated
/// and sent with the right sequence numbers by <see cref="NetplayRaw"/> peers on a simulated network, so that they reach the
/// parsers. Anything thrown out of <see cref="NetplaySession.Service"/>, or a host that closes its lobby, is a finding.
/// </summary>
static class NetplayLobbyFuzz
{
    static byte[]? _file, _patch;

    static (byte[] File, byte[] Patch) Game()
    {
        _file ??= StateCompatTest.MakeRom();
        if (_patch == null)
        {
            var p = new List<byte>("PATCH"u8.ToArray()) { 0, 0, 0x20, 0, 4, 1, 2, 3, 4 };
            p.AddRange("EOF"u8.ToArray());
            _patch = p.ToArray();
        }
        return (_file, _patch);
    }

    sealed class ServiceFault(Exception inner) : Exception("Service() threw " + inner.GetType().Name + ": " + inner.Message, inner);

    static void Service(NetplaySession s)
    {
        try { s.Service(); }
        catch (Exception e) { throw new ServiceFault(e); }
    }

    static byte[] Mutate(Random r, byte[] m)
    {
        var d = (byte[])m.Clone();
        int n = 1 + r.Next(5);
        for (int i = 0; i < n && d.Length > 1; i++)
            switch (r.Next(6))
            {
                case 0: d[1 + r.Next(d.Length - 1)] = (byte)r.Next(256); break; // keep the message type
                case 1: d[1 + r.Next(d.Length - 1)] ^= (byte)(1 << r.Next(8)); break;
                case 2: Array.Resize(ref d, 1 + r.Next(d.Length)); break;
                case 3:
                {
                    byte[][] bad = { new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01 }, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x0F }, new byte[] { 0xFF, 0xFF, 0xFF, 0x7F } };
                    var s = bad[r.Next(bad.Length)]; int at = 1 + r.Next(d.Length - 1);
                    for (int k = 0; k < s.Length && at + k < d.Length; k++) d[at + k] = s[k];
                    break;
                }
                case 4: { int at = 1 + r.Next(d.Length - 1); for (int k = 0; k < 4 && at + k < d.Length; k++) d[at + k] = 0xFF; break; }
                default: if (d.Length < 20000) { Array.Resize(ref d, d.Length + r.Next(64)); } break;
            }
        return d;
    }

    public static void Run(byte[] input)
    {
        var r = new Random(input.Length == 0 ? 0 : BitConverter.ToInt32(System.Security.Cryptography.SHA256.HashData(input)));
        var (file, patch) = Game();
        var net = new SimNet(r.Next(), 3, 2, 0);

        // ---- the host's side: a hostile joiner
        var hn = new Nes(); hn.LoadCartridge(Cartridge.Load(hn, file, "game.nes", patch, "hack.ips"));
        var game = NetplayHostGame.Create(ConsoleSystem.Nes, ((IConsoleCore)hn).ContentCrc, hn.Cart!.Image!, file, "C:/x/Game (USA).nes", patch, "hack.ips", null, true);
        using var host = NetplaySession.CreateHost(new SimTransport(net, 0), hn, new object(),
            new NetplayOptions { Players = 2, PlayerName = "H", Game = game, ClockMs = () => net.Now, ManualService = true, LobbyJoinSeconds = 5 });
        var atk = new NetplayRaw(net, 10, 0);
        var join = NetplayRaw.Join("Fuzz", 1);
        atk.Send(0, r.Next(3) == 0 ? Mutate(r, join) : join);
        for (int t = 0; t < 40; t++) { net.Now += 1; Service(host); atk.Drain(true); }
        ulong cookie = atk.Cookie ?? 0;
        var hello = new byte[1 + 8 + 4 + 1 + 32];
        hello[0] = NetplayRaw.MHello; BitConverter.TryWriteBytes(hello.AsSpan(1), cookie);
        BitConverter.TryWriteBytes(hello.AsSpan(9), ((IConsoleCore)hn).ContentCrc);
        GameContent.Sha256(hn.Cart.Image!).CopyTo(hello, 14);
        byte[][] bodies = { join, hello, NetplayRaw.Request(cookie, 1), NetplayRaw.Request(cookie, 2), NetplayRaw.Request(cookie, (byte)r.Next(256)) };
        int rounds = 1 + r.Next(6);
        for (int k = 0; k < rounds; k++)
        {
            var m = bodies[r.Next(bodies.Length)];
            if (r.Next(4) != 0) m = Mutate(r, m);
            if (r.Next(5) == 0) atk.Seq += (uint)r.Next(3); // out of order: held early or ignored
            atk.Send(atk.RecvNext, m);
            for (int t = 0; t < 30; t++) { net.Now += 1; Service(host); atk.Drain(true); }
        }
        if (host.Closed) throw new InvalidOperationException("the host closed its lobby: " + host.CloseReason);

        // ---- a joiner's side: a hostile host answering Join with a mutated Game, then mutated chunks
        var net2 = new SimNet(r.Next(), 3, 2, 0);
        var evil = new NetplayRaw(net2, 0, 1);
        var pv = new TestGameProvider { Receive = r.Next(2) == 0, Keep = r.Next(2) == 0 };
        pv.Add("mine.nes", file);
        using var client = NetplaySession.CreateJoin(new SimTransport(net2, 1), 0, pv.Nes, pv.Lock,
            new NetplayOptions { Provider = pv, PlayerName = "C", ClockMs = () => net2.Now, ManualService = true, TransferTimeoutSeconds = 2, QuestionTimeoutSeconds = 1 });
        for (int t = 0; t < 20; t++) { net2.Now += 1; Service(client); evil.Drain(true); }
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) { w.Write(NetplayRaw.MGame); w.Write(0x1234UL); game.Offer.Write(w); }
        var gameMsg = ms.ToArray();
        evil.Send(evil.RecvNext, r.Next(3) == 0 ? gameMsg : Mutate(r, gameMsg));
        var data = r.Next(2) == 0 ? patch : game.Image;
        byte kind = (byte)(data == patch ? 1 : 2);
        for (int at = 0, k = 0; k < 8 && !client.Closed; k++)
        {
            for (int t = 0; t < 30; t++) { net2.Now += 1; Service(client); evil.Drain(true); }
            int n = Math.Min(8192, Math.Max(0, data.Length - at));
            var c = new byte[12 + n];
            c[0] = NetplayRaw.MChunk; c[1] = kind;
            BitConverter.TryWriteBytes(c.AsSpan(2), data.Length); BitConverter.TryWriteBytes(c.AsSpan(6), at); BitConverter.TryWriteBytes(c.AsSpan(10), (ushort)n);
            data.AsSpan(at, n).CopyTo(c.AsSpan(12));
            evil.Send(evil.RecvNext, r.Next(3) == 0 ? Mutate(r, c) : c);
            at += n;
        }
        for (int t = 0; t < 200 && !client.Closed; t++) { net2.Now += 5; Service(client); evil.Drain(true); Thread.Yield(); }
    }
}

/// <summary>fuzz target "gbrom": the Game Boy loader (file, zip, header) and two frames of a cartridge that loaded.</summary>
static class GbRomFuzz
{
    public static List<byte[]> Corpus()
    {
        var list = new List<byte[]>();
        string dir = Path.Combine("testroms", "gb");
        if (Directory.Exists(dir))
            foreach (var f in Directory.EnumerateFiles(dir, "*.gb*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Take(24))
                if (new FileInfo(f).Length <= 1 << 20) list.Add(File.ReadAllBytes(f));
        var tiny = new byte[0x8000]; tiny[0x147] = 0; tiny[0x148] = 0; // ROM only, 32 KB
        list.Add(tiny);
        return list;
    }

    public static void Run(byte[] d)
    {
        var file = GbRomFile.Read(d, "fuzz.gb");
        var gb = new GameBoy();
        gb.Load(file.Image, null);
        gb.RunFrame(); gb.RunFrame();
    }
}
