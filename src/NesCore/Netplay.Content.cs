using System.Globalization;
using NesCore.NetplayContent;
using NesCore.Systems;

namespace NesCore;

/// <summary>
/// Protocol 8: the host announces its game and a joiner finds, fetches and loads it before the usual handshake.
///
/// <b>Messages.</b> Client Join(version, name, hardcore, can-receive-game) -> host Game(<see cref="NetplayGameOffer"/>) -> the
/// client looks for the game (<see cref="INetplayGameProvider"/>: the game loaded now, then its library and recent files by content
/// hash) and may Request the patch (1) or the whole game (2); the host answers with Chunk(kind, total, offset, bytes) messages over
/// the reliable channel, a few at a time (bounded queue), checked on arrival (kind, total and offset as expected, bounded length) and
/// by SHA-256 at the end. The client loads the game, then sends Hello(CRC, system, image SHA-256 of what it loaded), which the host
/// compares with its own (the identical-data check), and the session goes on as before (Welcome with the start state ...). A joiner
/// that cannot play says why with a Reject the host shows in its lobby.
///
/// <b>A hostile peer.</b> Join is padded to <see cref="JoinMinBytes"/> and Game carries a random cookie that Request and Hello must
/// echo: until a peer has echoed it the host sends it at most about three times what it received, so a spoofed source address
/// gets no amplified traffic, and no transfer starts. One transfer of each kind per peer. A joined peer that has not sent Hello
/// by its deadline (<see cref="NetplayOptions.LobbyJoinSeconds"/>, longer while a transfer runs) loses its place, and only
/// players who sent Hello or are receiving a file count toward a full game. A received patch must produce exactly the announced
/// image within the system's size limit; one that rewrites most of the joiner's game counts as receiving a game. Every text from
/// a peer goes through <see cref="NetplayText"/>. Systems the apps don't run yet (<see cref="NetplayGameOffer.Unsupported"/>) are
/// refused by a joiner that finds games through a provider, and their games are never sent (no size limit for them).
/// </summary>
public sealed partial class NetplaySession
{
    const byte ChunkPatch = 1, ChunkRom = 2;
    /// <summary>Bytes per Chunk message (nine datagrams), and the reliable fragments that may wait before the next chunk is queued:
    /// what bounds the host's memory per transfer and keeps a cancel quick.</summary>
    const int ChunkBytes = 8192, TransferWindowFrags = 48;

    sealed class Outgoing { public byte Kind; public byte[] Data = null!; public int Queued; public int ShownTenth = -1; }

    sealed class Incoming
    {
        public byte Kind;
        public byte[] Buf = null!;
        public int Got;
        public byte[] Sha = null!;
        public string What = "";
        public double LastProgress, Deadline;
        public int ShownTenth = -1;
        public readonly TaskCompletionSource<byte[]> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Host: the game announced to joiners.</summary>
    NetplayHostGame _game = null!;
    /// <summary>Client: the host's announcement (once), the transfer in progress, and the search / load running for it.</summary>
    NetplayGameOffer? _offer;
    ulong _cookie;
    Incoming? _rx;
    /// <summary>The kind of the last transfer given up on (stalled, too slow, cancelled), or -1. The host's chunks for it can still be in
    /// flight while the join closes; they are ignored, so the reason shown is the real one, not "invalid file transfer".</summary>
    int _abandonedKind = -1;
    CancellationTokenSource? _resolveCts;
    Task? _resolve;

    /// <summary>The game of the session: the host's own announcement, or (client) the one the host sent, null until it arrives.</summary>
    public NetplayGameOffer? GameOffer { get { lock (_lk) return Role == NetplayRole.Host ? _game?.Offer : _offer; } }

    static NetplayHostGame HostGame(IConsoleCore core, object emuLock, NetplayOptions opt)
    {
        if (opt.Game != null) return opt.Game;
        string name = opt.RomName.Length > 0 ? opt.RomName : "game";
        lock (emuLock)
            return NetplayHostGame.FromCore(core, name) ?? new NetplayHostGame
            {
                Image = Array.Empty<byte>(),
                Offer = new NetplayGameOffer { System = core.System, CoreCrc = core.ContentCrc, FileName = NetplayGameOffer.SafeFileName(name), Title = GameNameParts.Parse(name).Title },
            };
    }

    /// <summary>Transfer time allowed for <paramref name="bytes"/>: the slack plus the slowest acceptable rate.</summary>
    double TransferAllowanceMs(long bytes) => _opt.TransferTimeoutSeconds * 1000 + bytes * 1000.0 / Math.Max(1, _opt.MinTransferRate);

    /// <summary>Host: players waiting in the lobby, for the host's screen: "Name: looking for the game", "Name: receiving the patch
    /// (40%)", "Name: ready".</summary>
    public IReadOnlyList<string> LobbyPlayers
    {
        get
        {
            lock (_lk)
                return _order.Where(p => p.Joined).Select(p => p.Name + ": " + (p.Hello ? "ready"
                    : p.Send is { } o ? $"receiving {What(o.Kind)} ({o.Queued * 100L / Math.Max(1, o.Data.Length)}%)" : "getting the game ready")).ToList();
        }
    }

    /// <summary>Host: turns away every player who joined but is not ready yet (their place is freed at once).</summary>
    public int TurnAwayWaiting()
    {
        int n = 0;
        lock (_lk)
        {
            if (Role != NetplayRole.Host || _phase != Phase.Lobby) return 0;
            foreach (var p in _order.Where(p => p.Joined && !p.Hello).ToList()) { SendReject(p.Ep, "The host turned you away"); DropPeer(p); n++; }
            if (n > 0) Say($"Turned away {n} waiting player{(n > 1 ? "s" : "")} - waiting for players...");
        }
        FlushEvents();
        return n;
    }

    /// <summary>"512 KB", "2.5 MB".</summary>
    public static string SizeText(long bytes) => bytes >= 1 << 20 ? (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : Math.Max(1, (bytes + 1023) / 1024) + " KB";

    // ------------------------------------------------------------------ host
    void OnJoin(Peer peer, BinaryReader r, int length, double now)
    {
        int ver = r.ReadUInt16(); string name = NetplayText.Clean(r.ReadString(), NetplayText.MaxName); bool hardcore = r.ReadBoolean(); byte caps = r.ReadByte();
        if (length < JoinMinBytes) { DropPeer(peer); return; } // not a real joiner (no answer: a short datagram gets nothing back)
        string? err = ver != ProtocolVersion ? VersionMismatch(ProtocolVersion, ver)
            : hardcore && SpeedPercent < 100 ? $"The session runs at {SpeedPercent}%: speeds below 100% are not allowed in RetroAchievements hardcore mode" : null;
        // the places taken: players who are ready or receiving a file (both on a deadline); others joining just compete for them
        if (err == null && _order.Count(p => p.Hello || p.Send != null) >= PlayerCount - 1) err = "The game is full";
        if (err != null)
        {
            SendReject(peer.Ep, err);
            DropPeer(peer);
            Say("Rejected a player: " + err + " - waiting for players...");
            return;
        }
        peer.Joined = true; peer.Hardcore = hardcore; peer.CanReceiveRom = (caps & 1) != 0; peer.Name = name.Length > 0 ? name : "A player";
        peer.Cookie = BitConverter.ToUInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
        peer.Deadline = now + _opt.LobbyJoinSeconds * 1000;
        SendReliable(peer, Pack(w => { w.Write(MGame); w.Write(peer.Cookie); _game.Offer.Write(w); }));
        Say($"{peer.Name} is looking for {_game.Offer.Describe()}...");
    }

    /// <summary>Host: the cookie a Request or Hello echoes. Wrong (a spoofed or confused peer): dropped without an answer.</summary>
    bool CookieOk(Peer peer, BinaryReader r)
    {
        if (r.ReadUInt64() == peer.Cookie) { peer.Proven = true; return true; }
        DropPeer(peer);
        Say("Ignored a player who did not answer the game announcement - waiting for players...");
        return false;
    }

    void OnHello(Peer peer, BinaryReader r)
    {
        if (!CookieOk(peer, r)) return;
        uint crc = r.ReadUInt32(); var system = Platforms.ReadSystem(r, out var platformId); var sha = r.ReadBytes(32);
        uint myCrc; ConsoleSystem mySystem;
        lock (_emuLock) { myCrc = _core.ContentCrc; mySystem = _core.System; }
        var offer = _game.Offer;
        bool shaKnown = sha.Length == 32 && sha.Any(b => b != 0) && offer.ImageSha256.Any(b => b != 0);
        string? err = system != mySystem ? $"System mismatch: the host runs {offer.Describe()} on the {ConsoleSystems.Name(mySystem)}, you on the {Platforms.NameOf(system, platformId)}."
                + (RomFiles.IsGameBoy(system) && RomFiles.IsGameBoy(mySystem) ? " Choose the same model in Emulation settings and load the game again." : " Load the same game.")
            : crc != myCrc ? $"ROM mismatch: the host is playing {offer.Describe()} (CRC {myCrc:X8}); your game has CRC {crc:X8}. Both sides must run identical data."
            : shaKnown && !sha.AsSpan().SequenceEqual(offer.ImageSha256)
                ? $"ROM mismatch: the host is playing {offer.Describe()}; your game has the same content (CRC {crc:X8}) but a different file (header or patch). Both sides must run identical data."
            : null;
        if (err == null && _order.Count(p => p.Hello) >= PlayerCount - 1) err = "The game is full";
        if (err != null)
        {
            SendReject(peer.Ep, err);
            DropPeer(peer);
            Say("Rejected a player: " + err + " - waiting for players...");
            return;
        }
        peer.Hello = true;
        int have = _order.Count(p => p.Hello);
        Say($"{peer.Name} joined ({have + 1}/{PlayerCount} players)" + (have < PlayerCount - 1 ? ", waiting for more..." : ", synchronizing..."));
    }

    void OnRequest(Peer peer, BinaryReader r, double now)
    {
        if (!CookieOk(peer, r)) return;
        byte kind = r.ReadByte();
        byte[]? data = kind == ChunkPatch ? _game.Patch : kind == ChunkRom && _game.Offer.RomOffered && peer.CanReceiveRom ? _game.Image : null;
        if (data == null || data.Length == 0 || peer.Send != null || (peer.SentKinds & (1 << kind)) != 0) // each file once per player
        {
            SendReject(peer.Ep, "Asked the host for a file it does not send");
            DropPeer(peer);
            Say("Rejected a player: asked for a file the host does not send - waiting for players...");
            return;
        }
        peer.Send = new Outgoing { Kind = kind, Data = data };
        peer.SentKinds |= 1 << kind;
        peer.Deadline = Math.Max(peer.Deadline, now + TransferAllowanceMs(data.Length) + _opt.LobbyJoinSeconds * 1000);
        Say($"Sending {What(kind)} to {peer.Name} ({SizeText(data.Length)})...");
    }

    static string What(byte kind) => kind == ChunkPatch ? "the patch" : "the game";

    /// <summary>Under _lk, every Service: queues the next chunks of each transfer while the peer's reliable queue is short (host);
    /// gives up a transfer that stopped making progress (client).</summary>
    void TransferStep(double now)
    {
        if (Role == NetplayRole.Host)
        {
            if (_phase == Phase.Lobby)
                foreach (var p in _order.Where(p => !p.Hello && now > p.Deadline).ToList())
                {
                    // a place held too long: a stranger that never joined, or a player that never got ready
                    if (p.Joined) SendReject(p.Ep, "Took too long to get the game ready");
                    DropPeer(p);
                    if (p.Joined) Say($"{p.Name} took too long to get the game ready - waiting for players...");
                }
            foreach (var p in _order)
            {
                if (p.Send is not { } o) continue;
                while (o.Queued < o.Data.Length && p.Out.Count < TransferWindowFrags)
                {
                    int n = Math.Min(ChunkBytes, o.Data.Length - o.Queued), at = o.Queued;
                    var m = Pack(w => { w.Write(MChunk); w.Write(o.Kind); w.Write(o.Data.Length); w.Write(at); w.Write((ushort)n); w.Write(o.Data, at, n); });
                    if (_opt.TestMutateChunk is { } mutate) m = mutate(m);
                    SendReliable(p, m);
                    o.Queued += n;
                }
                int tenth = (int)((o.Queued - Math.Min(o.Queued, p.Out.Count * (long)FragSize)) * 10 / o.Data.Length);
                if (tenth != o.ShownTenth && tenth < 10) { o.ShownTenth = tenth; Say($"Sending {What(o.Kind)} to {p.Name}: {tenth * 10}%"); }
                if (o.Queued >= o.Data.Length && p.Out.Count == 0) { p.Send = null; Say($"{p.Name} received {What(o.Kind)} - waiting for players..."); }
            }
        }
        else
        {
            if (_rx is { } rx && now - rx.LastProgress > _opt.TransferTimeoutSeconds * 1000)
            {
                _rx = null; _abandonedKind = rx.Kind;
                rx.Done.TrySetException(new NetplayException($"Receiving {rx.What} stalled ({rx.Got * 100L / rx.Buf.Length}% after {_opt.TransferTimeoutSeconds:0} s without progress). Try again."));
            }
            else if (_rx is { } rx2 && now > rx2.Deadline)
            {
                _rx = null; _abandonedKind = rx2.Kind;
                rx2.Done.TrySetException(new NetplayException($"Receiving {rx2.What} is too slow ({rx2.Got * 100L / rx2.Buf.Length}% so far): not started. Try again on a better connection."));
            }
            // the host answered (it is there) but never announced its game
            if (_phase == Phase.Hello && _offer == null && _order.FirstOrDefault() is { RttSamples: > 0 } && now - _created > (_opt.ConnectTimeoutSeconds + _opt.LobbyJoinSeconds / 6) * 1000)
                Close("The host did not announce its game (an older or broken host?)", false);
        }
    }

    // ------------------------------------------------------------------ client
    void OnGame(BinaryReader r)
    {
        if (_offer != null) return;
        NetplayGameOffer offer;
        ulong cookie;
        try { cookie = r.ReadUInt64(); offer = NetplayGameOffer.Read(r); }
        catch (Exception e) when (e is InvalidDataException or IOException) { FailJoinLocked("The host sent an invalid game description (" + e.Message + ")"); return; }
        _offer = offer; _cookie = cookie;
        // the apps (which join with a provider) can't load these games yet; a core-level session (tests) still runs any core
        if (_opt.Provider != null && NetplayGameOffer.Unsupported(offer.System))
        {
            FailJoinLocked(offer.PlatformId != null || Platforms.IsPlugin(offer.System)
                ? $"The host plays {offer.Describe()} on the {Platforms.NameOf(offer.System, offer.PlatformId)}, which netplay here cannot run (a platform that is not installed, or one without netplay support)."
                : $"The host plays {offer.Describe()} on the {ConsoleSystems.Name(offer.System)}: netplay in this version supports the NES, Game Boy / Game Boy Color, Super NES and Game Boy Advance only.");
            return;
        }
        var pv = _opt.Provider;
        if (pv == null)
        {
            // no provider (command line, tests): the game loaded now, as it is; the host checks it
            uint crc; ConsoleSystem system; byte[]? sha;
            lock (_emuLock) { crc = _core.ContentCrc; system = _core.System; sha = _core is Nes { Cart.Image: { } img } ? GameContent.Sha256(img) : null; }
            SendHelloLocked(crc, system, sha);
            return;
        }
        _resolveCts = new CancellationTokenSource();
        var ct = _resolveCts.Token;
        _resolve = Task.Run(() => ResolveAsync(offer, pv, ct));
    }

    void SendHelloLocked(uint crc, ConsoleSystem system, byte[]? imageSha)
    {
        var host = _order.FirstOrDefault();
        if (host == null) return;
        var sha = imageSha is { Length: 32 } ? imageSha : new byte[32];
        SendReliable(host, Pack(w => { w.Write(MHello); w.Write(_cookie); w.Write(crc); Platforms.WriteSystem(w, system); w.Write(sha); }));
        Say("Synchronizing with the host...");
    }

    void SayNow(string s)
    {
        lock (_lk) { if (_phase == Phase.Closed) return; Say(s); }
        FlushEvents();
    }

    /// <summary>Under _lk: tells the host why this side leaves, and closes.</summary>
    void FailJoinLocked(string why)
    {
        if (_phase == Phase.Closed) return;
        var host = _order.FirstOrDefault();
        if (host != null) SendReject(host.Ep, why);
        Close(why, false);
    }

    async Task ResolveAsync(NetplayGameOffer offer, INetplayGameProvider pv, CancellationToken ct)
    {
        try
        {
            var load = await FindGameAsync(offer, pv, ct).ConfigureAwait(false);
            IConsoleCore core;
            lock (_lk) core = _core;
            if (load != null)
            {
                ct.ThrowIfCancellationRequested();
                SayNow($"Loading {offer.Describe()}...");
                core = pv.Load(load);
            }
            ct.ThrowIfCancellationRequested();
            uint crc; ConsoleSystem system; bool loaded; double fps; InputLayout layout; byte[]? image;
            lock (_emuLock)
            {
                loaded = core.IsLoaded; crc = core.ContentCrc; system = core.System; fps = core.FrameRate; layout = core.Input;
                image = core is Nes { Cart.Image: { } ni } ? ni : null;
                if (core is Nes nes) nes.ReduceSlowdownBlocked = true; // every peer must run the same timeline (Nes.Slowdown.cs)
            }
            // the hash of what was really loaded (the front end's loader may patch or convert), never the announced one
            image ??= pv.Loaded is { } li ? li.Image : null;
            var sha = image != null ? GameContent.Sha256(image) : null;
            if (!loaded) throw new NetplayException($"{offer.Describe()} could not be loaded");
            if (system != offer.System)
                throw new NetplayException($"System mismatch: the host runs {offer.Describe()} on the {Platforms.NameOf(offer.System, offer.PlatformId)}, it was loaded here on the {ConsoleSystems.Name(system)}.");
            lock (_lk)
            {
                if (_phase == Phase.Closed) return;
                _core = core; _fps = fps; _layout = layout;
                SendHelloLocked(crc, system, sha);
            }
            FlushEvents();
        }
        catch (OperationCanceledException) { } // the session closed or the user cancelled: Close already said why
        catch (Exception e)
        {
            // a provider can fail in many ways (unreadable file, unsupported mapper, missing FDS BIOS): each becomes the reason the join ends
            lock (_lk) FailJoinLocked(e is NetplayException ? e.Message : "Could not load the host's game: " + e.Message);
            FlushEvents();
        }
    }

    static bool Same(byte[] data, byte[] sha) => GameContent.Sha256(data).AsSpan().SequenceEqual(sha);

    /// <summary>What to load: null when the game running now is already the host's; else the image (own copy rebuilt with the host's
    /// header, patched with the received patch; or the received game). Throws <see cref="NetplayException"/> with the message for the user.</summary>
    async Task<NetplayGameLoad?> FindGameAsync(NetplayGameOffer offer, INetplayGameProvider pv, CancellationToken ct)
    {
        var loaded = pv.Loaded;
        bool loadedSame = loaded is { } li && Same(li.Image, offer.ImageSha256);
        if (loadedSame && loaded!.Value.System == offer.System) return null;
        NetplayMatch? m = null;
        if (offer.HasContent)
        {
            SayNow($"Looking for {offer.Describe()} in your library and recent files...");
            int shown = -1;
            m = await Task.Run(() => NetplayGameMatcher.Find(offer, pv.Candidates(offer, ct), (i, n) =>
            {
                if (n >= 50 && i * 10 / n != shown) { shown = i * 10 / n; SayNow($"Looking for {offer.Describe()}: {i} of {n} files checked..."); }
            }, ct), ct).ConfigureAwait(false);
        }
        if (m != null)
        {
            var raw = GameContent.Rebuild(m.Raw, offer);
            bool snes = offer.System == ConsoleSystem.SuperNes; // the host runs the ROM without its copier header (RomImage)
            if (offer.Patch is not { } pi)
            {
                var plain = RomImage.Prepare(raw, null, snes);
                if (!Same(plain, offer.ImageSha256)) throw new NetplayException($"Your copy of {offer.Describe()} ({m.Candidate.Name}) is the same game, but the host runs a different image of it.");
                return new NetplayGameLoad { Offer = offer, Image = plain, Base = m };
            }
            // the patched game may not be larger than a game this side would accept from the host, and must be the announced size
            int max = NetplayGameOffer.MaxRomBytes(offer.System);
            if (offer.ImageSize <= 0 || offer.ImageSize > max)
                throw new NetplayException($"The host's patch \"{pi.Name}\" makes {offer.Describe()} {SizeText(offer.ImageSize)}, more than the {SizeText(max)} netplay accepts for the {ConsoleSystems.Name(offer.System)}: not started.");
            bool resized = offer.ImageSize > 2L * raw.Length || 2L * offer.ImageSize < raw.Length;
            if (resized && !pv.CanReceiveRom) throw new NetplayException(RewriteMessage(offer, pi));
            SayNow($"Found {m.Candidate.Name}. Receiving the host's patch \"{pi.Name}\" ({SizeText(pi.Size)})...");
            var patch = await ReceiveAsync(ChunkPatch, pi.Size, pi.Sha256, $"the patch \"{pi.Name}\"", ct).ConfigureAwait(false);
            int header = snes && RomImage.HasCopierHeader(raw) ? RomImage.CopierHeaderSize : 0;
            if (RomPatcher.DeclaredOutputSize(raw.Length, patch) is var declared && declared > offer.ImageSize + header)
                throw new NetplayException($"The host's patch \"{pi.Name}\" writes past the announced size of {offer.Describe()}: not started.");
            byte[] image;
            try { image = RomImage.Prepare(raw, patch, snes, offer.ImageSize); }
            catch (InvalidDataException e) { throw new NetplayException($"The host's patch \"{pi.Name}\" does not apply to your copy of {offer.Describe()}: {e.Message}"); }
            if (image.Length != offer.ImageSize || !Same(image, offer.ImageSha256))
                throw new NetplayException($"With the patch \"{pi.Name}\" your copy of {offer.Describe()} still differs from the host's game: not started.");
            if (resized || Rewrites(RomImage.Prepare(raw, null, snes), image))
            {
                // most of the game replaced: that is receiving a game, whatever the file is called - same rules and question
                if (!pv.CanReceiveRom) throw new NetplayException(RewriteMessage(offer, pi));
                if (!await Ask(pv.AcceptRomAsync(offer, ct), ct).ConfigureAwait(false))
                    throw new NetplayException(RewriteMessage(offer, pi) + " You declined it.");
                return new NetplayGameLoad { Offer = offer, Image = image, Received = true };
            }
            bool keep = await Ask(pv.KeepPatchAsync(offer, ct), ct).ConfigureAwait(false);
            return new NetplayGameLoad { Offer = offer, Image = image, Base = m, Patch = patch, KeepPatch = keep };
        }
        if (loadedSame) return new NetplayGameLoad { Offer = offer, Image = loaded!.Value.Image }; // the right game, the wrong model: load it again
        string? datName = pv.Dat?.Find(offer.System, offer.ContentCrc32, offer.ContentSize, offer.ContentSha256);
        if (offer.RomOffered && pv.CanReceiveRom)
        {
            if (!await Ask(pv.AcceptRomAsync(offer, ct), ct).ConfigureAwait(false)) throw new NetplayException(offer.NeedMessage(datName) + " You declined the host's copy.");
            SayNow($"Receiving {offer.Describe()} from the host ({SizeText(offer.ImageSize)})...");
            var img = await ReceiveAsync(ChunkRom, offer.ImageSize, offer.ImageSha256, "the game", ct).ConfigureAwait(false);
            return new NetplayGameLoad { Offer = offer, Image = img, Received = true };
        }
        throw new NetplayException(offer.NeedMessage(datName));
    }

    static string RewriteMessage(NetplayGameOffer offer, NetplayPatchInfo pi) =>
        $"The host's patch \"{pi.Name}\" replaces most of {offer.Describe()}: that is a different game, which this app only takes as a game sent by the host.";

    /// <summary>True when the patched image differs from the joiner's own copy in more than half of its bytes.</summary>
    static bool Rewrites(byte[] raw, byte[] image)
    {
        int n = Math.Min(raw.Length, image.Length);
        long changed = Math.Abs((long)raw.Length - image.Length);
        for (int i = 0; i < n; i++) if (raw[i] != image[i]) changed++;
        return changed * 2 > raw.Length;
    }

    /// <summary>A question to the user: no answer within <see cref="NetplayOptions.QuestionTimeoutSeconds"/> counts as "no".</summary>
    async Task<bool> Ask(Task<bool> question, CancellationToken ct)
    {
        try { return await question.WaitAsync(TimeSpan.FromSeconds(_opt.QuestionTimeoutSeconds), ct).ConfigureAwait(false); }
        catch (TimeoutException) { return false; }
    }

    async Task<byte[]> ReceiveAsync(byte kind, int size, byte[] sha, string what, CancellationToken ct)
    {
        var rx = new Incoming { Kind = kind, Buf = new byte[size], Sha = sha, What = what }; // size: validated by NetplayGameOffer.Read
        lock (_lk)
        {
            if (_phase == Phase.Closed || _order.FirstOrDefault() is not { } host) throw new OperationCanceledException();
            rx.LastProgress = Now;
            rx.Deadline = rx.LastProgress + TransferAllowanceMs(size);
            _rx = rx;
            SendReliable(host, Pack(w => { w.Write(MRequest); w.Write(_cookie); w.Write(kind); }));
        }
        using (ct.Register(() => rx.Done.TrySetCanceled()))
            return await rx.Done.Task.ConfigureAwait(false);
    }

    void OnChunk(BinaryReader r)
    {
        byte kind = r.ReadByte(); int total = r.ReadInt32(), off = r.ReadInt32(), len = r.ReadUInt16();
        var rx = _rx;
        byte[]? data = null;
        if (rx != null && kind == rx.Kind && total == rx.Buf.Length && off == rx.Got && len is > 0 and <= ChunkBytes && (long)off + len <= total)
        {
            data = r.ReadBytes(len);
            if (data.Length != len) data = null;
        }
        if (data == null && rx == null && kind == _abandonedKind) return; // a late chunk of a transfer already given up on
        if (data == null)
        {
            // a chunk nobody asked for, the wrong size or place, or a length past the end: a broken or hostile host
            const string bad = "The host sent an invalid file transfer";
            if (rx != null) { _rx = null; rx.Done.TrySetException(new NetplayException(bad)); }
            FailJoinLocked(bad);
            return;
        }
        data.CopyTo(rx!.Buf, off);
        rx.Got += len;
        rx.LastProgress = Now;
        int tenth = (int)(rx.Got * 10L / total);
        if (tenth != rx.ShownTenth && rx.Got < total) { rx.ShownTenth = tenth; Say($"Receiving {rx.What}: {tenth * 10}% ({SizeText(rx.Got)} of {SizeText(total)})"); }
        if (rx.Got < total) return;
        _rx = null;
        if (Same(rx.Buf, rx.Sha)) rx.Done.TrySetResult(rx.Buf);
        else rx.Done.TrySetException(new NetplayException($"{char.ToUpperInvariant(rx.What[0])}{rx.What[1..]} arrived damaged (its SHA-256 differs from the host's announcement): not started."));
    }

    /// <summary>Under _lk (Close): ends a search, question or transfer in progress.</summary>
    void CancelContent()
    {
        try { _resolveCts?.Cancel(); } catch (ObjectDisposedException) { } // already finished and disposed
        if (_rx is { } rx) { _rx = null; _abandonedKind = rx.Kind; rx.Done.TrySetCanceled(); }
    }

    /// <summary>Dispose: waits briefly for the search / load to notice the cancel (it may be in the middle of loading the game).</summary>
    void StopResolving()
    {
        var t = _resolve;
        if (t == null) return;
        try { t.Wait(3000); } catch (AggregateException) { } // its errors were reported through Close
        if (t.IsCompleted) _resolveCts?.Dispose(); // else still running (a provider ignoring the cancel): leave the token source alive for it
    }
}
