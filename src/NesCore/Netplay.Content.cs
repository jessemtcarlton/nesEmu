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
/// by SHA-256 at the end. The client loads the game, then sends Hello(CRC, system, image SHA-256), which the host compares with its
/// own (the identical-data check), and the session goes on as before (Welcome with the start state ...). A joiner that cannot play
/// says why with a Reject the host shows in its lobby.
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
        public double LastProgress;
        public int ShownTenth = -1;
        public readonly TaskCompletionSource<byte[]> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Host: the game announced to joiners.</summary>
    NetplayHostGame _game = null!;
    /// <summary>Client: the host's announcement (once), the transfer in progress, and the search / load running for it.</summary>
    NetplayGameOffer? _offer;
    Incoming? _rx;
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

    static string Cut40(string s) => s.Length > 40 ? s[..40] : s;

    /// <summary>"512 KB", "2.5 MB".</summary>
    public static string SizeText(long bytes) => bytes >= 1 << 20 ? (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : Math.Max(1, (bytes + 1023) / 1024) + " KB";

    // ------------------------------------------------------------------ host
    void OnJoin(Peer peer, BinaryReader r)
    {
        int ver = r.ReadUInt16(); string name = r.ReadString(); bool hardcore = r.ReadBoolean(); byte caps = r.ReadByte();
        string? err = ver != ProtocolVersion ? $"Protocol version mismatch (host {ProtocolVersion}, you {ver}): use the same emulator version"
            : hardcore && SpeedPercent < 100 ? $"The session runs at {SpeedPercent}%: speeds below 100% are not allowed in RetroAchievements hardcore mode" : null;
        if (err == null && _order.Count(p => p.Joined) >= PlayerCount - 1) err = "The game is full";
        if (err != null)
        {
            SendReject(peer.Ep, err);
            DropPeer(peer);
            Say("Rejected a player: " + err + " - waiting for players...");
            return;
        }
        peer.Joined = true; peer.Hardcore = hardcore; peer.CanReceiveRom = (caps & 1) != 0; peer.Name = Cut40(name);
        SendReliable(peer, Pack(w => { w.Write(MGame); _game.Offer.Write(w); }));
        Say($"{peer.Name} is looking for {_game.Offer.Describe()}...");
    }

    void OnHello(Peer peer, BinaryReader r)
    {
        uint crc = r.ReadUInt32(); var system = (ConsoleSystem)r.ReadByte(); var sha = r.ReadBytes(32);
        uint myCrc; ConsoleSystem mySystem;
        lock (_emuLock) { myCrc = _core.ContentCrc; mySystem = _core.System; }
        var offer = _game.Offer;
        bool shaKnown = sha.Length == 32 && sha.Any(b => b != 0) && offer.ImageSha256.Any(b => b != 0);
        string? err = system != mySystem ? $"System mismatch: the host runs {offer.Describe()} on the {ConsoleSystems.Name(mySystem)}, you on the {ConsoleSystems.Name(system)}."
                + (RomFiles.IsGameBoy(system) && RomFiles.IsGameBoy(mySystem) ? " Choose the same model in Emulation settings and load the game again." : " Load the same game.")
            : crc != myCrc || (shaKnown && !sha.AsSpan().SequenceEqual(offer.ImageSha256))
                ? $"ROM mismatch: the host is playing {offer.Describe()} (CRC {myCrc:X8}); your game has CRC {crc:X8}. Both sides must run identical data."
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

    void OnRequest(Peer peer, BinaryReader r)
    {
        byte kind = r.ReadByte();
        byte[]? data = kind == ChunkPatch ? _game.Patch : kind == ChunkRom && _game.Offer.RomOffered && peer.CanReceiveRom ? _game.Image : null;
        if (data == null || data.Length == 0 || peer.Send != null)
        {
            SendReject(peer.Ep, "Asked the host for a file it does not send");
            DropPeer(peer);
            Say("Rejected a player: asked for a file the host does not send - waiting for players...");
            return;
        }
        peer.Send = new Outgoing { Kind = kind, Data = data };
        Say($"Sending {What(kind)} to {peer.Name} ({SizeText(data.Length)})...");
    }

    static string What(byte kind) => kind == ChunkPatch ? "the patch" : "the game";

    /// <summary>Under _lk, every Service: queues the next chunks of each transfer while the peer's reliable queue is short (host);
    /// gives up a transfer that stopped making progress (client).</summary>
    void TransferStep(double now)
    {
        if (Role == NetplayRole.Host)
        {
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
        else if (_rx is { } rx && now - rx.LastProgress > _opt.TransferTimeoutSeconds * 1000)
        {
            _rx = null;
            rx.Done.TrySetException(new NetplayException($"Receiving {rx.What} stalled ({rx.Got * 100L / rx.Buf.Length}% after {_opt.TransferTimeoutSeconds:0} s without progress). Try again."));
        }
    }

    // ------------------------------------------------------------------ client
    void OnGame(BinaryReader r)
    {
        if (_offer != null) return;
        NetplayGameOffer offer;
        try { offer = NetplayGameOffer.Read(r); }
        catch (InvalidDataException e) { FailJoinLocked("The host sent an invalid game description (" + e.Message + ")"); return; }
        _offer = offer;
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
        SendReliable(host, Pack(w => { w.Write(MHello); w.Write(crc); w.Write((byte)system); w.Write(sha); }));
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
            uint crc; ConsoleSystem system; bool loaded; double fps; InputLayout layout;
            lock (_emuLock)
            {
                loaded = core.IsLoaded; crc = core.ContentCrc; system = core.System; fps = core.FrameRate; layout = core.Input;
                if (core is Nes nes) nes.ReduceSlowdownBlocked = true; // every peer must run the same timeline (Nes.Slowdown.cs)
            }
            if (!loaded) throw new NetplayException($"{offer.Describe()} could not be loaded");
            if (system != offer.System)
                throw new NetplayException($"System mismatch: the host runs {offer.Describe()} on the {ConsoleSystems.Name(offer.System)}, it was loaded here on the {ConsoleSystems.Name(system)}.");
            lock (_lk)
            {
                if (_phase == Phase.Closed) return;
                _core = core; _fps = fps; _layout = layout;
                SendHelloLocked(crc, system, offer.ImageSha256);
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
            if (offer.Patch is not { } pi)
            {
                if (!Same(raw, offer.ImageSha256)) throw new NetplayException($"Your copy of {offer.Describe()} ({m.Candidate.Name}) is the same game, but the host runs a different image of it.");
                return new NetplayGameLoad { Offer = offer, Image = raw, Base = m };
            }
            SayNow($"Found {m.Candidate.Name}. Receiving the host's patch \"{pi.Name}\" ({SizeText(pi.Size)})...");
            var patch = await ReceiveAsync(ChunkPatch, pi.Size, pi.Sha256, $"the patch \"{pi.Name}\"", ct).ConfigureAwait(false);
            byte[] image;
            try { image = RomPatcher.Apply(raw, patch); }
            catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException or OverflowException)
            { throw new NetplayException($"The host's patch \"{pi.Name}\" does not apply to your copy of {offer.Describe()}: {e.Message}"); }
            if (!Same(image, offer.ImageSha256))
                throw new NetplayException($"With the patch \"{pi.Name}\" your copy of {offer.Describe()} still differs from the host's game: not started.");
            bool keep = await pv.KeepPatchAsync(offer, ct).ConfigureAwait(false);
            return new NetplayGameLoad { Offer = offer, Image = image, Base = m, Patch = patch, KeepPatch = keep };
        }
        if (loadedSame) return new NetplayGameLoad { Offer = offer, Image = loaded!.Value.Image }; // the right game, the wrong model: load it again
        string? datName = pv.Dat?.Find(offer.System, offer.ContentCrc32, offer.ContentSize, offer.ContentSha256);
        if (offer.RomOffered && pv.CanReceiveRom)
        {
            if (!await pv.AcceptRomAsync(offer, ct).ConfigureAwait(false)) throw new NetplayException(offer.NeedMessage(datName) + " You declined the host's copy.");
            SayNow($"Receiving {offer.Describe()} from the host ({SizeText(offer.ImageSize)})...");
            var img = await ReceiveAsync(ChunkRom, offer.ImageSize, offer.ImageSha256, "the game", ct).ConfigureAwait(false);
            return new NetplayGameLoad { Offer = offer, Image = img, Received = true };
        }
        throw new NetplayException(offer.NeedMessage(datName));
    }

    async Task<byte[]> ReceiveAsync(byte kind, int size, byte[] sha, string what, CancellationToken ct)
    {
        var rx = new Incoming { Kind = kind, Buf = new byte[size], Sha = sha, What = what }; // size: validated by NetplayGameOffer.Read
        lock (_lk)
        {
            if (_phase == Phase.Closed || _order.FirstOrDefault() is not { } host) throw new OperationCanceledException();
            rx.LastProgress = Now;
            _rx = rx;
            SendReliable(host, new[] { MRequest, kind });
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
        if (_rx is { } rx) { _rx = null; rx.Done.TrySetCanceled(); }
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
