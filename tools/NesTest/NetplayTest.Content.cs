using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using NesCore;
using NesCore.NetplayContent;
using NesCore.Systems;

/// <summary>A joiner's front end for netplaytest: in-memory candidate files, scripted answers, loads into its own Nes.</summary>
sealed class TestGameProvider : INetplayGameProvider
{
    public readonly Nes Nes = new();
    public readonly object Lock = new();
    public readonly List<NetplayCandidate> Files = new();
    public bool Receive = true, Accept = true, Keep;
    /// <summary>Changes the image before it is loaded (a loader that patches or converts on its own).</summary>
    public Func<byte[], byte[]>? Tamper;
    public int AcceptAsked, KeepAsked, Loads;
    public NetplayGameLoad? LastLoad;
    public NetplayGameOffer? AskedOffer;

    public void Add(string name, byte[] data, int tier = 1, uint? crc = null, bool size = true)
        => Files.Add(new NetplayCandidate { Name = name, Key = "mem:/" + name, Size = size ? data.Length : -1, Tier = tier, ContentCrc = crc, Open = () => new MemoryStream(data, false) });

    public (byte[] Image, ConsoleSystem System)? Loaded { get { lock (Lock) return Nes.Cart?.Image is { } i ? (i, ConsoleSystem.Nes) : null; } }
    public IEnumerable<NetplayCandidate> Candidates(NetplayGameOffer offer, CancellationToken ct) => Files;
    public NoIntroDat? Dat => null;
    public bool CanReceiveRom => Receive;
    public Task<bool> AcceptRomAsync(NetplayGameOffer offer, CancellationToken ct) { AcceptAsked++; AskedOffer = offer; return Task.FromResult(Accept); }
    public Task<bool> KeepPatchAsync(NetplayGameOffer offer, CancellationToken ct) { KeepAsked++; return Task.FromResult(Keep); }

    public IConsoleCore Load(NetplayGameLoad load)
    {
        Loads++; LastLoad = load;
        lock (Lock)
        {
            var cart = Cartridge.Load(Nes, Tamper?.Invoke(load.Image) ?? load.Image, load.Offer.FileName); // a bare name: no sibling patch, nothing read or written
            Nes.LoadCartridge(cart);
        }
        return Nes;
    }
}

// netplaytest, protocol 8: the game announcement, auto-match, patch and game transfers, and their refusals
static partial class NetplayTest
{
    sealed class HostRun : IDisposable
    {
        public readonly Nes Nes;
        public readonly object Lock = new();
        public readonly NetplaySession Session;
        public readonly UdpTransport Udp;
        public readonly List<string> Said = new();
        readonly CancellationTokenSource _cts = new(60000);
        readonly Task _loop;

        public HostRun(Nes nes, NetplayOptions opt)
        {
            Nes = nes;
            Udp = new UdpTransport(0, AddressFamily.InterNetwork, true);
            Session = NetplaySession.CreateHost(Udp, nes, Lock, opt, s => { lock (Said) Said.Add(s); });
            _loop = Task.Run(() => { while (!_cts.IsCancellationRequested && !Session.Closed && !Session.IsRunning) { Udp.WaitReceive(5); Session.Service(); } });
        }

        public IPEndPoint Ep => new(IPAddress.Loopback, Udp.Port);
        public bool SaidSomething(string part) { lock (Said) return Said.Any(s => s.Contains(part, StringComparison.Ordinal)); }
        public void Dispose() { _cts.Cancel(); _loop.Wait(); Session.Dispose(); _cts.Dispose(); }
    }

    /// <summary>Joins <paramref name="host"/> with <paramref name="pv"/>; returns the session or the error message.</summary>
    static (NetplaySession? s, string? err, List<string> said) JoinWith(HostRun host, TestGameProvider pv, NetplayOptions? opt = null, CancellationToken ct = default)
    {
        opt ??= new NetplayOptions();
        opt.Provider = pv; opt.PlayerName = "Joiner";
        var said = new List<string>();
        try
        {
            var s = NetplaySession.Join(new UdpTransport(0, AddressFamily.InterNetwork, true), host.Ep, pv.Nes, pv.Lock, opt, m => { lock (said) said.Add(m); }, ct);
            for (int i = 0; i < 400 && !host.Session.IsRunning; i++) Thread.Sleep(5);
            return (s, null, said);
        }
        catch (Exception e) { return (null, e is OperationCanceledException ? "cancelled" : e.Message, said); }
    }

    static Nes Loaded(byte[] data, string name, byte[]? patch = null, string? patchName = null)
    {
        var n = new Nes();
        n.LoadCartridge(Cartridge.Load(n, data, name, patch, patchName));
        return n;
    }

    static NetplayOptions HostOpt(Nes nes, byte[] file, string path, byte[]? patch = null, string? patchName = null, bool offerRom = false) => new()
    {
        RomName = Path.GetFileNameWithoutExtension(path), PlayerName = "Host",
        Game = NetplayHostGame.Create(ConsoleSystem.Nes, ((IConsoleCore)nes).ContentCrc, nes.Cart!.Image!, file, path, patch, patchName, null, offerRom),
    };

    /// <summary>Both sides started; play some frames and compare the states.</summary>
    static bool PlaysInSync(HostRun host, NetplaySession client, TestGameProvider pv, int frames = 120)
    {
        uint[]? a = null, b = null; string? e1 = null, e2 = null;
        var t1 = Task.Run(() => a = RunPeer(host.Nes, host.Session, host.Lock, 0, frames, 3, false, out e1));
        var t2 = Task.Run(() => b = RunPeer(pv.Nes, client, pv.Lock, client.PlayerIndex, frames, 3, false, out e2));
        if (!Task.WaitAll(new[] { t1, t2 }, 60000)) return false;
        bool same; lock (host.Lock) lock (pv.Lock) same = NetKit.SameState(host.Nes, pv.Nes);
        return e1 == null && e2 == null && same && client.DesyncFrame < 0;
    }

    static byte[] Zip(string entry, byte[] data)
    {
        var ms = new MemoryStream();
        using (var za = new ZipArchive(ms, ZipArchiveMode.Create, true)) using (var s = za.CreateEntry(entry).Open()) s.Write(data);
        return ms.ToArray();
    }

    /// <summary>An IPS patch that changes a few bytes of the first PRG bank (offsets include the 16-byte header, as IPS does).</summary>
    static byte[] Ips(int at, byte[] bytes)
    {
        var p = new List<byte>("PATCH"u8.ToArray()) { (byte)(at >> 16), (byte)(at >> 8), (byte)at, (byte)(bytes.Length >> 8), (byte)bytes.Length };
        p.AddRange(bytes); p.AddRange("EOF"u8.ToArray());
        return p.ToArray();
    }

    /// <summary>Super NES games run without their copier header (RomImage): a host with a headered dump and a patch made for it,
    /// and a joiner with a headerless dump, end with the same image; so do a headerless host and a headered joiner.</summary>
    static void SuperNesContent()
    {
        var rom = new byte[0x8000];
        for (int i = 0; i < rom.Length; i++) rom[i] = (byte)(i * 7 + (i >> 8));
        var headered = new byte[rom.Length + 512];
        rom.CopyTo(headered, 512);
        byte[] ips = [.. "PATCH"u8, 0, 0x02, 0x05, 0, 2, 0xAB, 0xCD, .. "EOF"u8]; // file offset 205h: ROM byte 5 of the headered dump
        NetplayCandidate Cand(string name, byte[] d) => new() { Name = name, Key = "mem:/" + name, Size = d.Length, Open = () => new MemoryStream(d, false) };
        // host: headered file + patch; joiner: headerless dump
        var image = RomImage.Prepare(headered, ips, true);
        var game = NetplayHostGame.Create(ConsoleSystem.SuperNes, 1, image, headered, "C:/nonexistent/Game (USA).smc", ips, "fix.ips");
        var offer = game.Offer;
        NetKit.Check(image.Length == rom.Length && image[5] == 0xAB && image[6] == 0xCD && offer.Patch != null && offer.Prefix.Length == 512 && offer.ContentSize == rom.Length,
            $"Super NES host: headered dump + patch announced as the patch and the content without the header (prefix {offer.Prefix.Length}, patch {offer.Patch?.Name})");
        var m = NetplayGameMatcher.Find(offer, new[] { Cand("Game (USA).sfc", rom) });
        byte[]? joined = null;
        if (m != null)
        {
            var raw = GameContent.Rebuild(m.Raw, offer);
            joined = RomImage.Prepare(raw, ips, true, offer.ImageSize);
        }
        NetKit.Check(joined != null && GameContent.Sha256(joined).AsSpan().SequenceEqual(offer.ImageSha256),
            "Super NES joiner: a headerless dump + the host's patch = the host's image");
        // host: headerless file, no patch; joiner: headered dump
        var plainGame = NetplayHostGame.Create(ConsoleSystem.SuperNes, 1, rom, rom, "C:/nonexistent/Game (USA).sfc");
        var m2 = NetplayGameMatcher.Find(plainGame.Offer, new[] { Cand("Game (USA).smc", headered) });
        NetKit.Check(plainGame.Offer.Patch == null && plainGame.Offer.Prefix.Length == 0 && m2 != null
                     && GameContent.Sha256(RomImage.Prepare(GameContent.Rebuild(m2.Raw, plainGame.Offer), null, true)).AsSpan().SequenceEqual(plainGame.Offer.ImageSha256),
            "Super NES: a headered joiner dump matches a headerless host's game");
        // a headered host without a patch: the running image is still the headerless ROM
        var hostHeadered = NetplayHostGame.Create(ConsoleSystem.SuperNes, 1, rom, headered, "C:/nonexistent/Game (USA).smc");
        NetKit.Check(hostHeadered.Offer.Prefix.Length == 512 && hostHeadered.Offer.ContentSize == rom.Length
                     && GameContent.Sha256(RomImage.Prepare(GameContent.Rebuild(rom, hostHeadered.Offer), null, true)).AsSpan().SequenceEqual(hostHeadered.Offer.ImageSha256),
            "Super NES: a headered host file is announced with its header, the image without");
    }

    static string Other(string rom)
    {
        foreach (var c in new[] { "testroms/other/nestest.nes", "testroms/instr_test-v5/official_only.nes", "testroms/cpu_reset/registers.nes", "testroms/other/2003-test.nes" })
            if (File.Exists(c) && !Path.GetFullPath(c).Equals(Path.GetFullPath(rom), StringComparison.OrdinalIgnoreCase)) return c;
        return rom;
    }

    public static void ContentTests(string rom)
    {
        SuperNesContent();
        var file = File.ReadAllBytes(rom);
        if (file.Length < 32 || file[0] != 'N' || RomFiles.IsZip(file)) { NetKit.Check(false, "content tests need a raw iNES test ROM"); return; }
        const string hostPath = "C:/nonexistent-netplay-test/Test Game (USA) (Rev 1).nes";
        var other = File.ReadAllBytes(Other(rom));
        int pre = GameContent.PrefixLength(file, ConsoleSystem.Nes);
        var headerless = file[pre..];
        var altHeader = (byte[])file.Clone(); altHeader[10] ^= 0x5A; // a byte iNES 1.0 ignores: an equivalent dump with another header

        // --- the matcher on its own: equivalent dumps match, the pick is deterministic
        {
            var hn = Loaded(file, hostPath);
            var offer = HostOpt(hn, file, hostPath).Game!.Offer;
            var cands = new List<NetplayCandidate>();
            void Add(string name, byte[] d, int tier) => cands.Add(new NetplayCandidate { Name = name, Key = "mem:/" + name, Size = d.Length, Tier = tier, Open = () => new MemoryStream(d, false) });
            Add("unrelated.nes", other, 0);
            Add("game (headerless).nes", headerless, 0);
            Add("game (zipped).zip", Zip("inside.nes", altHeader), 0);
            Add("z exact copy.nes", file, 1);
            var m = NetplayGameMatcher.Find(offer, cands);
            NetKit.Check(m != null && m.Candidate.Name == "z exact copy.nes" && m.Exact, $"matcher: the host's exact file wins over equivalent dumps ({m?.Candidate.Name})");
            cands.RemoveAt(3);
            var m2 = NetplayGameMatcher.Find(offer, cands.AsEnumerable().Reverse());
            NetKit.Check(m2 != null && m2.Candidate.Name == "game (headerless).nes" && !m2.Exact && GameContent.Rebuild(m2.Raw, offer).AsSpan().SequenceEqual(file),
                $"matcher: an unzipped headerless dump before a zipped one, whatever the order; rebuilt with the host's header = the host's file ({m2?.Candidate.Name})");
            cands.RemoveAt(1);
            var m3 = NetplayGameMatcher.Find(offer, cands);
            NetKit.Check(m3 != null && m3.Zipped && m3.EntryName == "inside.nes", $"matcher: a zipped dump with a different header matches ({m3?.Candidate.Name})");
            var wrongCrc = new NetplayCandidate { Name = "x.nes", Key = "x", Size = file.Length, ContentCrc = offer.ContentCrc32 ^ 1, Open = () => throw new IOException("must not be opened") };
            NetKit.Check(NetplayGameMatcher.Find(offer, new[] { wrongCrc }) == null, "matcher: an index CRC that differs rules a file out unread");
            var parts = GameNameParts.Parse("Super Mario Bros. (World) (Rev 1)");
            var good = GameNameParts.Parse("Zelda II - The Adventure of Link (U) (PRG1) [!].nes");
            NetKit.Check(parts == new GameNameParts("Super Mario Bros.", "World", "Rev 1") && good == new GameNameParts("Zelda II - The Adventure of Link", "USA", "PRG1"),
                $"game names: No-Intro and GoodNES tags give title, region, revision ({parts}; {good})");
            NetKit.Check(NetplayGameOffer.SafeFileName("..\\..\\Windows/sys32:evil|name?.ips") == "evil_name_.ips" && NetplayGameOffer.SafeFileName("...").Length == 0,
                $"file names from a peer lose folders and unsafe characters ({NetplayGameOffer.SafeFileName("..\\..\\Windows/sys32:evil|name?.ips")})");
            OfferParserFuzz(offer);
        }

        // --- auto-match: the joiner has a zipped dump with another header, nothing loaded
        {
            var hn = Loaded(file, hostPath);
            using var host = new HostRun(hn, HostOpt(hn, file, hostPath));
            var pv = new TestGameProvider();
            pv.Add("unrelated.nes", other);
            pv.Add("My Copy.zip", Zip("My Copy.nes", altHeader), tier: 0);
            var (s, err, said) = JoinWith(host, pv);
            bool ok = s != null && host.Session.IsRunning && pv.Loads == 1 && pv.LastLoad?.Base?.Zipped == true && !pv.LastLoad.Ephemeral
                      && pv.Nes.Cart!.Image!.AsSpan().SequenceEqual(hn.Cart!.Image) && PlaysInSync(host, s!, pv);
            NetKit.Check(ok, $"auto-match: a zipped dump with a different header is found, loaded with the host's header and plays in sync ({err ?? string.Join(" / ", said.TakeLast(2))})");
            s?.Dispose();
        }

        // --- the game loaded now is already the host's: nothing is searched or loaded
        {
            var hn = Loaded(file, hostPath);
            using var host = new HostRun(hn, HostOpt(hn, file, hostPath));
            var pv = new TestGameProvider();
            lock (pv.Lock) pv.Nes.LoadCartridge(Cartridge.Load(pv.Nes, file, "whatever.nes"));
            var (s, err, _) = JoinWith(host, pv);
            NetKit.Check(s != null && pv.Loads == 0 && host.Session.IsRunning, $"auto-match: the loaded game is used when it is the host's ({err ?? "ok"})");
            s?.Dispose();
        }

        // --- no match: a message naming the game, its region and revision (no generic "mismatch")
        {
            var hn = Loaded(file, hostPath);
            using var host = new HostRun(hn, HostOpt(hn, file, hostPath));
            var pv = new TestGameProvider { Receive = true };
            pv.Add("unrelated.nes", other);
            var (s, err, _) = JoinWith(host, pv);
            bool named = err != null && err.Contains("\"Test Game\" (USA) (Rev 1)", StringComparison.Ordinal) && err.Contains("You need", StringComparison.Ordinal)
                         && !err.Contains("mismatch", StringComparison.OrdinalIgnoreCase);
            Thread.Sleep(200);
            NetKit.Check(s == null && named && pv.AcceptAsked == 0 && !host.Session.IsRunning && host.SaidSomething("left: You need"),
                $"no match: the joiner is told which game it needs, the host sees why it left ({err})");
            s?.Dispose();
        }

        // --- patch: the host plays a patched ROM; the joiner has the unpatched game (headerless), gets the patch, keeps it or not
        foreach (bool keep in new[] { true, false })
        {
            var patch = Ips(16 + 0x1F00, new byte[] { 0xEA, 0xEA, 0x42, 0x13 });
            var hn = Loaded(file, hostPath, patch, "Test Hack.ips");
            var opt = HostOpt(hn, file, hostPath, patch, "Test Hack.ips");
            using var host = new HostRun(hn, opt);
            var pv = new TestGameProvider { Keep = keep };
            pv.Add("Test Game (headerless).nes", headerless);
            var (s, err, said) = JoinWith(host, pv);
            var ld = pv.LastLoad;
            bool ok = s != null && opt.Game!.Offer.Patch != null && ld != null && ld.Patch != null && ld.Patch.AsSpan().SequenceEqual(patch) && ld.KeepPatch == keep
                      && ld.Ephemeral == !keep && ld.PatchFileName == "Test Hack.ips" && pv.KeepAsked == 1
                      && pv.Nes.Cart!.Image!.AsSpan().SequenceEqual(hn.Cart!.Image) && PlaysInSync(host, s!, pv);
            NetKit.Check(ok, $"patch {(keep ? "kept" : "for this session")}: sent, applied to the joiner's own copy, verified, in sync ({err ?? string.Join(" / ", said.TakeLast(2))})");
            s?.Dispose();
        }

        // --- patch that the joiner's copy cannot take (the host's announcement lies about the content): refused with the reason
        {
            var patch = Ips(16 + 0x1F00, new byte[] { 0x01 });
            var hn = Loaded(file, hostPath, patch, "Hack.ips");
            var opt = HostOpt(hn, file, hostPath, patch, "Hack.ips");
            opt.Game!.Offer.ImageSha256[0] ^= 1; // the patched result will not match the announced image
            using var host = new HostRun(hn, opt);
            var pv = new TestGameProvider();
            pv.Add("game.nes", file);
            var (s, err, _) = JoinWith(host, pv);
            NetKit.Check(s == null && err != null && err.Contains("still differs", StringComparison.Ordinal) && pv.Loads == 0, $"patch result verified against the host's image hash ({err})");
            s?.Dispose();
        }

        // --- the host sends the game: accepted (nothing written to disk), declined, oversize, damaged, malicious, cancelled
        {
            var start = DateTime.UtcNow.AddSeconds(-2);
            var hn = Loaded(file, hostPath);
            using var host = new HostRun(hn, HostOpt(hn, file, hostPath, offerRom: true));
            var pv = new TestGameProvider { Accept = true };
            var (s, err, said) = JoinWith(host, pv);
            var asked = pv.AskedOffer;
            bool ok = s != null && pv.AcceptAsked == 1 && asked != null && asked.ImageSize == file.Length && asked.ImageSha256.AsSpan().SequenceEqual(GameContent.Sha256(file))
                      && pv.LastLoad?.Received == true && pv.LastLoad.Ephemeral && said.Any(x => x.Contains("Receiving the game", StringComparison.Ordinal)) && PlaysInSync(host, s!, pv);
            NetKit.Check(ok, $"game sent: the joiner is asked (name, size, hash), receives it with progress, verifies and plays in sync ({err})");
            s?.Dispose();
            var written = FilesHolding(file.AsSpan(pre + 0x100, 64).ToArray(), start);
            NetKit.Check(written.Count == 0, "a received game is never written to disk (temp, working and app data folders checked)" + (written.Count > 0 ? ": " + string.Join(", ", written) : ""));
        }
        {
            var hn = Loaded(file, hostPath);
            using var host = new HostRun(hn, HostOpt(hn, file, hostPath, offerRom: true));
            var pv = new TestGameProvider { Accept = false };
            var (s, err, _) = JoinWith(host, pv);
            NetKit.Check(s == null && err != null && err.Contains("declined", StringComparison.Ordinal) && err.Contains("You need", StringComparison.Ordinal) && pv.Loads == 0,
                $"game sent: declined, the joiner leaves with the need message ({err})");
        }
        {
            var hn = Loaded(file, hostPath);
            using var host = new HostRun(hn, HostOpt(hn, file, hostPath, offerRom: true));
            var pv = new TestGameProvider { Receive = false }; // the Android store build
            var (s, err, _) = JoinWith(host, pv);
            NetKit.Check(s == null && pv.AcceptAsked == 0 && err != null && err.Contains("You need", StringComparison.Ordinal), $"a build that cannot receive games is not offered one ({err})");
        }
        {
            var hn = Loaded(file, hostPath);
            var opt = HostOpt(hn, file, hostPath, offerRom: true);
            var big = new byte[NetplayGameOffer.MaxRomBytes(ConsoleSystem.Nes) + 1];
            var bigGame = NetplayHostGame.Create(ConsoleSystem.Nes, ((IConsoleCore)hn).ContentCrc, big, null, "big.nes", offerRom: true);
            var forced = opt.Game!.Offer; forced.RomOffered = true; forced.ImageSize = big.Length; // a host announcing a game past the limit
            using var host = new HostRun(hn, opt);
            var pv = new TestGameProvider();
            var (s, err, _) = JoinWith(host, pv);
            NetKit.Check(!bigGame.Offer.RomOffered && s == null && pv.AcceptAsked == 0 && err != null && err.Contains("You need", StringComparison.Ordinal),
                $"oversize: a game past the NES limit ({NetplaySession.SizeText(big.Length)}) is neither offered nor accepted ({err})");
        }
        foreach (var (what, mutate, want) in new (string, Func<byte[], byte[]>, string)[]
        {
            ("hash mismatch", m => { var c = (byte[])m.Clone(); c[^1] ^= 0xFF; return c; }, "arrived damaged"),
            ("chunk claims a huge total", m => { var c = (byte[])m.Clone(); BitConverter.TryWriteBytes(c.AsSpan(2), int.MaxValue); return c; }, "invalid file transfer"),
            ("chunk offset past the end", m => { var c = (byte[])m.Clone(); BitConverter.TryWriteBytes(c.AsSpan(6), 1 << 30); return c; }, "invalid file transfer"),
            ("chunk length longer than its data", m => { var c = (byte[])m.Clone(); BitConverter.TryWriteBytes(c.AsSpan(10), (ushort)65535); return c; }, "invalid file transfer"),
        })
        {
            var hn = Loaded(file, hostPath);
            var opt = HostOpt(hn, file, hostPath, offerRom: true);
            opt.TestMutateChunk = mutate;
            using var host = new HostRun(hn, opt);
            var pv = new TestGameProvider();
            var (s, err, _) = JoinWith(host, pv);
            NetKit.Check(s == null && pv.Loads == 0 && err != null && err.Contains(want, StringComparison.Ordinal), $"game sent, {what}: refused, nothing loaded ({err})");
            s?.Dispose();
        }
        {
            // cancel in the middle of a large transfer (a slow link): the joiner stops, the host notices and keeps waiting
            var hn = Loaded(file, hostPath);
            var big = new byte[3 << 20];
            new Random(5).NextBytes(big);
            var opt = HostOpt(hn, file, hostPath, offerRom: true);
            opt.Game = NetplayHostGame.Create(ConsoleSystem.Nes, ((IConsoleCore)hn).ContentCrc, big, null, "Big Homebrew.nes", offerRom: true);
            using var host = new HostRun(hn, opt);
            var pv = new TestGameProvider();
            using var cts = new CancellationTokenSource(30000);
            string? err = null;
            var said = new List<string>();
            try
            {
                NetplaySession.Join(new LagTransport(new UdpTransport(0, AddressFamily.InterNetwork, true), 30, 5, 0, 3), host.Ep, pv.Nes, pv.Lock,
                    new NetplayOptions { Provider = pv, PlayerName = "Joiner" }, m => { lock (said) said.Add(m); if (m.StartsWith("Receiving the game: 10%", StringComparison.Ordinal)) cts.Cancel(); }, cts.Token).Dispose();
            }
            catch (OperationCanceledException) { err = "cancelled"; }
            catch (NetplayException e) { err = e.Message; }
            for (int i = 0; i < 200 && !host.SaidSomething("left"); i++) Thread.Sleep(10);
            NetKit.Check(err == "cancelled" && pv.Loads == 0 && !host.Session.Closed && host.SaidSomething("left"),
                $"game sent: cancelled at 10% of {NetplaySession.SizeText(big.Length)}, the host keeps waiting ({err}; {string.Join(" / ", said.TakeLast(1))})");
        }

        // --- a joiner of the previous protocol is refused with a clear message: it must update
        {
            var hn = Loaded(file, hostPath);
            using var host = new HostRun(hn, HostOpt(hn, file, hostPath));
            var pv = new TestGameProvider();
            var (s, err, _) = JoinWith(host, pv, new NetplayOptions { WireVersion = 8 });
            NetKit.Check(s == null && err != null && err.Contains($"Protocol version mismatch (host {NetplaySession.ProtocolVersion}, you 8)", StringComparison.Ordinal)
                && err.Contains("please update", StringComparison.Ordinal), $"a protocol 8 joiner is refused and told to update: {err}");
        }
    }

    /// <summary>Seeded mutations of a valid announcement: each either reads with every field in range or is refused with
    /// InvalidDataException; nothing else is thrown and nothing big is allocated.</summary>
    static void OfferParserFuzz(NetplayGameOffer offer)
    {
        offer.Patch = new NetplayPatchInfo { Name = "x.ips", Format = "IPS", Size = 100, Sha256 = new byte[32] };
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) offer.Write(w);
        var good = ms.ToArray();
        var rnd = new Random(8);
        int refused = 0, read = 0, other = 0;
        for (int i = 0; i < 20000; i++)
        {
            var b = (byte[])good.Clone();
            int n = 1 + rnd.Next(6);
            for (int k = 0; k < n; k++) b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
            if (rnd.Next(3) == 0)
            {
                // a string length prefix that is not a valid 7-bit number, too large or negative (BinaryReader's FormatException)
                byte[][] bad = { new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01 }, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x0F }, new byte[] { 0xFF, 0xFF, 0xFF, 0x7F }, new byte[] { 0x80, 0x80 } };
                var s = bad[rnd.Next(bad.Length)];
                int at = rnd.Next(b.Length);
                for (int k = 0; k < s.Length && at + k < b.Length; k++) b[at + k] = s[k];
            }
            if (rnd.Next(4) == 0) Array.Resize(ref b, rnd.Next(b.Length));
            try
            {
                using var r = new BinaryReader(new MemoryStream(b), System.Text.Encoding.UTF8);
                var o = NetplayGameOffer.Read(r);
                bool inRange = o.ContentSize <= NetplayGameOffer.MaxContentBytes && o.Prefix.Length <= NetplayGameOffer.MaxPrefixBytes
                               && (o.Patch == null || o.Patch.Size <= NetplayGameOffer.MaxPatchBytes) && (!o.RomOffered || o.ImageSize <= NetplayGameOffer.MaxRomBytes(o.System))
                               && !o.FileName.Contains('/', StringComparison.Ordinal) && !o.FileName.Contains('\\', StringComparison.Ordinal);
                if (inRange) read++; else other++;
            }
            catch (InvalidDataException) { refused++; }
            catch (Exception) { other++; }
        }
        NetKit.Check(other == 0, $"game announcement parser: 20000 mutations, {read} read in range, {refused} refused, {other} other outcomes");
    }

    /// <summary>Files changed since <paramref name="since"/> in the temp folder, the working folder and BeamRacer's data folders that
    /// contain <paramref name="signature"/>.</summary>
    static List<string> FilesHolding(byte[] signature, DateTime since)
    {
        var hits = new List<string>();
        var roots = new[]
        {
            Path.GetTempPath(), Directory.GetCurrentDirectory(),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BeamRacer"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BeamRacer"),
        };
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var root in roots.Where(Directory.Exists))
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*", opts).ToList(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var f in files)
            {
                try
                {
                    var fi = new FileInfo(f);
                    if (fi.LastWriteTimeUtc < since || fi.Length < signature.Length || fi.Length > 64 << 20) continue;
                    if (File.ReadAllBytes(f).AsSpan().IndexOf(signature) >= 0) hits.Add(f);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // in use or gone: not ours
            }
        }
        return hits;
    }
}
