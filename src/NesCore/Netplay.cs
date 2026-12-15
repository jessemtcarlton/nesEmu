using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NesCore;

public sealed class NetplayException : Exception { public NetplayException(string m) : base(m) { } }

public sealed class NetplayOptions
{
    /// <summary>Host only: input delay in frames (1-8); 0 = automatic from the measured round-trip time.</summary>
    public int Delay;
    public string RomName = "";
    public string PlayerName = "Player";
}

public enum NetplayRole { Host, Client }
/// <summary>Result of <see cref="NetplaySession.BeginFrame"/>: Run = run the frame with the returned input; Stall = remote input not here yet (retry, skip audio); Closed = connection ended.</summary>
public enum NetStep { Run, Stall, Closed }

/// <summary>
/// Two-player deterministic lockstep netplay over any reliable stream (TCP in practice).
///
/// Wire format: every message is [u8 type][u16 payload length][payload]. Handshake: client Hello(version, ROM CRC, name) -> host runs
/// a few Ping/Pong rounds to measure RTT, then Welcome(ok, delay, sprite-limit flag, OAM-corruption flag, InputConfig, ROM name, full save state) or a rejection;
/// client loads the state and answers Ready; host loads its own state too and both start at frame 0. In game each side sends
/// Input(frame+delay, its local PortInput) every frame and a frame runs only once the peer's input for it has arrived. The host's
/// pad is player 1, the client's pad (its sampler's Pad1) is player 2. Every 60 frames both sides exchange a state hash (desync detection).
/// </summary>
public sealed class NetplaySession : IDisposable
{
    public const int ProtocolVersion = 2;
    public const int DefaultPort = 7845;
    public const int HashInterval = 60;
    const byte MHello = 1, MWelcome = 2, MReady = 3, MInput = 4, MPause = 5, MHash = 6, MPing = 7, MPong = 8, MChat = 9, MBye = 10;

    public NetplayRole Role { get; }
    public int Delay { get; private set; }
    public string PeerName { get; private set; } = "";
    /// <summary>Frames completed since the start.</summary>
    public long Frame { get; private set; }
    public double RttMs { get; private set; }
    public bool Closed { get; private set; }
    public string? CloseReason { get; private set; }
    /// <summary>Frame number of the first detected desync, or -1.</summary>
    public long DesyncFrame { get; private set; } = -1;
    public bool PeerPaused { get; private set; }

    public event Action<string>? Disconnected;
    public event Action<long>? Desync;
    public event Action<bool>? PauseChanged;
    public event Action<string>? ChatReceived;

    readonly Stream _s;
    readonly object _wlock = new();
    readonly object _qlock = new();
    readonly Queue<PortInput> _remote = new();
    readonly Queue<PortInput> _localQ = new();
    readonly Dictionary<long, uint> _myHashes = new(), _peerHashes = new();
    readonly List<(Cheat c, bool en)> _cheatBackup = new();
    readonly MemoryStream _hashBuf = new();
    readonly object _emuLock;
    readonly Nes _nes;
    PortInput _curLocal;
    long _sentFor = -1;
    long _stallStart;
    Thread? _rx, _pinger;
    volatile bool _quit;
    public double StallTimeoutSeconds = 20;

    NetplaySession(Stream s, Nes nes, object emuLock, NetplayRole role) { _s = s; _nes = nes; _emuLock = emuLock; Role = role; }

    // ------------------------------------------------------------------ framing
    void Send(byte type, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > 65535) throw new ArgumentException("payload too large");
        lock (_wlock)
        {
            var buf = new byte[3 + payload.Length];
            buf[0] = type; buf[1] = (byte)payload.Length; buf[2] = (byte)(payload.Length >> 8);
            payload.CopyTo(buf.AsSpan(3));
            _s.Write(buf, 0, buf.Length);
            _s.Flush();
        }
    }

    static (byte type, byte[] data) Recv(Stream s)
    {
        Span<byte> h = stackalloc byte[3];
        s.ReadExactly(h);
        var d = new byte[h[1] | h[2] << 8];
        s.ReadExactly(d);
        return (h[0], d);
    }

    static void SendRaw(Stream s, byte type, byte[] payload)
    {
        // used during handshake: payloads may be larger than 64 KB (save state), so use a 32-bit length for MWelcome only
        var buf = new byte[5 + payload.Length];
        buf[0] = type; BitConverter.TryWriteBytes(buf.AsSpan(1), payload.Length); payload.CopyTo(buf, 5);
        s.Write(buf, 0, buf.Length); s.Flush();
    }

    static (byte type, byte[] data) RecvRaw(Stream s)
    {
        Span<byte> h = stackalloc byte[5];
        s.ReadExactly(h);
        int len = BitConverter.ToInt32(h[1..]);
        if (len < 0 || len > 64 * 1024 * 1024) throw new InvalidDataException("bad message");
        var d = new byte[len];
        s.ReadExactly(d);
        return (h[0], d);
    }

    // The handshake uses the 32-bit-length framing (SendRaw/RecvRaw); the game phase uses the compact 16-bit framing.

    // ------------------------------------------------------------------ handshake
    static byte[] Pack(Action<BinaryWriter> f) { var ms = new MemoryStream(); using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) f(w); return ms.ToArray(); }

    /// <summary>Host side. Blocks until the client is ready (run on a worker thread). Throws NetplayException on rejection / failure.</summary>
    public static NetplaySession AcceptClient(Stream s, Nes nes, object emuLock, NetplayOptions opt)
    {
        try
        {
            var (t, d) = RecvRaw(s);
            if (t != MHello) throw new NetplayException("Peer is not a netplay client");
            var r = new BinaryReader(new MemoryStream(d), Encoding.UTF8);
            int ver = r.ReadUInt16(); uint crc = r.ReadUInt32(); string name = r.ReadString();
            uint myCrc; lock (emuLock) myCrc = nes.Cart!.Crc;
            string? err = ver != ProtocolVersion ? $"Protocol version mismatch (host {ProtocolVersion}, you {ver})"
                : crc != myCrc ? $"ROM mismatch: the host is playing \"{opt.RomName}\" (CRC {myCrc:X8}); your ROM has CRC {crc:X8}. Load the same ROM file." : null;
            if (err != null)
            {
                SendRaw(s, MWelcome, Pack(w => { w.Write(false); w.Write(err); }));
                throw new NetplayException("Rejected client: " + err);
            }
            // RTT measurement
            var rtts = new List<double>();
            for (int i = 0; i < 6; i++)
            {
                long t0 = Stopwatch.GetTimestamp();
                SendRaw(s, MPing, Array.Empty<byte>());
                var (pt, _) = RecvRaw(s);
                if (pt != MPong) throw new NetplayException("Handshake failed (expected pong)");
                rtts.Add((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
            }
            rtts.Sort();
            double rtt = rtts[rtts.Count / 2];
            int delay = opt.Delay > 0 ? Math.Clamp(opt.Delay, 1, 8) : Math.Clamp((int)Math.Ceiling(rtt / 2 / 16.7) + 1, 1, 8);

            var ses = new NetplaySession(s, nes, emuLock, NetplayRole.Host) { Delay = delay, PeerName = name, RttMs = rtt };
            byte[] state; InputConfig cfg; bool sprite, oam;
            lock (emuLock)
            {
                ses.DisableCheats();
                state = nes.SaveState(); cfg = nes.InputConfig; sprite = nes.Ppu.RemoveSpriteLimit; oam = nes.Ppu.EmulateOamCorruption;
            }
            SendRaw(s, MWelcome, Pack(w =>
            {
                w.Write(true); w.Write((byte)delay); w.Write(sprite); w.Write(oam);
                w.Write((byte)cfg.Port1); w.Write((byte)cfg.Port2); w.Write((byte)cfg.Expansion); w.Write(cfg.FourScore);
                w.Write(opt.PlayerName); w.Write(opt.RomName); w.Write(state.Length); w.Write(state);
            }));
            var (rt, _) = RecvRaw(s);
            if (rt != MReady) throw new NetplayException("Client failed to load the state");
            lock (emuLock) nes.LoadState(state);
            ses.Start();
            return ses;
        }
        catch (Exception e) when (e is not NetplayException)
        {
            throw new NetplayException("Connection failed: " + e.Message);
        }
    }

    /// <summary>Client side: the same ROM must already be loaded. Blocks until the game can start.</summary>
    public static NetplaySession Join(Stream s, Nes nes, object emuLock, NetplayOptions opt)
    {
        try
        {
            uint crc; lock (emuLock) crc = nes.Cart!.Crc;
            SendRaw(s, MHello, Pack(w => { w.Write((ushort)ProtocolVersion); w.Write(crc); w.Write(opt.PlayerName); }));
            while (true)
            {
                var (t, d) = RecvRaw(s);
                if (t == MPing) { SendRaw(s, MPong, Array.Empty<byte>()); continue; }
                if (t != MWelcome) throw new NetplayException("Unexpected message from host");
                var r = new BinaryReader(new MemoryStream(d), Encoding.UTF8);
                if (!r.ReadBoolean()) throw new NetplayException(r.ReadString());
                int delay = r.ReadByte(); bool sprite = r.ReadBoolean(), oam = r.ReadBoolean();
                var cfg = new InputConfig { Port1 = (PortDevice)r.ReadByte(), Port2 = (PortDevice)r.ReadByte(), Expansion = (ExpansionDevice)r.ReadByte(), FourScore = r.ReadBoolean() };
                string host = r.ReadString(); r.ReadString();
                var state = r.ReadBytes(r.ReadInt32());
                var ses = new NetplaySession(s, nes, emuLock, NetplayRole.Client) { Delay = delay, PeerName = host };
                lock (emuLock)
                {
                    ses.DisableCheats();
                    nes.InputConfig = cfg; nes.Ppu.RemoveSpriteLimit = sprite; nes.Ppu.EmulateOamCorruption = oam;
                    nes.LoadState(state);
                }
                SendRaw(s, MReady, Array.Empty<byte>());
                ses.Start();
                return ses;
            }
        }
        catch (Exception e) when (e is not NetplayException)
        {
            throw new NetplayException("Connection failed: " + e.Message);
        }
    }

    void DisableCheats()
    {
        foreach (var c in _nes.Cheats.Items) { _cheatBackup.Add((c, c.Enabled)); c.Enabled = false; }
        _nes.Cheats.Suspended = true; // also stops RAM-search freezes
        _nes.Cheats.Changed();
    }

    void Start()
    {
        for (int i = 0; i < Delay; i++) { _remote.Enqueue(default); _localQ.Enqueue(default); }
        _rx = new Thread(RxLoop) { IsBackground = true, Name = "NetplayRx" };
        _rx.Start();
        _pinger = new Thread(PingLoop) { IsBackground = true, Name = "NetplayPing" };
        _pinger.Start();
    }

    // ------------------------------------------------------------------ in-game receive
    void RxLoop()
    {
        try
        {
            while (!_quit)
            {
                var (t, d) = Recv(_s);
                switch (t)
                {
                    case MInput:
                        lock (_qlock) { _remote.Enqueue(PortInput.ReadFrom(d.AsSpan(8))); Monitor.PulseAll(_qlock); }
                        break;
                    case MPause:
                        PeerPaused = d[0] != 0; PauseChanged?.Invoke(PeerPaused);
                        break;
                    case MHash:
                    {
                        long f = BitConverter.ToInt64(d); uint h = BitConverter.ToUInt32(d, 8);
                        lock (_qlock)
                        {
                            if (_myHashes.TryGetValue(f, out var mine)) { _myHashes.Remove(f); CheckHash(f, mine, h); }
                            else _peerHashes[f] = h;
                        }
                        break;
                    }
                    case MPing: Send(MPong, d); break;
                    case MPong:
                        if (d.Length == 8) RttMs = (Stopwatch.GetTimestamp() - BitConverter.ToInt64(d)) * 1000.0 / Stopwatch.Frequency;
                        break;
                    case MChat: ChatReceived?.Invoke(Encoding.UTF8.GetString(d)); break;
                    case MBye: Close("Peer disconnected"); return;
                }
            }
        }
        catch (Exception e) { Close(_quit ? "Disconnected" : "Connection lost: " + e.Message); }
    }

    void PingLoop()
    {
        try
        {
            while (!_quit)
            {
                Send(MPing, BitConverter.GetBytes(Stopwatch.GetTimestamp()));
                for (int i = 0; i < 10 && !_quit; i++) Thread.Sleep(100);
            }
        }
        catch { }
    }

    void CheckHash(long frame, uint mine, uint theirs)
    {
        if (mine == theirs || DesyncFrame >= 0) return;
        DesyncFrame = frame;
        Desync?.Invoke(frame);
    }

    // ------------------------------------------------------------------ emulation-thread API
    /// <summary>
    /// Call from the emulation thread OUTSIDE the emulation lock. <paramref name="live"/> is this frame's sampled local input (it takes effect
    /// <see cref="Delay"/> frames later). Waits up to <paramref name="waitMs"/> for the peer's input. On Run, <paramref name="merged"/> is what to pass to ApplyInput.
    /// </summary>
    public NetStep BeginFrame(in PortInput live, out PortInput merged, int waitMs = 30)
    {
        merged = default;
        if (Closed) return NetStep.Closed;
        if (_sentFor != Frame)
        {
            _localQ.Enqueue(live);
            var m = new byte[8 + PortInput.Size];
            BitConverter.TryWriteBytes(m, Frame + Delay);
            live.WriteTo(m.AsSpan(8));
            try { Send(MInput, m); } catch (Exception e) { Close("Connection lost: " + e.Message); return NetStep.Closed; }
            _curLocal = _localQ.Dequeue();
            _sentFor = Frame;
            _stallStart = 0;
        }
        PortInput rem;
        lock (_qlock)
        {
            if (_remote.Count == 0 && !Closed) Monitor.Wait(_qlock, waitMs);
            if (_remote.Count == 0)
            {
                if (Closed) return NetStep.Closed;
                long now = Stopwatch.GetTimestamp();
                if (_stallStart == 0) _stallStart = now;
                else if ((now - _stallStart) / (double)Stopwatch.Frequency > StallTimeoutSeconds) { Close("Peer not responding"); return NetStep.Closed; }
                return NetStep.Stall;
            }
            rem = _remote.Dequeue();
        }
        _stallStart = 0;
        merged = Role == NetplayRole.Host ? Merge(_curLocal, rem) : Merge(rem, _curLocal);
        return NetStep.Run;
    }

    /// <summary>Call under the emulation lock right after RunFrame.</summary>
    public void EndFrame()
    {
        Frame++;
        if (Frame % HashInterval != 0) return;
        uint h = StateHash(_nes);
        long f = Frame;
        try { Send(MHash, Pack(w => { w.Write(f); w.Write(h); })); } catch { return; }
        lock (_qlock)
        {
            if (_peerHashes.TryGetValue(f, out var theirs)) { _peerHashes.Remove(f); CheckHash(f, h, theirs); }
            else _myHashes[f] = h;
        }
    }

    /// <summary>Both sides compute this from identical inputs: host pad = player 1, client's Pad1 = player 2; every other device comes from the host.</summary>
    public static PortInput Merge(in PortInput host, in PortInput client)
    {
        var p = host;
        p.Pad2 = client.Pad1;
        p.Turbo = (byte)((host.Turbo & 0xF3) | ((client.Turbo & 3) << 2));
        return p;
    }

    public void SendPause(bool paused) { try { Send(MPause, new[] { (byte)(paused ? 1 : 0) }); } catch { } }
    public void SendChat(string text) { try { Send(MChat, Encoding.UTF8.GetBytes(text.Length > 500 ? text[..500] : text)); } catch { } }

    /// <summary>Hash of the emulation-relevant state (excludes audio output filters, which depend on the host's sample rate).</summary>
    public static uint StateHash(Nes nes)
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        void L(long v) { for (int i = 0; i < 8; i++) B((byte)(v >> (i * 8))); }
        L(nes.Cpu.PC); B(nes.Cpu.A); B(nes.Cpu.X); B(nes.Cpu.Y); B(nes.Cpu.SP); B(nes.Cpu.P);
        L(nes.CycleCount); L(nes.MasterClock);
        var ppu = nes.Ppu;
        L(ppu.FrameCount); L(ppu.Scanline); L(ppu.Dot); B(ppu.Ctrl); B(ppu.Mask); B(ppu.Status); L(ppu.V); L(ppu.T); B(ppu.FineX); B(ppu.OamAddr);
        foreach (var b in nes.Ram) B(b);
        foreach (var b in ppu.Oam) B(b);
        foreach (var b in ppu.PaletteRam) B(b);
        for (int a = 0; a < 0x4000; a++) B(ppu.PeekVram((ushort)a));
        foreach (var b in nes.Mapper.SaveRam) B(b);
        return h;
    }

    // ------------------------------------------------------------------ shutdown
    void Close(string reason)
    {
        bool first;
        lock (_qlock) { first = !Closed; Closed = true; CloseReason ??= reason; Monitor.PulseAll(_qlock); }
        if (!first) return;
        _quit = true;
        try { _s.Dispose(); } catch { }
        Disconnected?.Invoke(reason);
    }

    public void Dispose()
    {
        if (!Closed) { try { Send(MBye, Array.Empty<byte>()); } catch { } }
        Close("Disconnected");
        lock (_emuLock)
        {
            foreach (var (c, en) in _cheatBackup) c.Enabled = en;
            _cheatBackup.Clear();
            _nes.Cheats.Suspended = false;
            _nes.Cheats.Changed();
        }
    }
}

/// <summary>TCP helpers (Nagle off, keep-alive on).</summary>
public sealed class NetplayListener : IDisposable
{
    readonly TcpListener _l;
    public int Port { get; }
    public NetplayListener(int port) { _l = new TcpListener(IPAddress.Any, port); _l.Start(1); Port = ((IPEndPoint)_l.LocalEndpoint).Port; }

    public async Task<Stream> AcceptAsync(CancellationToken ct)
    {
        var c = await _l.AcceptTcpClientAsync(ct).ConfigureAwait(false);
        return Tune(c);
    }

    public static Stream Tune(TcpClient c)
    {
        c.NoDelay = true;
        c.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        return c.GetStream();
    }

    public static async Task<Stream> ConnectAsync(string host, int port, int timeoutMs = 8000)
    {
        var c = new TcpClient();
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await c.ConnectAsync(host, port, cts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { c.Dispose(); throw new NetplayException("Connection timed out"); }
        catch (Exception e) { c.Dispose(); throw new NetplayException("Could not connect: " + e.Message); }
        return Tune(c);
    }

    /// <summary>Parses "host", "host:port" or "[v6]:port".</summary>
    public static (string host, int port) ParseAddress(string text)
    {
        text = text.Trim();
        int i = text.LastIndexOf(':');
        if (i > 0 && text.IndexOf(':') == i && int.TryParse(text[(i + 1)..], out int p)) return (text[..i], p);
        if (text.StartsWith('[') && text.Contains("]:") && int.TryParse(text[(text.LastIndexOf(':') + 1)..], out p)) return (text[1..text.IndexOf(']')], p);
        return (text, NetplaySession.DefaultPort);
    }

    /// <summary>This machine's IPv4 addresses (LAN), for the host dialog.</summary>
    public static List<string> LocalAddresses()
    {
        var res = new List<string>();
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork) res.Add(ua.Address.ToString());
            }
        }
        catch { }
        return res;
    }

    public void Dispose() { try { _l.Stop(); } catch { } }
}
