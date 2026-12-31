using System.Diagnostics;
using System.Text;
using NesCore.NetplayContent;
using NesCore.Systems;

namespace NesCore;

public sealed class NetplayException : Exception { public NetplayException(string m) : base(m) { } }

public sealed class NetplayOptions
{
    /// <summary>Host only: input delay in frames 0-8; -1 = automatic from the measured round-trip time.</summary>
    public int Delay = -1;
    /// <summary>Host only: how many frames may be predicted ahead of the confirmed inputs and rolled back (0-15).
    /// 0 = classic delay-based lockstep (a frame runs only once every player's input for it is here).</summary>
    public int MaxRollback = NetplaySession.DefaultMaxRollback;
    /// <summary>Host only: players in the session, 2-4 (the host waits for all of them).</summary>
    public int Players = 2;
    public string RomName = "";
    public string PlayerName = "Player";
    /// <summary>Host only: session speed percent, <see cref="NetplaySession.MinSpeed"/>-<see cref="NetplaySession.MaxSpeed"/>
    /// (every peer paces at the game's rate times this).</summary>
    public int SpeedPercent = 100;
    /// <summary>Host only: "Run 50 Hz games at 60 Hz" for the session (NesCore.Pacing.HostRate), the host's own setting.</summary>
    public bool Pal60;
    /// <summary>This side is in RetroAchievements hardcore mode: session speeds below 100% are refused (no slow motion in hardcore).</summary>
    public bool Hardcore;
    /// <summary>Testing hook: the protocol version this side sends (default <see cref="NetplaySession.ProtocolVersion"/>), to
    /// check that an old build is turned away cleanly.</summary>
    public int? WireVersion;
    /// <summary>Client: give up when the host does not answer for this long.</summary>
    public double ConnectTimeoutSeconds = 10;
    /// <summary>A running session ends when a peer has been silent this long.</summary>
    public double PeerTimeoutSeconds = 10;
    /// <summary>Host: the game it announces (<see cref="NetplayHostGame.Create"/>: content hash, names, patch, the file itself when
    /// the user allowed sending it). Null = built from a NES core's cartridge image (no patch, nothing to send).</summary>
    public NetplayHostGame? Game;
    /// <summary>Client: finds the host's game in the library, fetches the patch or the game and loads it. Null = the game loaded now
    /// is used as it is (it must already be the host's).</summary>
    public INetplayGameProvider? Provider;
    /// <summary>A patch or game transfer gives up after this long without progress (and, whatever the progress, when it runs slower
    /// than about 16 KB/s overall plus this much slack).</summary>
    public double TransferTimeoutSeconds = 30;
    /// <summary>The slowest overall transfer rate accepted, in bytes per second (see <see cref="TransferTimeoutSeconds"/>).</summary>
    public double MinTransferRate = 16 << 10;
    /// <summary>Host: a player who joined must have the game loaded (Hello) within this long, plus the time its transfer may take;
    /// otherwise the place is freed. Client: the host must announce its game this long after it first answers.</summary>
    public double LobbyJoinSeconds = 180;
    /// <summary>Client: a question to the user (accept the host's game, keep the patch) counts as "no" after this long.</summary>
    public double QuestionTimeoutSeconds = 90;
    /// <summary>Host: called with the session as soon as the lobby is open (before <see cref="NetplaySession.Host"/> returns), so a
    /// front end can show <see cref="NetplaySession.LobbyPlayers"/> and offer <see cref="NetplaySession.TurnAwayWaiting"/>.</summary>
    public Action<NetplaySession>? Created;
    /// <summary>Testing hook (host): rewrites every outgoing transfer chunk message, to play a malicious or broken host.</summary>
    public Func<byte[], byte[]>? TestMutateChunk;
    // ---- testing hooks: a virtual clock (ms) and no background thread (the caller drives Service()).
    public Func<double>? ClockMs;
    public bool ManualService;
}

public enum NetplayRole { Host, Client }
/// <summary>Result of <see cref="NetplaySession.BeginFrame(in Systems.InputFrame, out Systems.InputFrame, int)"/>: Run = run the frame with the returned input; Stall = cannot advance yet
/// (too far ahead of the other players' confirmed inputs; retry, skip audio); Closed = the session ended.</summary>
public enum NetStep { Run, Stall, Closed }

/// <summary>
/// GGPO-style rollback netplay for 2-5 players over UDP, for any <see cref="IConsoleCore"/> (star topology: the host relays inputs, so only the host needs a reachable port).
///
/// <b>Rollback.</b> Every player's input for frame f is sampled at frame f-<see cref="Delay"/> and sent at once. A frame runs as soon as it
/// is at most <see cref="MaxRollback"/> frames past the last frame for which every player's input is known (<see cref="ConfirmedFrame"/>);
/// missing remote inputs are predicted by repeating that player's last known input. The raw state before every unconfirmed frame is kept
/// in a ring. When a remote input arrives that differs from what was predicted for frame f, the next <see cref="BeginFrame(in InputFrame, out InputFrame, int)"/> loads the
/// state before f and re-simulates f..now with the corrected inputs (<see cref="RunAhead.RunSilently"/>: like run-ahead's speculative frames
/// the re-simulated frames are never heard and script hooks do not see them; one new frame's audio per host frame keeps the sound
/// continuous) and the newly run frame is the one presented. MaxRollback 0 is plain delay-based lockstep (no snapshots, no rollback).
///
/// <b>Time sync.</b> Every packet carries the sender's frame; each side estimates the others' current frame (+ half the ping) and a side
/// that runs ahead slows down slightly through <see cref="FrameTimeScale"/> (the host loop stretches its frame time with it).
///
/// <b>Wire.</b> Datagram = header (magic, <see cref="ProtocolVersion"/>, kind, send time, echoed peer time + hold time for the ping),
/// a reliable ordered message channel (fragments with sequence numbers, cumulative acks, retransmission; carries the handshake,
/// the save state, pause, chat and desync hashes) and the game section (sender frame, per-player input acks, and for every player stream
/// all inputs the receiver has not acknowledged yet, run-length coded: packet loss and reordering cost nothing as long as one later
/// packet arrives). Handshake: client Hello(version, ROM CRC, name, hardcore, system) -> host waits for all players, measures the ping, picks the delay,
/// sends Welcome(player index, delay, rollback window, sprite-limit / OAM-corruption flags, InputConfig, names, full save state; the state
/// names the GBA / FDS BIOS, so the joiner runs the host's or leaves with a message naming it, <see cref="IBiosCore"/>) ->
/// client loads it and answers Ready -> host loads its own copy of the state and sends Start; frame 0 begins on every side.
/// Inputs travel as <see cref="InputFrame"/>s; the core's <see cref="InputLayout"/> says how players combine (NES: player 1 is the
/// host's pad with every other device of the host's sampler, player k+1 is client k's Pad1 and its turbo bits). The NES-only parts
/// of Welcome (sprite-limit / OAM flags, InputConfig) are sent as defaults for other systems, and cheats are NES-only.
/// Every <see cref="HashInterval"/> confirmed frames each client and the host exchange a state hash (desync detection).
///
/// <b>Session speed.</b> Every peer paces at the game's rate (with the host's "Run 50 Hz games at 60 Hz" choice,
/// <see cref="Pal60"/>) times <see cref="SpeedPercent"/>, both sent in Welcome. The host can change them while running
/// (<see cref="RequestSpeed"/>): a Speed message names a frame a little ahead of everyone, and each peer switches when it reaches
/// that frame. Speed is pacing only (the emulated frames are the same at any speed), so rollback and the desync hashes are not
/// affected; the time sync measures frames in the session's frame time. Peers in RetroAchievements hardcore refuse speeds below 100%.
/// </summary>
public sealed partial class NetplaySession : IDisposable
{
    public const int ProtocolVersion = 31; // 4: save state format 2 at session start; 5: clean-room DMA/interrupt/frame counter state layout; 6: session speed; 7: system in Hello; 8: game announcement, auto-match, patch and game transfer; 9: Super NES and Game Boy Advance games (an older peer cannot run or match them); 10: the start state names the GBA / FDS BIOS and the joiner runs the host's (IBiosCore); 11: SG-1000, Master System and Game Gear games; 12: Mega Drive / Genesis games; 15: plugin platforms, named by id in Hello and the game announcement (Platforms.WriteSystem); 16: 32X games (13 and 14 were taken by work on other branches); 18: another branch (the Atari computers); 19: Sufami Turbo and Satellaview games and their BIOS, Virtual Boy games, Pokémon Mini games, Game & Watch programs (an older peer cannot run them); 20: PC Engine / SuperGrafx games and five players (the PC Engine's multitap); 21: 32-byte input frames (computer keyboards, media commands), the VIC-20 and the C64 (they were 17 on their branch); 22: the Atari 2600, 7800 and Lynx platforms (an older peer does not have them); 23: the Atari 5200 platform; 24: Sega CD games, matched by the disc identity; 25: the FM Towns; 26: the MSX and MSX2; 27: FM Towns games (25 on its branch), matched by the disc identity or floppy; 28: the Atari 400/800/XL/XE computers; 29: the host's enhancements (sprite limit, overclock) in Welcome; 30: the Atari Jaguar platform; 31: 64-byte input frames (multitap pads, light guns, mice, the arcade panel) and up to eight players

    /// <summary>The reject text for peers on different protocol versions: names both and says which side must update (the
    /// joiner reads it, so "you" is the joiner).</summary>
    public static string VersionMismatch(int host, int you) =>
        $"Protocol version mismatch (host {host}, you {you}): " + (you < host ? "please update BeamRacer to the host's version"
            : "the host must update BeamRacer to yours"); // short: it answers a datagram from anyone (no amplification)
    /// <summary>Session speed range (percent) and the presets the front ends offer.</summary>
    public const int MinSpeed = 50, MaxSpeed = 300;
    public static readonly int[] SpeedPresets = { 75, 100, 125, 150, 200 };
    public const int DefaultPort = 7845;
    public const int HashInterval = 60;
    public const int DefaultMaxRollback = 8, MaxRollbackLimit = 15, MaxDelay = 8, MaxPlayers = 8;
    const int Ring = 1024, RingMask = Ring - 1, SnapRing = 32;
    const int FragSize = 1000, Window = 64, MaxDatagram = 1300;
    /// <summary>Size of a data datagram's fixed header; the Join message is padded to <see cref="JoinMinBytes"/> so that the host's
    /// answer to a joiner it has not heard back from stays a small multiple of what it received.</summary>
    const int DataHeaderBytes = 21, JoinMinBytes = 1200;
    /// <summary>Host lobby: most peers (joined or just knocking) kept at once.</summary>
    const int MaxLobbyPeers = 16;
    /// <summary>Largest reliable message (the start state is the big one: tens of KB). Anything above is an attack or a bug.</summary>
    const int MaxMessageBytes = 16 << 20;
    const double KeepaliveMs = 15;
    const ushort Magic = 0x4E52; // "RN"
    const byte PData = 0, PReject = 1, PBye = 2;
    const byte MHello = 1, MWelcome = 2, MReady = 3, MStart = 4, MPause = 5, MHash = 6, MChat = 7, MSpeed = 8, MJoin = 9, MGame = 10, MRequest = 11, MChunk = 12;

    enum Phase { Lobby, Transfer, Hello, WaitStart, Running, Closed }

    // ------------------------------------------------------------------ public state
    public NetplayRole Role { get; }
    /// <summary>Input delay in frames (decided by the host).</summary>
    public int Delay { get; private set; }
    /// <summary>Rollback window in frames (0 = delay-based lockstep).</summary>
    public int MaxRollback { get; private set; }
    /// <summary>This side's player index (0 = host = player 1).</summary>
    public int PlayerIndex { get; private set; }
    public int PlayerCount { get; private set; } = 2;
    /// <summary>The other players' names ("A, B" with more than one).</summary>
    public string PeerName { get; private set; } = "";
    /// <summary>Frames completed since the start (the next frame to run).</summary>
    public long Frame => _frame;
    /// <summary>Last frame for which every player's input is known (-1 = none).</summary>
    public long ConfirmedFrame { get { lock (_lk) return MinKnown(); } }
    /// <summary>Ping to the host (client) or the worst ping among the clients (host), smoothed.</summary>
    public double RttMs { get; private set; }
    public bool Closed => _phase == Phase.Closed;
    public bool IsRunning => _phase == Phase.Running;
    public string? CloseReason { get; private set; }
    /// <summary>Frame number of the first detected desync, or -1.</summary>
    public long DesyncFrame { get; private set; } = -1;
    public bool PeerPaused { get; private set; }
    /// <summary>Host frame time multiplier (1 = normal, up to 1.08): above 1 this side is ahead of the others and slows down to let them catch up.</summary>
    public double FrameTimeScale { get; private set; } = 1;
    /// <summary>Smoothed frame advantage over the furthest-behind peer (positive = this side runs ahead).</summary>
    public double FrameAdvantage { get; private set; }
    /// <summary>Session speed percent in effect (the same on every peer from the same frame on).</summary>
    public int SpeedPercent { get; private set; } = 100;
    /// <summary>The host's "Run 50 Hz games at 60 Hz" choice for the session (NesCore.Pacing.HostRate.Pal60Option).</summary>
    public bool Pal60 { get; private set; }
    /// <summary>Frame from which the current speed applies (0 = from the start).</summary>
    public long SpeedFrom { get; private set; }
    /// <summary>A speed change announced for a later frame (frame, speed, PAL at 60 Hz), or null.</summary>
    public (long Frame, int Speed, bool Pal60)? PendingSpeed { get { lock (_lk) return _pendingSpeed; } }
    (long Frame, int Speed, bool Pal60)? _pendingSpeed;
    /// <summary>Some player is in RetroAchievements hardcore mode (host: from the Hello messages and its own option).</summary>
    public bool AnyHardcore { get; private set; }
    /// <summary>Paced frame rate of the session at 100% (the game's, or 60.0988 for a 50 Hz game with <see cref="Pal60"/>), times the speed.</summary>
    public double SessionFps => Pacing.HostRate.PacedFps(Pal60, _fps, false) * SpeedPercent / 100.0;

    // ---- statistics (UI / tests)
    public long Rollbacks { get; private set; }
    public long ResimulatedFrames { get; private set; }
    public int LastRollbackFrames { get; private set; }
    public int MaxRollbackFramesSeen { get; private set; }
    /// <summary>Smoothed rollback depth per host frame (frames re-simulated / frame).</summary>
    public double RecentRollbackFrames { get; private set; }
    /// <summary>Time spent loading + re-simulating in the last rollback, smoothed and worst (ms).</summary>
    public double AvgRollbackMs { get; private set; }
    public double MaxRollbackMs { get; private set; }
    public long StallCount { get; private set; }
    public long HashesCompared { get; private set; }
    public long PacketsSent { get; private set; }
    public long PacketsReceived { get; private set; }

    public event Action<string>? Disconnected;
    public event Action<long>? Desync;
    public event Action<bool>? PauseChanged;
    public event Action<string>? ChatReceived;
    /// <summary>The session speed changed (speed percent, PAL at 60 Hz); raised on the thread that ran the frame it applies from.</summary>
    public event Action<int, bool>? SpeedChanged;

    /// <summary>One line for status bars: ping, delay, rollback.</summary>
    public string StatsText =>
        $"ping {RttMs:0} ms | delay {Delay} | " + (MaxRollback == 0 ? "lockstep" : $"rollback {RecentRollbackFrames:0.0} (max {MaxRollbackFramesSeen}/{MaxRollback}) {AvgRollbackMs:0.0} ms") +
        (FrameTimeScale > 1.001 ? $" | slowing {(FrameTimeScale - 1) * 100:0.0}%" : "") + (SpeedText is { Length: > 0 } sp ? " | " + sp : "");

    /// <summary>The session's rate for status lines ("netplay 150%", "netplay 100%, PAL at 60 Hz"), empty at plain 100%.</summary>
    public string SpeedText => SpeedPercent == 100 && !Pal60 ? "" : $"netplay {SpeedPercent}%" + (Pacing.HostRate.Pal60Applies(Pal60, _fps, false) ? ", PAL at 60 Hz" : "");

    // ------------------------------------------------------------------ internals
    sealed class Frag { public uint Seq; public bool End; public byte[] Data = null!; public double SentAt = -1e9; }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "owns only a MemoryStream, which holds no OS resource")]
    sealed class Peer
    {
        public readonly object Ep;
        public Peer(object ep) { Ep = ep; }
        public int Player = -1;
        public string Name = "";
        public bool Hello, Ready, Hardcore;
        /// <summary>Host: the peer sent Join and got the game announcement; it may ask for the patch or the game (CanReceiveRom).</summary>
        public bool Joined, CanReceiveRom;
        /// <summary>Host: a transfer to this peer in progress (Content.cs), and the kinds already sent (one of each per peer).</summary>
        public Outgoing? Send;
        public int SentKinds;
        /// <summary>Host: the random number sent with the game announcement; a peer that echoes it (Request, Hello) receives at its
        /// address, so it is <see cref="Proven"/>. Before that the host sends it at most about three times what it received
        /// (no amplification for a spoofed source address).</summary>
        public ulong Cookie;
        public bool Proven;
        public long BytesIn, BytesOut;
        /// <summary>Host lobby: when this peer must have sent Join (new peer) or Hello (joined peer) by, in clock ms.</summary>
        public double Deadline;
        // reliable channel
        public uint NextSeq, RecvNext;
        public readonly List<Frag> Out = new();
        public readonly Dictionary<uint, Frag> Early = new();
        public readonly MemoryStream Assembly = new();
        // timing
        public double LastRecv, LastSend = -1e9;
        public uint EchoStamp; public double EchoAt; public bool HaveEcho;
        public double Rtt = -1; public int RttSamples;
        // game
        public readonly int[] Knows = [.. Enumerable.Repeat(-1, MaxPlayers)];
        public long RemoteFrame = -1; public double RemoteFrameAt;
    }

    readonly INetplayTransport _t;
    /// <summary>The console. A client may switch it once, before Hello, when it loads the host's game (Content.cs); written under _lk.</summary>
    IConsoleCore _core;
    InputLayout _layout;
    readonly object _emuLock;
    readonly object _lk = new();
    readonly NetplayOptions _opt;
    readonly Func<double> _clock;
    /// <summary>The console's own frame rate (<see cref="IConsoleCore.FrameRate"/>) when the session was made.</summary>
    double _fps;
    readonly int _wire;
    /// <summary>Real-time length of a frame at the session rate (time sync, auto delay).</summary>
    double FrameMs => 1000.0 / SessionFps;
    readonly Dictionary<object, Peer> _peers = new();
    readonly List<Peer> _order = new(); // join order
    readonly List<(Cheat c, bool en)> _cheatBackup = new();
    readonly List<Action> _events = new();
    readonly byte[] _pkt = new byte[2048];
    volatile Phase _phase;
    readonly double _created;
    Action<string>? _status;
    byte[]? _startState;
    Thread? _service;
    volatile bool _quit;
    bool _cheatsOff;

    // input logs / rollback bookkeeping (all under _lk)
    readonly InputFrame[][] _log = new InputFrame[MaxPlayers][];
    readonly InputFrame[][] _used = new InputFrame[MaxPlayers][];
    readonly int[] _known = new int[MaxPlayers];
    bool _logsReady;
    long _frame;
    int _usedThrough = -1, _sampledFor = -1;
    int _firstWrong = int.MaxValue;
    readonly MemoryStream[] _snap = new MemoryStream[SnapRing];
    readonly int[] _snapFrame = new int[SnapRing];
    readonly Dictionary<long, uint> _pendingHash = new(), _myHashes = new();
    readonly Dictionary<(int, long), uint> _peerHashes = new();
    bool _localPaused;

    NetplaySession(INetplayTransport t, IConsoleCore core, object emuLock, NetplayRole role, NetplayOptions opt)
    {
        _t = t; _core = core; _emuLock = emuLock; Role = role; _opt = opt;
        lock (emuLock) BlockSlowdownReduction(); // every peer must run the same timeline (Nes.Slowdown.cs)
        if (opt.ClockMs != null) _clock = opt.ClockMs;
        else { var sw = Stopwatch.StartNew(); _clock = () => sw.Elapsed.TotalMilliseconds; }
        lock (emuLock) { _fps = core.FrameRate; _layout = core.Input; }
        _wire = opt.WireVersion ?? ProtocolVersion;
        _created = _clock();
        for (int p = 0; p < MaxPlayers; p++) { _log[p] = new InputFrame[Ring]; _used[p] = new InputFrame[Ring]; }
        Array.Fill(_snapFrame, -1);
    }

    double Now => _clock();

    /// <summary>NES "Reduce slowdown" changes the timeline, so it is off for the whole session (other systems have no such option).</summary>
    void BlockSlowdownReduction() { if (_core is Nes nes) nes.ReduceSlowdownBlocked = true; }

    // ------------------------------------------------------------------ creation / handshake
    /// <summary>Host side, non-blocking: listens on <paramref name="t"/>; drive it with <see cref="Service"/> (or use <see cref="Host"/>).</summary>
    public static NetplaySession CreateHost(INetplayTransport t, IConsoleCore core, object emuLock, NetplayOptions opt, Action<string>? status = null)
    {
        ArgumentNullException.ThrowIfNull(core);
        lock (emuLock) if (!core.IsLoaded) throw new NetplayException("Load a ROM first");
        string? bad = SpeedError(opt.SpeedPercent, opt.Hardcore);
        if (bad != null) throw new NetplayException(bad);
        var s = new NetplaySession(t, core, emuLock, NetplayRole.Host, opt) { _status = status, PlayerIndex = 0 };
        s.SpeedPercent = opt.SpeedPercent; s.Pal60 = opt.Pal60; s.AnyHardcore = opt.Hardcore;
        s.PlayerCount = Math.Clamp(opt.Players, 2, MaxPlayers);
        s.MaxRollback = Math.Clamp(opt.MaxRollback, 0, MaxRollbackLimit);
        s._game = HostGame(core, emuLock, opt);
        s._phase = Phase.Lobby;
        s.Say($"Waiting for {s.PlayerCount - 1} player{(s.PlayerCount > 2 ? "s" : "")}… (game is on hold)");
        return s;
    }

    /// <summary>Client side, non-blocking. With <see cref="NetplayOptions.Provider"/> the host's game is found and loaded when the host
    /// announces it (<paramref name="core"/> is only the starting point); without one the host's game must already be loaded.
    /// Drive it with <see cref="Service"/> (or use <see cref="Join"/>).</summary>
    public static NetplaySession CreateJoin(INetplayTransport t, object hostEndpoint, IConsoleCore core, object emuLock, NetplayOptions opt, Action<string>? status = null)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(opt);
        lock (emuLock) if (opt.Provider == null && !core.IsLoaded) throw new NetplayException("Load the same ROM as the host first");
        var s = new NetplaySession(t, core, emuLock, NetplayRole.Client, opt) { _status = status };
        var host = new Peer(hostEndpoint) { Player = 0, LastRecv = s.Now };
        s._peers[hostEndpoint] = host; s._order.Add(host);
        s._phase = Phase.Hello;
        byte caps = (byte)(opt.Provider is { CanReceiveRom: true } ? 1 : 0);
        lock (s._lk)
            s.SendReliable(host, Pack(w =>
            {
                w.Write(MJoin); w.Write((ushort)s._wire); w.Write(opt.PlayerName); w.Write(opt.Hardcore); w.Write(caps);
                w.Write(new byte[Math.Max(0, JoinMinBytes - (int)w.BaseStream.Length)]); // padding: the host's answer is never much larger than this
            }));
        s.AnyHardcore = opt.Hardcore;
        s.Say("Connecting…");
        return s;
    }

    /// <summary>Host side, blocking (run on a worker thread): returns once every player is in and frame 0 can start.</summary>
    public static NetplaySession Host(INetplayTransport t, IConsoleCore core, object emuLock, NetplayOptions opt, Action<string>? status, CancellationToken ct)
    {
        var s = CreateHost(t, core, emuLock, opt, status);
        opt.Created?.Invoke(s);
        return s.WaitStarted(ct);
    }

    /// <summary>Client side, blocking (run on a worker thread).</summary>
    public static NetplaySession Join(INetplayTransport t, object hostEndpoint, IConsoleCore core, object emuLock, NetplayOptions opt, Action<string>? status, CancellationToken ct)
        => CreateJoin(t, hostEndpoint, core, emuLock, opt, status).WaitStarted(ct);

    NetplaySession WaitStarted(CancellationToken ct)
    {
        try
        {
            while (_phase != Phase.Running)
            {
                if (ct.IsCancellationRequested) { Dispose(); ct.ThrowIfCancellationRequested(); }
                if (_phase == Phase.Closed) { FlushEvents(); throw new NetplayException(CloseReason ?? "Connection failed"); }
                _t.WaitReceive(5);
                Service();
            }
        }
        catch (Exception e) when (e is not NetplayException and not OperationCanceledException)
        {
            Dispose();
            throw new NetplayException("Connection failed: " + e.Message);
        }
        if (!_opt.ManualService)
        {
            _service = new Thread(ServiceLoop) { IsBackground = true, Name = "NetplayService" };
            _service.Start();
        }
        return this;
    }

    void ServiceLoop()
    {
        while (!_quit)
        {
            try { _t.WaitReceive(4); Service(); }
            catch (Exception e) { lock (_lk) Close("Network error: " + e.Message, false); FlushEvents(); }
        }
    }

    void Say(string s) { var st = _status; if (st != null) _events.Add(() => st(s)); }

    static byte[] Pack(Action<BinaryWriter> f) { var ms = new MemoryStream(); using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) f(w); return ms.ToArray(); }

    static int AutoDelay(double rttMs, int maxRollback, double frameMs)
    {
        double oneWay = Math.Max(0, rttMs) / 2 / frameMs; // frames
        if (maxRollback == 0) return Math.Clamp((int)Math.Ceiling(oneWay) + 1, 1, MaxDelay); // lockstep: hide the whole latency
        // rollback: hide about half of the latency with delay and roll back the rest, but never leave more than ~3 frames to roll back:
        // re-simulating costs a whole emulated frame per frame (~2-3 ms on this core), so 3-4 frames of rollback plus the new frame
        // still fit in one 16.6 ms frame while 8 do not (see rollbacktest's cost report)
        int d = (int)Math.Ceiling(oneWay * 0.5);
        d = Math.Max(d, (int)Math.Ceiling(oneWay) - Math.Min(3, maxRollback - 2));
        return Math.Clamp(d, 1, MaxDelay);
    }

    void InitLogs()
    {
        for (int p = 0; p < MaxPlayers; p++) { Array.Clear(_log[p]); Array.Clear(_used[p]); _known[p] = Delay - 1; }
        _logsReady = true;
    }

    void DisableCheats()
    {
        if (_cheatsOff) return;
        _cheatsOff = true;
        if (_core is not Nes nes) return; // cheats are NES-only
        foreach (var c in nes.Cheats.Items) { _cheatBackup.Add((c, c.Enabled)); c.Enabled = false; }
        nes.Cheats.Suspended = true; // also stops RAM-search freezes
        nes.Cheats.Changed();
    }

    // host: all players in -> state transfer; all ready -> start
    void HandshakeStep(double now)
    {
        if (Role != NetplayRole.Host) return;
        if (_phase == Phase.Lobby)
        {
            var joined = _order.Where(p => p.Hello).ToList();
            if (joined.Count < PlayerCount - 1) return;
            if (joined.Any(p => p.RttSamples < 4)) return; // let the keepalives measure the ping first
            double rtt = joined.Max(p => p.Rtt);
            Delay = _opt.Delay >= 0 ? Math.Clamp(_opt.Delay, 0, MaxDelay) : AutoDelay(rtt, MaxRollback, FrameMs);
            RttMs = rtt;
            for (int i = 0; i < joined.Count; i++) joined[i].Player = i + 1;
            AnyHardcore = _opt.Hardcore || joined.Any(p => p.Hardcore); // the players who actually start (not ones who left the lobby)
            // anybody else (connected but no Hello yet) is turned away
            foreach (var p in _order.Where(p => !p.Hello).ToList()) { SendReject(p.Ep, "The game has already started"); DropPeer(p); }
            byte[] state; InputConfig cfg = default; bool sprite = false, oam = false; var enhance = Enhancements.Off;
            lock (_emuLock)
            {
                DisableCheats();
                state = _core.SaveState();
                if (_core is Nes nes) { cfg = nes.InputConfig; sprite = nes.Ppu.RemoveSpriteLimit; oam = nes.Ppu.EmulateOamCorruption; }
                if (_core is IEnhancedCore ec) enhance = Enhancements.Applied(ec); // every peer runs the sprite limit and overclock the host actually applies (blocked: no overclock), so the games stay in step
            }
            _startState = state;
            var names = new[] { _opt.PlayerName }.Concat(joined.Select(p => p.Name)).ToArray();
            PeerName = string.Join(", ", joined.Select(p => p.Name));
            foreach (var p in joined)
                SendReliable(p, Pack(w =>
                {
                    w.Write(MWelcome); w.Write((byte)p.Player); w.Write((byte)PlayerCount); w.Write((byte)Delay); w.Write((byte)MaxRollback);
                    w.Write(sprite); w.Write(oam);
                    w.Write((ushort)SpeedPercent); w.Write(Pal60); w.Write(AnyHardcore);
                    w.Write((byte)cfg.Port1); w.Write((byte)cfg.Port2); w.Write((byte)cfg.Expansion); w.Write(cfg.FourScore);
                    enhance.Write(w);
                    w.Write(_opt.RomName); foreach (var n in names) w.Write(n);
                    w.Write(state.Length); w.Write(state);
                }));
            InitLogs();
            _phase = Phase.Transfer;
            Say("Sending the game state…");
        }
        else if (_phase == Phase.Transfer)
        {
            if (!_order.All(p => p.Ready)) return;
            lock (_emuLock) _core.LoadState(_startState!); // every side starts from the same deserialized state
            _startState = null;
            foreach (var p in _order) SendReliable(p, new[] { MStart });
            _phase = Phase.Running;
            foreach (var p in _order) SendPacket(p, now);
        }
    }

    void OnMessage(Peer peer, byte[] msg)
    {
        using var r = new BinaryReader(new MemoryStream(msg), Encoding.UTF8);
        byte type = r.ReadByte();
        switch (type)
        {
            case MJoin when Role == NetplayRole.Host && _phase == Phase.Lobby && !peer.Joined: OnJoin(peer, r, msg.Length, Now); break;
            case MHello when Role == NetplayRole.Host && _phase == Phase.Lobby && peer.Joined && !peer.Hello: OnHello(peer, r); break;
            case MGame when Role == NetplayRole.Client && _phase == Phase.Hello: OnGame(r); break;
            case MRequest when Role == NetplayRole.Host && _phase == Phase.Lobby && peer.Joined && !peer.Hello: OnRequest(peer, r, Now); break;
            case MChunk when Role == NetplayRole.Client && _phase == Phase.Hello: OnChunk(r); break;
            case MWelcome when Role == NetplayRole.Client && _phase == Phase.Hello:
            {
                int index = r.ReadByte(), count = r.ReadByte(), delay = r.ReadByte(), rollback = r.ReadByte();
                bool sprite = r.ReadBoolean(), oam = r.ReadBoolean();
                int speed = r.ReadUInt16(); bool pal60 = r.ReadBoolean(), anyHardcore = r.ReadBoolean();
                var cfg = new InputConfig { Port1 = (PortDevice)r.ReadByte(), Port2 = (PortDevice)r.ReadByte(), Expansion = (ExpansionDevice)r.ReadByte(), FourScore = r.ReadBoolean() };
                var enhance = Enhancements.Read(r);
                // the host is a remote party: everything below indexes arrays or sizes the rollback, so check it
                if (count is < 2 or > MaxPlayers || index < 1 || index >= count || delay > MaxDelay || rollback > MaxRollbackLimit
                    || !Enum.IsDefined(cfg.Port1) || !Enum.IsDefined(cfg.Port2) || !Enum.IsDefined(cfg.Expansion) || speed is < MinSpeed or > MaxSpeed)
                {
                    Close("The host sent an invalid game setup", false);
                    return;
                }
                if (_opt.Hardcore && speed < 100) { Close($"The host's session runs at {speed}%: speeds below 100% are not allowed in RetroAchievements hardcore mode", true); return; }
                PlayerIndex = index; PlayerCount = count; Delay = delay; MaxRollback = rollback;
                SpeedPercent = speed; Pal60 = pal60; AnyHardcore = anyHardcore || _opt.Hardcore;
                r.ReadString(); // ROM name
                var names = new string[PlayerCount];
                for (int i = 0; i < PlayerCount; i++) names[i] = NetplayText.Clean(r.ReadString(), NetplayText.MaxName);
                PeerName = string.Join(", ", names.Where((_, i) => i != PlayerIndex));
                var state = r.ReadBytes(r.ReadInt32());
                lock (_emuLock)
                {
                    DisableCheats();
                    if (_core is Nes nes) { nes.InputConfig = cfg; nes.Ppu.RemoveSpriteLimit = sprite; nes.Ppu.EmulateOamCorruption = oam; }
                    // the host's sprite limit and overclock (EnhancementGate leaves them alone while the session runs); our own colours
                    if (_core is IEnhancedCore ec) ec.Enhancements = enhance with { ColourCorrection = ec.Enhancements.ColourCorrection };
                    // the host's BIOS comes with its state (IBiosCore): this side switches to it, or cannot play when it lacks it
                    try { _core.LoadState(state); }
                    catch (InvalidDataException e)
                    {
                        Close("Cannot start from the host's game: " + e.Message, true);
                        return;
                    }
                }
                InitLogs();
                SendReliable(peer, new[] { MReady });
                _phase = Phase.WaitStart;
                Say("Synchronized, waiting for the other players…");
                break;
            }
            case MReady when Role == NetplayRole.Host: peer.Ready = true; break;
            case MStart when Role == NetplayRole.Client && _phase == Phase.WaitStart:
                _phase = Phase.Running;
                break;
            case MPause:
            {
                int who = r.ReadByte(); bool paused = r.ReadBoolean();
                if (Role == NetplayRole.Host) foreach (var p in _order) if (p != peer) SendReliable(p, msg); // relay
                PeerPaused = paused;
                _events.Add(() => PauseChanged?.Invoke(paused));
                break;
            }
            case MChat:
            {
                r.ReadByte(); string text = NetplayText.Clean(r.ReadString(), NetplayText.MaxLine);
                if (Role == NetplayRole.Host) foreach (var p in _order) if (p != peer) SendReliable(p, msg);
                _events.Add(() => ChatReceived?.Invoke(text));
                break;
            }
            case MSpeed when Role == NetplayRole.Client:
            {
                long at = r.ReadInt64(); int speed = r.ReadUInt16(); bool pal60 = r.ReadBoolean();
                if (speed is < MinSpeed or > MaxSpeed) break;
                _pendingSpeed = (Math.Max(at, _frame), speed, pal60); // arrived late (cannot happen with the host's lead): switch now, pacing only
                ApplyPendingSpeed();
                break;
            }
            case MHash:
            {
                long label = r.ReadInt64(); uint h = r.ReadUInt32();
                if (label > _frame + Ring || label < _frame - 20L * HashInterval) break; // not a frame of this session's recent past: ignore (bounds _peerHashes)
                if (_myHashes.TryGetValue(label, out var mine)) CheckHash(label, mine, h);
                else _peerHashes[(peer.Player, label)] = h;
                break;
            }
        }
    }

    // ------------------------------------------------------------------ datagrams
    void SendReliable(Peer p, byte[] msg)
    {
        int off = 0;
        do
        {
            int n = Math.Min(FragSize, msg.Length - off);
            p.Out.Add(new Frag { Seq = p.NextSeq++, End = off + n == msg.Length, Data = msg.AsSpan(off, n).ToArray() });
            off += n;
        } while (off < msg.Length);
    }

    /// <summary>Sends a refusal three times (once to an address that never joined: <paramref name="copies"/>), short enough that
    /// it is no amplifier.</summary>
    void SendReject(object ep, string reason, int copies = 3)
    {
        var b = Encoding.UTF8.GetBytes(reason.Length > 300 ? reason[..300] : reason);
        var d = new byte[4 + b.Length];
        BitConverter.TryWriteBytes(d, Magic); d[2] = (byte)_wire; d[3] = PReject; b.CopyTo(d, 4);
        for (int i = 0; i < copies; i++) _t.Send(ep, d);
    }

    void SendBye(object ep)
    {
        var d = new byte[4];
        BitConverter.TryWriteBytes(d, Magic); d[2] = (byte)_wire; d[3] = PBye;
        for (int i = 0; i < 3; i++) _t.Send(ep, d);
    }

    void DropPeer(Peer p) { _peers.Remove(p.Ep); _order.Remove(p); }

    double Rto(Peer p) => p.Rtt < 0 ? 250 : Math.Clamp(p.Rtt * 1.5 + 30, 40, 1000);

    bool HasDueFrags(Peer p, double now)
    {
        double rto = Rto(p);
        for (int i = 0; i < p.Out.Count && i < Window; i++) if (now - p.Out[i].SentAt >= rto) return true;
        return false;
    }

    /// <summary>Builds and sends one datagram to <paramref name="p"/>: header, acks, due reliable fragments, game section.</summary>
    void SendPacket(Peer p, double now)
    {
        var b = _pkt;
        int o = 0;
        // host, a peer whose address is not proven yet: at most about three times what it sent (a spoofed source gets nothing big)
        int limit = MaxDatagram;
        if (Role == NetplayRole.Host && !p.Proven)
        {
            long allowance = 3 * p.BytesIn + 1500 - p.BytesOut;
            if (allowance < DataHeaderBytes + 8) return;
            limit = (int)Math.Min(MaxDatagram, allowance);
        }
        void U8(int v) => b[o++] = (byte)v;
        void U16(int v) { BitConverter.TryWriteBytes(b.AsSpan(o), (ushort)v); o += 2; }
        void U32(uint v) { BitConverter.TryWriteBytes(b.AsSpan(o), v); o += 4; }
        void I32(int v) { BitConverter.TryWriteBytes(b.AsSpan(o), v); o += 4; }
        U16(Magic); U8(_wire); U8(PData);
        U32((uint)(long)now);
        U32(p.HaveEcho ? p.EchoStamp : 0); U16((int)Math.Clamp(now - p.EchoAt, 0, 65535)); U8(p.HaveEcho ? 1 : 0);
        U32(p.RecvNext);
        // reliable fragments that are due (first transmission or retransmission), within the window
        int nPos = o++; int nFrag = 0;
        double rto = Rto(p);
        for (int i = 0; i < p.Out.Count && i < Window; i++)
        {
            var f = p.Out[i];
            if (now - f.SentAt < rto) continue;
            if (o + 7 + f.Data.Length > limit && (nFrag > 0 || limit < MaxDatagram)) break;
            U32(f.Seq); U8(f.End ? 1 : 0); U16(f.Data.Length);
            f.Data.CopyTo(b, o); o += f.Data.Length;
            f.SentAt = now; nFrag++;
            if (nFrag == 255) break;
        }
        b[nPos] = (byte)nFrag;
        // game section
        if (_logsReady)
        {
            U8(1);
            I32((int)_frame);
            // acks: the streams I receive from this peer
            int aPos = o++; int nAck = 0;
            for (int pl = 0; pl < PlayerCount; pl++)
            {
                if (pl == PlayerIndex) continue;
                if (Role == NetplayRole.Host && pl != p.Player) continue;
                U8(pl); I32(_known[pl]); nAck++;
            }
            b[aPos] = (byte)nAck;
            // streams: what this peer has not acknowledged yet
            int sPos = o++; int nStr = 0;
            for (int pl = 0; pl < PlayerCount; pl++)
            {
                if (pl == p.Player) continue;
                if (Role == NetplayRole.Client && pl != PlayerIndex) continue;
                int from = Math.Max(p.Knows[pl] + 1, Math.Max(0, _known[pl] - Ring + 64));
                if (from > _known[pl]) continue;
                if (o + 8 + 1 + InputFrame.Size > MaxDatagram) break;
                U8(pl); I32(from);
                int rPos = o++; int nRun = 0;
                int f = from;
                while (f <= _known[pl] && nRun < 255 && o + 1 + InputFrame.Size <= MaxDatagram)
                {
                    var inp = _log[pl][f & RingMask];
                    int run = 1;
                    while (f + run <= _known[pl] && run < 255 && _log[pl][(f + run) & RingMask].Equals(inp)) run++;
                    U8(run); inp.WriteTo(b.AsSpan(o)); o += InputFrame.Size;
                    f += run; nRun++;
                }
                b[rPos] = (byte)nRun; nStr++;
            }
            b[sPos] = (byte)nStr;
        }
        else U8(0);
        _t.Send(p.Ep, b.AsSpan(0, o));
        p.BytesOut += o;
        p.LastSend = now;
        PacketsSent++;
    }

    void Receive(object from, byte[] d, double now)
    {
        if (d.Length < 4 || BitConverter.ToUInt16(d, 0) != Magic) return;
        _peers.TryGetValue(from, out var peer);
        if (d[2] != _wire)
        {
            // once, and only for a datagram at least the size of a data header: a tiny spoofed datagram gets no larger answer
            if (Role == NetplayRole.Host && d.Length >= DataHeaderBytes) SendReject(from, VersionMismatch(_wire, d[2]), 1);
            else if (peer != null) Close(VersionMismatch(d[2], _wire), false);
            return;
        }
        if (d[3] == PReject)
        {
            if (peer == null) return;
            string why = NetplayText.Clean(Encoding.UTF8.GetString(d, 4, Math.Min(d.Length - 4, 600)), NetplayText.MaxLine);
            if (why.Length == 0) why = "no reason given";
            if (Role == NetplayRole.Client) Close(why, false);
            else if (_phase == Phase.Lobby) { DropPeer(peer); Say((peer.Name.Length > 0 ? peer.Name : "A player") + " left: " + why + " - waiting for players…"); } // a joiner without the game, or one who declined it
            return;
        }
        if (d[3] == PBye)
        {
            if (peer == null) return;
            if (Role == NetplayRole.Host && _phase == Phase.Lobby) { DropPeer(peer); Say((peer.Name.Length > 0 ? peer.Name : "A player") + " left - waiting for players…"); return; }
            Close(Role == NetplayRole.Host ? $"{(peer.Name.Length > 0 ? peer.Name : "A player")} disconnected" : "The host ended the game", false);
            return;
        }
        if (d[3] != PData) return;
        if (peer == null)
        {
            if (Role != NetplayRole.Host) return; // clients only talk to the host
            if (_phase != Phase.Lobby) { if (d.Length >= DataHeaderBytes) SendReject(from, "The game has already started", 1); return; }
            if (_order.Count >= MaxLobbyPeers)
            {
                // full of strangers: the oldest one that never proved its address makes room (spoofed joins can't lock the lobby)
                if (_order.FirstOrDefault(p => !p.Proven && !p.Hello) is not { } stale) return;
                DropPeer(stale);
            }
            peer = new Peer(from) { LastRecv = now, Deadline = now + _opt.ConnectTimeoutSeconds * 1000 }; // Join must follow soon
            _peers[from] = peer; _order.Add(peer);
        }
        PacketsReceived++;
        peer.BytesIn += d.Length;
        try { ParseData(peer, d, now); }
        catch (Exception e) when (Role == NetplayRole.Host && _phase == Phase.Lobby)
        {
            // anything a lobby peer's datagram or message makes go wrong (a bad string length, a truncated field, ...) costs that
            // peer its place, never the host its lobby
            if (_peers.ContainsKey(peer.Ep))
            {
                DropPeer(peer);
                Say($"Turned away {(peer.Name.Length > 0 ? peer.Name : "a player")} (malformed message: {e.GetType().Name}) - waiting for players…");
            }
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or IOException or FormatException or InvalidDataException or OverflowException or DecoderFallbackException) { } // malformed: ignore
    }

    void ParseData(Peer peer, byte[] d, double now)
    {
        int o = 4;
        uint stamp = BitConverter.ToUInt32(d, o); o += 4;
        uint echo = BitConverter.ToUInt32(d, o); o += 4;
        int hold = BitConverter.ToUInt16(d, o); o += 2;
        bool hasEcho = d[o++] != 0;
        uint ack = BitConverter.ToUInt32(d, o); o += 4;
        peer.LastRecv = now;
        peer.EchoStamp = stamp; peer.EchoAt = now; peer.HaveEcho = true;
        if (hasEcho)
        {
            double rtt = (uint)(long)now - echo - hold;
            if (rtt >= 0 && rtt < 30000)
            {
                peer.Rtt = peer.Rtt < 0 ? rtt : peer.Rtt * 0.875 + rtt * 0.125;
                peer.RttSamples++;
                RttMs = _order.Where(x => x.Rtt >= 0).Select(x => x.Rtt).DefaultIfEmpty(0).Max();
            }
        }
        // acked fragments (an ack past what was ever sent is a blind guess: ignored)
        if ((int)(ack - peer.NextSeq) <= 0)
            while (peer.Out.Count > 0 && (int)(peer.Out[0].Seq - ack) < 0) peer.Out.RemoveAt(0);
        int nFrag = d[o++];
        for (int i = 0; i < nFrag; i++)
        {
            uint seq = BitConverter.ToUInt32(d, o); o += 4;
            bool end = d[o++] != 0;
            int len = BitConverter.ToUInt16(d, o); o += 2;
            if (o + len > d.Length) return;
            int diff = (int)(seq - peer.RecvNext);
            if (diff == 0)
            {
                Deliver(peer, end, d.AsSpan(o, len));
                if (_phase == Phase.Closed || !_peers.ContainsKey(peer.Ep)) return;
                while (peer.Early.Remove(peer.RecvNext, out var f))
                {
                    Deliver(peer, f.End, f.Data);
                    if (_phase == Phase.Closed || !_peers.ContainsKey(peer.Ep)) return;
                }
            }
            else if (diff > 0 && diff < 4096 && !peer.Early.ContainsKey(seq))
                peer.Early[seq] = new Frag { Seq = seq, End = end, Data = d.AsSpan(o, len).ToArray() };
            o += len;
        }
        if (o >= d.Length || d[o++] == 0 || !_logsReady) return;
        // game section
        long rf = BitConverter.ToInt32(d, o); o += 4;
        if (rf >= peer.RemoteFrame) { peer.RemoteFrame = rf; peer.RemoteFrameAt = now; }
        int nAck = d[o++];
        for (int i = 0; i < nAck; i++)
        {
            int pl = d[o++]; int f = BitConverter.ToInt32(d, o); o += 4;
            if (pl < MaxPlayers && f > peer.Knows[pl]) peer.Knows[pl] = f;
        }
        int nStr = d[o++];
        bool gotNew = false;
        for (int i = 0; i < nStr; i++)
        {
            int pl = d[o++]; int f = BitConverter.ToInt32(d, o); o += 4;
            int nRun = d[o++];
            bool accept = pl < PlayerCount && pl != PlayerIndex && (Role == NetplayRole.Client || pl == peer.Player);
            for (int k = 0; k < nRun; k++)
            {
                int run = d[o++];
                var inp = InputFrame.ReadFrom(d.AsSpan(o, InputFrame.Size)); o += InputFrame.Size;
                for (int j = 0; j < run; j++, f++)
                {
                    if (!accept || f <= _known[pl]) continue;
                    if (f != _known[pl] + 1) { accept = false; continue; } // gap: a later packet will fill it
                    if (f - _frame >= Ring - 64) { accept = false; continue; } // absurdly far ahead
                    AddConfirmed(pl, f, inp);
                    gotNew = true;
                }
            }
        }
        if (gotNew && Role == NetplayRole.Host && PlayerCount > 2) _relay = true;
    }

    bool _relay;

    void Deliver(Peer peer, bool end, ReadOnlySpan<byte> data)
    {
        peer.RecvNext++;
        if (peer.Assembly.Length + data.Length > MaxMessageBytes)
        {
            peer.Assembly.SetLength(0);
            if (Role == NetplayRole.Host && _phase == Phase.Lobby) { SendReject(peer.Ep, "Message too large"); DropPeer(peer); }
            else Close("A player sent an oversized message", false);
            return;
        }
        peer.Assembly.Write(data);
        if (!end) return;
        var msg = peer.Assembly.ToArray();
        peer.Assembly.SetLength(0);
        if (msg.Length > 0) OnMessage(peer, msg);
    }

    /// <summary>
    /// Processes received datagrams, advances the handshake, sends keepalives / retransmissions and checks timeouts.
    /// Real sessions run it on a background thread; with <see cref="NetplayOptions.ManualService"/> the caller does.
    /// </summary>
    public void Service()
    {
        lock (_lk)
        {
            if (_phase == Phase.Closed) { goto done; }
            double now = Now;
            bool any = false;
            while (_phase != Phase.Closed && _t.TryReceive(out var from, out var data)) { Receive(from, data, now); any = true; }
            if (_phase == Phase.Closed) goto done;
            HandshakeStep(now);
            if (_phase == Phase.Closed) goto done;
            TransferStep(now); // Content.cs: patch / game chunks out (host), stall timeout (client)
            if (_phase == Phase.Closed) goto done;
            FinalizeHashes();
            foreach (var p in _order.ToList())
            {
                bool relay = _relay;
                if (relay || now - p.LastSend >= KeepaliveMs || HasDueFrags(p, now))
                {
                    SendPacket(p, now);
                    for (int i = 0; i < 16 && HasDueFrags(p, now); i++) SendPacket(p, now); // bulk (state transfer)
                }
                double silent = (now - p.LastRecv) / 1000;
                if (Role == NetplayRole.Client && _phase == Phase.Hello && p.RttSamples == 0 && silent > _opt.ConnectTimeoutSeconds)
                { Close("No answer from the host - check the address and that the host's UDP port is forwarded", false); break; }
                if (silent > _opt.PeerTimeoutSeconds)
                {
                    if (Role == NetplayRole.Host && _phase == Phase.Lobby) { DropPeer(p); Say("A player timed out - waiting for players…"); continue; }
                    Close(Role == NetplayRole.Host ? $"{(p.Name.Length > 0 ? p.Name : "A player")} is not responding" : "The host is not responding", false);
                    break;
                }
            }
            _relay = false;
            if (any) Monitor.PulseAll(_lk);
        done:;
        }
        FlushEvents();
    }

    void FlushEvents()
    {
        List<Action>? ev = null;
        lock (_lk) { if (_events.Count > 0) { ev = new List<Action>(_events); _events.Clear(); } }
        if (ev != null) foreach (var a in ev) { try { a(); } catch { } }
    }

    // ------------------------------------------------------------------ inputs
    int MinKnown()
    {
        int m = int.MaxValue;
        for (int p = 0; p < PlayerCount; p++) m = Math.Min(m, _known[p]);
        return m;
    }

    void AddConfirmed(int p, int f, in InputFrame inp)
    {
        _log[p][f & RingMask] = inp;
        _known[p] = f;
        if (f <= _usedThrough && !_used[p][f & RingMask].Equals(inp)) _firstWrong = Math.Min(_firstWrong, f);
    }

    InputFrame InputAt(int p, int f) => f <= _known[p] ? _log[p][f & RingMask] : _known[p] >= 0 ? _log[p][_known[p] & RingMask] : default;

    /// <summary>Merged input for frame f with the current knowledge (predictions for missing inputs); records what was used.</summary>
    InputFrame UseInputs(int f)
    {
        Span<InputFrame> pp = stackalloc InputFrame[MaxPlayers];
        for (int p = 0; p < PlayerCount; p++) { pp[p] = InputAt(p, f); _used[p][f & RingMask] = pp[p]; }
        if (f > _usedThrough) _usedThrough = f;
        return _layout.Merge(pp[..PlayerCount]);
    }


    /// <summary>NES: all sides compute this from identical inputs (<see cref="NesInputLayout.Merge(ReadOnlySpan{PortInput})"/>).</summary>
    public static PortInput MergeAll(ReadOnlySpan<PortInput> perPlayer) => NesInputLayout.Merge(perPlayer);

    /// <summary>Two-player merge (host = player 1, client's Pad1 = player 2).</summary>
    public static PortInput Merge(in PortInput host, in PortInput client) => MergeAll(new[] { host, NesInputLayout.ForPlayer(1, client) });

    // ------------------------------------------------------------------ emulation-thread API
    /// <summary>
    /// Call from the emulation thread OUTSIDE the emulation lock (it takes the lock itself to roll back). <paramref name="live"/> is this
    /// frame's sampled local input (it takes effect <see cref="Delay"/> frames later). If a misprediction was detected the state is rolled
    /// back and re-simulated up to the present first. Waits up to <paramref name="waitMs"/> when the rollback window is full.
    /// On Run, <paramref name="merged"/> is what to pass to ApplyInput before running the frame; then call <see cref="EndFrame"/>.
    /// </summary>
    public NetStep BeginFrame(in InputFrame live, out InputFrame merged, int waitMs = 30)
    {
        merged = default;
        BlockSlowdownReduction(); // also covers rollback re-simulation below (Nes.Slowdown.cs)
        Service();
        int resimFrom = -1;
        InputFrame[]? plan = null;
        bool[]? planSnap = null;
        bool snapNew;
        int F;
        lock (_lk)
        {
            if (_phase == Phase.Closed) return NetStep.Closed;
            if (_phase != Phase.Running) return NetStep.Stall;
            F = (int)_frame;
            if (_sampledFor != F)
            {
                _sampledFor = F;
                int at = F + Delay;
                _log[PlayerIndex][at & RingMask] = _layout.ForPlayer(PlayerIndex, live);
                _known[PlayerIndex] = at;
                double now0 = Now;
                foreach (var p in _order) SendPacket(p, now0); // send at once: latency matters
            }
            if (!CanRun(F) && waitMs > 0)
            {
                Monitor.Wait(_lk, waitMs);
                if (_phase == Phase.Closed) return NetStep.Closed;
            }
            if (!CanRun(F))
            {
                StallCount++;
                return NetStep.Stall;
            }
            int conf = MinKnown();
            if (_firstWrong < F)
            {
                resimFrom = _firstWrong;
                int n = F - resimFrom;
                plan = new InputFrame[n]; planSnap = new bool[n];
                for (int i = 0; i < n; i++) { int f = resimFrom + i; plan[i] = UseInputs(f); planSnap[i] = i > 0 && f > conf; }
                foreach (var k in _pendingHash.Keys.Where(k => k > resimFrom).ToList()) _pendingHash.Remove(k); // recomputed below
                Rollbacks++; ResimulatedFrames += n; LastRollbackFrames = n;
                if (n > MaxRollbackFramesSeen) MaxRollbackFramesSeen = n;
            }
            _firstWrong = int.MaxValue;
            RecentRollbackFrames = RecentRollbackFrames * 0.97 + (plan?.Length ?? 0) * 0.03;
            merged = UseInputs(F);
            snapNew = MaxRollback > 0 && F > conf;
            UpdateTimeSync(F);
        }
        lock (_emuLock)
        {
            if (plan != null)
            {
                long t0 = Stopwatch.GetTimestamp();
                int slot = resimFrom % SnapRing;
                if (_snapFrame[slot] != resimFrom) { lock (_lk) Close("Internal error: no snapshot for rollback to frame " + resimFrom, false); FlushEvents(); return NetStep.Closed; }
                var hashes = new List<(long, uint)>();
                var snapRef = _snap[slot];
                _core.LoadStateRaw(new ReadOnlyMemory<byte>(snapRef.GetBuffer(), 0, (int)snapRef.Length), keepAudio: true);
                RunAhead.RunSilently(_core, () =>
                {
                    for (int i = 0; i < plan.Length; i++)
                    {
                        int f = resimFrom + i;
                        if (planSnap![i]) Snapshot(f);
                        _core.ApplyInput(plan[i]);
                        _core.RunFrame();
                        if ((f + 1) % HashInterval == 0) hashes.Add((f + 1, _core.StateHash()));
                    }
                });
                double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                lock (_lk)
                {
                    foreach (var (l, h) in hashes) _pendingHash[l] = h;
                    AvgRollbackMs = AvgRollbackMs == 0 ? ms : AvgRollbackMs * 0.9 + ms * 0.1;
                    if (ms > MaxRollbackMs) MaxRollbackMs = ms;
                }
            }
            if (snapNew) Snapshot(F);
        }
        FlushEvents();
        return NetStep.Run;
    }

    /// <summary>NES hosts: <see cref="BeginFrame(in InputFrame, out InputFrame, int)"/> with the NES's input type.</summary>
    public NetStep BeginFrame(in PortInput live, out PortInput merged, int waitMs = 30)
    {
        var step = BeginFrame(live.ToFrame(), out InputFrame m, waitMs);
        merged = PortInput.FromFrame(m);
        return step;
    }

    bool CanRun(int F) => F - MinKnown() <= MaxRollback;

    void Snapshot(int f)
    {
        int slot = f % SnapRing;
        _core.SaveStateRaw(_snap[slot] ??= new MemoryStream());
        _snapFrame[slot] = f;
    }

    void UpdateTimeSync(int F)
    {
        double now = Now, worst = double.NegativeInfinity;
        foreach (var p in _order)
        {
            if (p.RemoteFrame < 0) continue;
            double est = p.RemoteFrame + (now - p.RemoteFrameAt + Math.Max(0, p.Rtt) / 2) / FrameMs;
            worst = Math.Max(worst, F - est);
        }
        if (double.IsNegativeInfinity(worst)) return;
        FrameAdvantage = FrameAdvantage * 0.95 + worst * 0.05;
        FrameTimeScale = 1 + Math.Clamp((FrameAdvantage - 0.75) * 0.03, 0, 0.08);
    }

    /// <summary>Call under the emulation lock right after running the frame <see cref="BeginFrame(in InputFrame, out InputFrame, int)"/> returned Run for.</summary>
    public void EndFrame()
    {
        uint h = 0;
        bool hash = (_frame + 1) % HashInterval == 0;
        if (hash) h = _core.StateHash();
        lock (_lk)
        {
            _frame++;
            if (hash) _pendingHash[_frame] = h;
            FinalizeHashes();
            ApplyPendingSpeed();
        }
        FlushEvents();
    }

    // ------------------------------------------------------------------ session speed
    /// <summary>Why a session speed cannot be used (out of range, or below 100% with a player in hardcore), or null.</summary>
    public static string? SpeedError(int percent, bool hardcore) =>
        percent is < MinSpeed or > MaxSpeed ? $"Session speed must be {MinSpeed}-{MaxSpeed}%"
        : hardcore && percent < 100 ? "Speeds below 100% are not allowed in RetroAchievements hardcore mode" : null;

    /// <summary>Host: changes the session speed (and the PAL-at-60-Hz choice) for everyone, from a frame a little ahead of every
    /// peer (input delay + rollback window + the ping + half a second). Returns why it was refused, or null.</summary>
    public string? RequestSpeed(int percent, bool pal60)
    {
        lock (_lk)
        {
            if (Role != NetplayRole.Host) return "Only the host can change the session speed";
            if (_phase != Phase.Running) return "The session has not started";
            if (SpeedError(percent, AnyHardcore) is { } e) return AnyHardcore && percent < 100 ? "A player is in RetroAchievements hardcore mode: " + char.ToLowerInvariant(e[0]) + e[1..] : e;
            long ahead = _order.Count == 0 ? 0 : (long)Math.Ceiling(_order.Max(p => p.RemoteFrame + (Now - p.RemoteFrameAt) / FrameMs) - _frame);
            long at = _frame + Math.Max(0, ahead) + Delay + MaxRollback + (long)Math.Ceiling(Math.Max(0, RttMs) / FrameMs) + 30;
            _pendingSpeed = (at, percent, pal60);
            var m = Pack(w => { w.Write(MSpeed); w.Write(at); w.Write((ushort)percent); w.Write(pal60); });
            foreach (var p in _order) SendReliable(p, m);
            return null;
        }
    }

    /// <summary>Under _lk: switches to the announced speed once this side reaches its frame.</summary>
    void ApplyPendingSpeed()
    {
        if (_pendingSpeed is not { } ps || _frame < ps.Frame) return;
        _pendingSpeed = null;
        SpeedPercent = ps.Speed; Pal60 = ps.Pal60; SpeedFrom = _frame;
        _events.Add(() => SpeedChanged?.Invoke(ps.Speed, ps.Pal60));
    }

    /// <summary>
    /// Processes the network and applies a pending rollback without advancing (the state ends at <see cref="Frame"/> with the best
    /// known inputs). Takes the emulation lock. Used by tests to settle both sides at the end.
    /// </summary>
    public void Settle()
    {
        Service();
        int resimFrom; InputFrame[] plan; int conf;
        lock (_lk)
        {
            int F = (int)_frame;
            if (_phase != Phase.Running || _firstWrong >= F) return;
            resimFrom = _firstWrong; conf = MinKnown();
            plan = new InputFrame[F - resimFrom];
            for (int i = 0; i < plan.Length; i++) plan[i] = UseInputs(resimFrom + i);
            foreach (var k in _pendingHash.Keys.Where(k => k > resimFrom).ToList()) _pendingHash.Remove(k);
            _firstWrong = int.MaxValue;
            Rollbacks++; ResimulatedFrames += plan.Length;
        }
        lock (_emuLock)
        {
            var s = _snap[resimFrom % SnapRing];
            _core.LoadStateRaw(new ReadOnlyMemory<byte>(s.GetBuffer(), 0, (int)s.Length), keepAudio: true);
            var hashes = new List<(long, uint)>();
            RunAhead.RunSilently(_core, () =>
            {
                for (int i = 0; i < plan.Length; i++)
                {
                    int f = resimFrom + i;
                    if (i > 0 && f > conf) Snapshot(f);
                    _core.ApplyInput(plan[i]); _core.RunFrame();
                    if ((f + 1) % HashInterval == 0) hashes.Add((f + 1, _core.StateHash()));
                }
            });
            lock (_lk) { foreach (var (l, h) in hashes) _pendingHash[l] = h; FinalizeHashes(); }
        }
        FlushEvents();
    }

    // ------------------------------------------------------------------ desync detection
    void FinalizeHashes()
    {
        if (_pendingHash.Count == 0 || _phase != Phase.Running) return;
        int conf = MinKnown();
        foreach (var label in _pendingHash.Keys.Order().ToList())
        {
            if (label - 1 > conf || label - 1 >= _firstWrong || label > _frame) break;
            uint h = _pendingHash[label];
            _pendingHash.Remove(label);
            _myHashes[label] = h;
            var msg = Pack(w => { w.Write(MHash); w.Write(label); w.Write(h); });
            foreach (var p in _order)
            {
                SendReliable(p, msg);
                if (_peerHashes.Remove((p.Player, label), out var theirs)) CheckHash(label, h, theirs);
            }
            foreach (var k in _myHashes.Keys.Where(k => k < label - 20 * HashInterval).ToList()) _myHashes.Remove(k);
            foreach (var k in _peerHashes.Keys.Where(k => k.Item2 < label - 20 * HashInterval).ToList()) _peerHashes.Remove(k);
        }
    }

    void CheckHash(long frame, uint mine, uint theirs)
    {
        HashesCompared++;
        if (mine == theirs || DesyncFrame >= 0) return;
        DesyncFrame = frame;
        _events.Add(() => Desync?.Invoke(frame));
    }

    public void SendPause(bool paused)
    {
        lock (_lk)
        {
            if (_phase != Phase.Running || paused == _localPaused) return;
            _localPaused = paused;
            var m = new[] { MPause, (byte)PlayerIndex, (byte)(paused ? 1 : 0) };
            foreach (var p in _order) SendReliable(p, m);
        }
    }

    public void SendChat(string text)
    {
        lock (_lk)
        {
            if (_phase != Phase.Running) return;
            var m = Pack(w => { w.Write(MChat); w.Write((byte)PlayerIndex); w.Write(text.Length > 500 ? text[..500] : text); });
            foreach (var p in _order) SendReliable(p, m);
        }
    }

    /// <summary>Hash of the emulation-relevant state (<see cref="Nes.StateHash"/>).</summary>
    public static uint StateHash(Nes nes)
    {
        ArgumentNullException.ThrowIfNull(nes);
        return nes.StateHash();
    }

    // ------------------------------------------------------------------ shutdown
    /// <summary>Under _lk.</summary>
    void Close(string reason, bool sayBye)
    {
        if (_phase == Phase.Closed) return;
        _phase = Phase.Closed;
        CloseReason ??= reason;
        CancelContent(); // Content.cs: a search, question or transfer in progress ends with the session
        _quit = true;
        if (sayBye) foreach (var p in _order) SendBye(p.Ep);
        Monitor.PulseAll(_lk);
        try { _t.Dispose(); } catch { }
        _events.Add(() => Disconnected?.Invoke(reason));
    }

    public void Dispose()
    {
        lock (_lk) Close("Disconnected", true);
        StopResolving(); // Content.cs
        FlushEvents();
        if (_service != null && _service != Thread.CurrentThread) _service.Join(500);
        lock (_emuLock)
        {
            foreach (var (c, en) in _cheatBackup) c.Enabled = en;
            _cheatBackup.Clear();
            if (_cheatsOff && _core is Nes nes) { nes.Cheats.Suspended = false; nes.Cheats.Changed(); }
            _cheatsOff = false;
        }
    }
}
