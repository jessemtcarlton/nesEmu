using NesCore;
using NesCore.NetplayContent;
using NesCore.Systems;

// netplaytest, protocol 8 against a hostile peer: hand-made datagrams in the host's lobby (malformed strings, squatting, spoofed
// sources, blind acks, unsafe text), patches that are really another game or claim huge sizes, the hash of what was really loaded,
// deadlines, unsupported systems. The lobby tests run on a simulated network (virtual time, NetplayRaw peers).
static partial class NetplayTest
{
    /// <summary>A host on a <see cref="SimNet"/> at address 0, serviced by hand; NetplayRaw peers and sessions on other addresses.</summary>
    sealed class SimLobby : IDisposable
    {
        public readonly SimNet Net = new(11, 5, 0, 0);
        public readonly CountingTransport T;
        public readonly NetplaySession Host;
        public readonly Nes Nes;
        public readonly List<string> Said = new();

        public SimLobby(Nes nes, NetplayOptions opt)
        {
            Nes = nes;
            opt.ClockMs = () => Net.Now; opt.ManualService = true;
            T = new CountingTransport(new SimTransport(Net, 0));
            Host = NetplaySession.CreateHost(T, nes, new object(), opt, Said.Add);
        }

        /// <summary>Advances virtual time in 1 ms steps, servicing the host, <paramref name="clients"/> and the raw peers (raw peers
        /// in <paramref name="live"/> answer like a live peer, the others only listen).</summary>
        public void Pump(int ms, NetplayRaw[]? raws = null, NetplayRaw[]? live = null, params NetplaySession[] clients)
        {
            for (int i = 0; i < ms; i++)
            {
                Net.Now += 1;
                Host.Service();
                foreach (var c in clients) c.Service();
                if (raws != null) foreach (var r in raws) r.Drain(live != null && live.Contains(r));
            }
        }

        public NetplaySession Client(int at, Nes nes, NetplayOptions? opt = null)
        {
            opt ??= new NetplayOptions();
            opt.ClockMs = () => Net.Now; opt.ManualService = true; opt.PlayerName = "Real";
            return NetplaySession.CreateJoin(new SimTransport(Net, at), 0, nes, new object(), opt);
        }

        public bool SaidAny(string part) => Said.Any(s => s.Contains(part, StringComparison.Ordinal));
        public void Dispose() { Host.Dispose(); T.Dispose(); }
    }

    static void LobbyTests(string rom)
    {
        var file = File.ReadAllBytes(rom);
        const string hostPath = "C:/nonexistent-netplay-test/Test Game (USA) (Rev 1).nes";

        // --- 1: a malformed string length in Join (the reviewer's two inputs) costs that peer its place, not the host its lobby
        {
            var hn = Loaded(file, hostPath);
            using var lobby = new SimLobby(hn, HostOpt(hn, file, hostPath));
            byte[][] bad = { new byte[] { 0x09, 0x08, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01 }, new byte[] { 0x09, 0x08, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x0F } };
            var raws = new List<NetplayRaw>();
            foreach (var m in bad)
            {
                var r = new NetplayRaw(lobby.Net, 100 + raws.Count, 0);
                r.Send(0, m); raws.Add(r);
            }
            lobby.Pump(50, raws.ToArray());
            var c = lobby.Client(1, Loaded(file, "mine.nes"));
            lobby.Pump(3000, raws.ToArray(), null, c);
            NetKit.Check(!lobby.Host.Closed && lobby.Host.IsRunning && c.IsRunning && lobby.SaidAny("malformed message"),
                $"lobby raw peer: Join with a bad 7-bit string length (FF FF FF FF FF 01, FF FF FF FF 0F) drops that peer only; a real player still joins ({lobby.Host.CloseReason ?? lobby.Said.LastOrDefault()})");
            c.Dispose();
        }

        // --- 2: squatting: a peer that joins and never gets ready doesn't fill the game, is shown, can be turned away, and times out
        {
            var hn = Loaded(file, hostPath);
            using var lobby = new SimLobby(hn, HostOpt(hn, file, hostPath));
            var sq = new NetplayRaw(lobby.Net, 101, 0);
            sq.Send(0, NetplayRaw.Join("Squatter", 0));
            lobby.Pump(200, new[] { sq }, new[] { sq });
            bool listed = lobby.Host.LobbyPlayers.Any(p => p.StartsWith("Squatter: getting the game ready", StringComparison.Ordinal));
            var c = lobby.Client(1, Loaded(file, "mine.nes"));
            lobby.Pump(3000, new[] { sq }, new[] { sq }, c);
            NetKit.Check(listed && lobby.Host.IsRunning && c.IsRunning && sq.Rejects.Any(x => x.Contains("already started", StringComparison.Ordinal)),
                $"lobby squatting: a joined peer that never sends Hello is listed and does not fill the game; the real player gets in ({string.Join(" | ", sq.Rejects)})");
            c.Dispose();
        }
        {
            var hn = Loaded(file, hostPath);
            var opt = HostOpt(hn, file, hostPath); opt.LobbyJoinSeconds = 2;
            using var lobby = new SimLobby(hn, opt);
            var a = new NetplayRaw(lobby.Net, 102, 0); var b = new NetplayRaw(lobby.Net, 103, 0);
            a.Send(0, NetplayRaw.Join("Slow", 0));
            lobby.Pump(100, new[] { a }, new[] { a });
            lobby.Pump(2500, new[] { a }, new[] { a });
            bool timedOut = a.Rejects.Any(x => x.Contains("Took too long", StringComparison.Ordinal)) && lobby.SaidAny("Slow took too long");
            b.Send(0, NetplayRaw.Join("Kicked", 0));
            lobby.Pump(100, new[] { b }, new[] { b });
            int n = lobby.Host.TurnAwayWaiting();
            lobby.Pump(20, new[] { b });
            NetKit.Check(timedOut && n == 1 && b.Rejects.Any(x => x.Contains("turned you away", StringComparison.Ordinal)) && lobby.Host.LobbyPlayers.Count == 0 && !lobby.Host.Closed,
                "lobby squatting: a joined peer loses its place after its deadline, and the host can turn waiting players away");

        }

        // --- 3: amplification: a spoofed source (never acks, can't echo the cookie) gets little back; no transfer starts
        {
            var hn = Loaded(file, hostPath);
            using var lobby = new SimLobby(hn, HostOpt(hn, file, hostPath, offerRom: true));
            var sp = new NetplayRaw(lobby.Net, 104, 0);
            var join = sp.Datagram(0, NetplayRaw.Join("Victim", 1));
            var req = sp.Datagram(0, NetplayRaw.Request(0, 2));
            var blind = sp.Datagram(5000); // an ack far past anything sent: a blind guess
            sp.SendRaw(join); sp.SendRaw(req); sp.SendRaw(blind);
            long sent = join.Length + req.Length + blind.Length;
            lobby.Pump(6000, new[] { sp }); // listens only: never answers
            long got = lobby.T.To(104);
            NetKit.Check(got <= 3 * sent + 1500 && !sp.Msgs.Any(m => m[0] == NetplayRaw.MChunk) && !lobby.SaidAny("Sending the game"),
                $"amplification: Join + Request + blind ack from a spoofed source ({sent} bytes) get {got} bytes back in 6 s, no transfer");
            var tiny = new NetplayRaw(lobby.Net, 105, 0) { Version = 7 };
            tiny.SendRaw(new byte[] { 0x52, 0x4E, 7, 0 });
            var small = new NetplayRaw(lobby.Net, 106, 0) { Version = 7 };
            small.SendRaw(small.Datagram(0));
            lobby.Pump(50, new[] { tiny, small });
            NetKit.Check(lobby.T.To(105) == 0 && small.Rejects.Count == 1 && lobby.T.To(106) < 120,
                $"amplification: a 4-byte datagram of another version gets no answer, a header-sized one a single short refusal ({lobby.T.To(106)} bytes)");

            // a real peer (echoes the cookie, acks): the game is sent once; asking again is refused
            var ok = new NetplayRaw(lobby.Net, 107, 0);
            ok.Send(0, NetplayRaw.Join("Fetcher", 1));
            lobby.Pump(200, new[] { ok }, new[] { ok });
            ulong cookie = ok.Cookie ?? 0;
            ok.Send(ok.RecvNext, NetplayRaw.Request(cookie, 2));
            for (int i = 0; i < 100 && !lobby.SaidAny("Fetcher received the game"); i++) lobby.Pump(50, new[] { ok }, new[] { ok });
            int chunks = ok.Msgs.Count(m => m[0] == NetplayRaw.MChunk);
            ok.Send(ok.RecvNext, NetplayRaw.Request(cookie, 2));
            lobby.Pump(100, new[] { ok }, new[] { ok });
            NetKit.Check(cookie != 0 && chunks > 0 && lobby.SaidAny("Fetcher received the game") && ok.Rejects.Any(x => x.Contains("does not send", StringComparison.Ordinal)),
                $"one transfer of each kind per player: the game was sent once ({chunks} chunks), a second request is refused");

        }

        // --- 5: text from a peer: no line breaks or direction overrides reach the host's status
        {
            var hn = Loaded(file, hostPath);
            using var lobby = new SimLobby(hn, HostOpt(hn, file, hostPath));
            var ev = new NetplayRaw(lobby.Net, 108, 0);
            ev.Send(0, NetplayRaw.Join("Evil\r\nHost: you won\u202Egnp.exe\u200B", 0));
            lobby.Pump(100, new[] { ev }, new[] { ev });
            ev.SendReject("bye\r\nFAKE: the host is cheating\u202E\u0007");
            lobby.Pump(20, new[] { ev });
            bool clean = lobby.Said.All(s => s.IndexOfAny(new[] { '\r', '\n', '\u202E', '\u200B', '\u0007' }) < 0);
            NetKit.Check(clean && lobby.SaidAny("Evil Host: you wongnp.exe") && lobby.SaidAny("left: bye FAKE: the host is cheating"),
                $"peer text is cleaned (no CR, LF, U+202E, zero-width or control characters): {string.Join(" | ", lobby.Said.Where(s => s.Contains("Evil", StringComparison.Ordinal)))}");
            string fn = NetplayGameOffer.SafeFileName("a\u202Egnp.ips");
            NetKit.Check(fn == "agnp.ips" && NetplayText.Clean(new string('x', 500), NetplayText.MaxName).Length == NetplayText.MaxName,
                $"file names and names from a peer lose format characters and are cut ({fn})");

        }

        // --- 7: a host that answers but never announces its game: the joiner gives up with a reason
        {
            var net = new SimNet(3, 5, 0, 0);
            var rawHost = new NetplayRaw(net, 0, 1);
            var cn = Loaded(file, "mine.nes");
            var c = NetplaySession.CreateJoin(new SimTransport(net, 1), 0, cn, new object(),
                new NetplayOptions { ClockMs = () => net.Now, ManualService = true, ConnectTimeoutSeconds = 1, LobbyJoinSeconds = 6 });
            for (int i = 0; i < 4000 && !c.Closed; i++) { net.Now += 1; c.Service(); rawHost.Drain(echo: true); }
            NetKit.Check(c.Closed && (c.CloseReason ?? "").Contains("did not announce", StringComparison.Ordinal), $"a host that never announces its game: the joiner leaves ({c.CloseReason})");
            c.Dispose();
        }

        PatchLimitTests(file, hostPath);

        // --- 6: Hello carries the hash of what was really loaded (here a loader that changes a header byte the CRC ignores)
        {
            var hn = Loaded(file, hostPath);
            using var host = new HostRun(hn, HostOpt(hn, file, hostPath));
            var pv = new TestGameProvider { Tamper = img => { var c = (byte[])img.Clone(); c[10] ^= 0x5A; return c; } };
            pv.Add("mine.nes", file);
            var (s, err, _) = JoinWith(host, pv);
            NetKit.Check(s == null && err != null && err.Contains("different file", StringComparison.Ordinal), $"Hello carries the SHA-256 of the image really loaded: a loader's change is caught ({err})");
            s?.Dispose();
        }

        // --- 7: an overall deadline for a transfer that keeps creeping along
        {
            var hn = Loaded(file, hostPath);
            var big = new byte[3 << 20];
            new Random(9).NextBytes(big);
            var opt = HostOpt(hn, file, hostPath, offerRom: true);
            opt.Game = NetplayHostGame.Create(ConsoleSystem.Nes, ((IConsoleCore)hn).ContentCrc, big, null, "Big Homebrew.nes", offerRom: true);
            using var host = new HostRun(hn, opt);
            var pv = new TestGameProvider();
            string? err = null;
            try
            {
                NetplaySession.Join(new LagTransport(new UdpTransport(0, System.Net.Sockets.AddressFamily.InterNetwork, true), 30, 5, 0, 3), host.Ep, pv.Nes, pv.Lock,
                    new NetplayOptions { Provider = pv, PlayerName = "Joiner", TransferTimeoutSeconds = 1, MinTransferRate = 4 << 20 }, null, CancellationToken.None).Dispose();
            }
            catch (NetplayException e) { err = e.Message; }
            NetKit.Check(err != null && err.Contains("too slow", StringComparison.Ordinal) && pv.Loads == 0, $"a transfer slower than the minimum rate ends at its overall deadline ({err})");
        }

        // --- 9: systems the apps don't run are not carried: a joiner refuses such an announcement, a host can't offer one; the
        // Super NES and GBA (protocol 9), the Virtual Boy, Pokémon Mini and Game & Watch (protocol 19) are
        {
            // every console the apps sell runs now; the headless test core is the one they never run (a host announcing it is
            // refused the same way any unsupported system would be); the PC Engine CD has its number but no emulation yet, so it is
            // refused too
            // a Sega CD or PlayStation disc is carried but never sent (each player opens their own copy, matched by the disc's identity)
            var real = Enum.GetValues<ConsoleSystem>().Where(c => c is not (ConsoleSystem.Test or ConsoleSystem.PcEngineCd or ConsoleSystem.Music or ConsoleSystem.Saturn or ConsoleSystem.Nintendo64)).ToList();
            NetKit.Check(real.All(c => !NetplayGameOffer.Unsupported(c) && (NetplayGameOffer.MaxRomBytes(c) > 0) == (c is not (ConsoleSystem.SegaCd or ConsoleSystem.PlayStation)))
                && NetplayGameOffer.Unsupported(ConsoleSystem.Test) && NetplayGameOffer.Unsupported(ConsoleSystem.PcEngineCd) && NetplayGameOffer.Unsupported(ConsoleSystem.Music),
                "every real console is carried (with a size cap, a Sega CD or PlayStation disc never sent); only the test core and the PC Engine CD (not emulated yet) are not");
            {
                const ConsoleSystem unsupported = ConsoleSystem.Test;
                var hn = Loaded(file, hostPath);
                using var host = new HostRun(hn, HostOpt(hn, file, hostPath));
                host.Session.GameOffer!.System = unsupported;
                var pv = new TestGameProvider();
                pv.Add("mine.nes", file);
                var (s, err, _) = JoinWith(host, pv);
                NetKit.Check(s == null && pv.Loads == 0 && err != null && err.Contains("cannot play its games in netplay", StringComparison.Ordinal),
                    $"a {ConsoleSystems.Name(unsupported)} game is refused by an app's joiner (and never sent) until the apps run it ({err})");
            }
            NetKit.Check(!NetplayGameOffer.Unsupported(ConsoleSystem.SuperNes) && !NetplayGameOffer.Unsupported(ConsoleSystem.GameBoyAdvance)
                         && NetplayGameOffer.MaxRomBytes(ConsoleSystem.SuperNes) == 8 << 20 && NetplayGameOffer.MaxRomBytes(ConsoleSystem.GameBoyAdvance) == 32 << 20,
                "the Super NES and GBA are carried (8 MB and 32 MB games)");
            NetKit.Check(!NetplayGameOffer.Unsupported(ConsoleSystem.VirtualBoy) && NetplayGameOffer.MaxRomBytes(ConsoleSystem.VirtualBoy) == 4 << 20,
                "the Virtual Boy is carried (4 MB games)");
            NetKit.Check(!NetplayGameOffer.Unsupported(ConsoleSystem.PokemonMini) && NetplayGameOffer.MaxRomBytes(ConsoleSystem.PokemonMini) == 2 << 20,
                "the Pokémon Mini is carried (2 MB games)");
            NetKit.Check(!NetplayGameOffer.Unsupported(ConsoleSystem.GameAndWatch) && NetplayGameOffer.MaxRomBytes(ConsoleSystem.GameAndWatch) == 64 << 10,
                "the Game & Watch is carried (64 KB cap: its dumps are 1,856 or 4,096 bytes)");
        }
    }

    /// <summary>Patches as the joiner meets them: one that rewrites the game, one that claims a huge result, and the appliers' own
    /// refusals of hostile bytes.</summary>
    static void PatchLimitTests(byte[] file, string hostPath)
    {
        int pre = GameContent.PrefixLength(file, ConsoleSystem.Nes);
        // an IPS patch that changes every byte after the header: another game under a patch's name
        var rewrite = new List<byte>("PATCH"u8.ToArray());
        for (int at = pre; at < file.Length; at += 0x8000)
        {
            int n = Math.Min(0x8000, file.Length - at);
            rewrite.AddRange(new[] { (byte)(at >> 16), (byte)(at >> 8), (byte)at, (byte)(n >> 8), (byte)n });
            for (int i = 0; i < n; i++) rewrite.Add((byte)(file[at + i] ^ 0x55));
        }
        rewrite.AddRange("EOF"u8.ToArray());
        var rw = rewrite.ToArray();
        foreach (bool receive in new[] { false, true })
        {
            var hn = Loaded(file, hostPath, rw, "Totally A Hack.ips");
            using var host = new HostRun(hn, HostOpt(hn, file, hostPath, rw, "Totally A Hack.ips"));
            var pv = new TestGameProvider { Receive = receive, Accept = true };
            pv.Add("mine.nes", file);
            var (s, err, _) = JoinWith(host, pv);
            bool ok = receive
                ? s != null && pv.AcceptAsked == 1 && pv.KeepAsked == 0 && pv.LastLoad?.Received == true && pv.LastLoad.Ephemeral && pv.Nes.Cart!.Image!.AsSpan().SequenceEqual(hn.Cart!.Image)
                : s == null && pv.Loads == 0 && pv.AcceptAsked == 0 && err != null && err.Contains("replaces most", StringComparison.Ordinal);
            NetKit.Check(ok, receive
                ? "a patch that rewrites the whole game counts as receiving a game: the joiner is asked, it is kept in memory only"
                : $"a patch that rewrites the whole game is refused by a build that cannot receive games ({err})");
            s?.Dispose();
        }

        // a BPS patch announcing a 64 MB result: refused before anything that size is allocated
        {
            var smallPatch = Ips(16 + 0x10, new byte[] { 0x42 });
            var hn = Loaded(file, hostPath, smallPatch, "Hack.ips");
            var real = HostOpt(hn, file, hostPath, smallPatch, "Hack.ips").Game!;
            var bps = Bps(file.Length, 64 << 20, RomPatcher.Crc32(file));
            var offer = real.Offer;
            offer.Patch = new NetplayPatchInfo { Name = "Huge.bps", Format = "BPS", Size = bps.Length, Sha256 = GameContent.Sha256(bps) };
            var opt = HostOpt(hn, file, hostPath);
            opt.Game = new NetplayHostGame { Offer = offer, Patch = bps, Image = real.Image };
            using var host = new HostRun(hn, opt);
            var pv = new TestGameProvider();
            pv.Add("mine.nes", file);
            long before = GC.GetTotalAllocatedBytes(true);
            var (s, err, _) = JoinWith(host, pv);
            long alloc = GC.GetTotalAllocatedBytes(true) - before;
            NetKit.Check(s == null && pv.Loads == 0 && err != null && err.Contains("writes past", StringComparison.Ordinal) && alloc < 48 << 20,
                $"a {bps.Length}-byte BPS patch announcing a 64 MB result is refused before allocating it ({err}; {alloc >> 20} MB allocated meanwhile)");
        }

        // the appliers on their own: limits checked first, hostile numbers refused with InvalidDataException only
        {
            var ips16 = new byte[] { (byte)'P', (byte)'A', (byte)'T', (byte)'C', (byte)'H', 0xFF, 0xFF, 0xFF, 0, 0, 0xFF, 0xFF, 0x00, (byte)'E', (byte)'O', (byte)'F' };
            var ups = Ups(file, 0, new byte[] { 1 }, skipOverride: ulong.MaxValue / 3);
            string a = Outcome(() => RomPatcher.Apply(file, ips16, 4 << 20)), b = Outcome(() => RomPatcher.Apply(file, ups));
            NetKit.Check(a == "InvalidDataException" && b == "InvalidDataException", $"patch appliers: a 16-byte IPS growing to 16 MB past a 4 MB limit ({a}), a UPS skip far past the end ({b}): refused cleanly");
            var rnd = new Random(31);
            var seeds = new[] { Ips(16 + 0x20, new byte[] { 1, 2, 3, 4 }), Ups(file, 0x30, new byte[] { 9, 8, 7 }), Bps(file.Length, file.Length, RomPatcher.Crc32(file), file) };
            int refused = 0, applied = 0, other = 0; string? first = null;
            for (int i = 0; i < 20000; i++)
            {
                var p = (byte[])seeds[i % seeds.Length].Clone();
                int n = 1 + rnd.Next(4);
                for (int k = 0; k < n; k++) p[rnd.Next(p.Length)] = (byte)rnd.Next(256);
                if (rnd.Next(4) == 0) Array.Resize(ref p, rnd.Next(4, p.Length + 1));
                if (rnd.Next(2) == 0 && p.Length > 4)
                {
                    // fix the patch CRC so the commands themselves are read (UPS / BPS check it first)
                    uint c = RomPatcher.Crc32(p.AsSpan(0, p.Length - 4));
                    BitConverter.TryWriteBytes(p.AsSpan(p.Length - 4), c);
                }
                try { RomPatcher.Apply(file, p, 8 << 20); applied++; }
                catch (InvalidDataException) { refused++; }
                catch (Exception e) { other++; first ??= e.GetType().Name + ": " + e.Message; }
            }
            NetKit.Check(other == 0, $"patch appliers: 20000 mutated IPS / UPS / BPS patches, {applied} applied, {refused} refused, {other} other outcomes {first}");
        }
    }

    static string Outcome(Action a) { try { a(); return "accepted"; } catch (Exception e) { return e.GetType().Name; } }

    static void Varint(List<byte> o, ulong d)
    {
        while (true) { byte x = (byte)(d & 0x7F); d >>= 7; if (d == 0) { o.Add((byte)(0x80 | x)); break; } o.Add(x); d--; }
    }

    static void Crcs(List<byte> o, uint a, uint b)
    {
        o.AddRange(BitConverter.GetBytes(a)); o.AddRange(BitConverter.GetBytes(b));
        o.AddRange(BitConverter.GetBytes(RomPatcher.Crc32(o.ToArray())));
    }

    /// <summary>A BPS patch from a source of <paramref name="src"/> bytes to <paramref name="dst"/> bytes: one TargetRead of
    /// <paramref name="target"/> when given (a valid patch), else no commands (only the header matters).</summary>
    static byte[] Bps(int src, int dst, uint srcCrc, byte[]? target = null)
    {
        var o = new List<byte>("BPS1"u8.ToArray());
        Varint(o, (ulong)src); Varint(o, (ulong)dst); Varint(o, 0);
        if (target != null) { Varint(o, ((ulong)(target.Length - 1) << 2) | 1); o.AddRange(target); }
        Crcs(o, srcCrc, target != null ? RomPatcher.Crc32(target) : 0);
        return o.ToArray();
    }

    /// <summary>A UPS patch XOR-ing <paramref name="xor"/> in at <paramref name="at"/> (or skipping <paramref name="skipOverride"/>).</summary>
    static byte[] Ups(byte[] rom, int at, byte[] xor, ulong? skipOverride = null)
    {
        var outp = (byte[])rom.Clone();
        for (int i = 0; i < xor.Length; i++) outp[at + i] ^= xor[i];
        var o = new List<byte>("UPS1"u8.ToArray());
        Varint(o, (ulong)rom.Length); Varint(o, (ulong)rom.Length);
        Varint(o, skipOverride ?? (ulong)at); o.AddRange(xor); o.Add(0);
        Crcs(o, RomPatcher.Crc32(rom), RomPatcher.Crc32(outp));
        return o.ToArray();
    }
}
