using System.Text;
using NesCore;

/// <summary>
/// A hand-made netplay peer on a <see cref="SimNet"/> address, for hostile-input tests: it writes datagrams and reliable messages
/// byte by byte (any version, sequence number, ack or payload), reads what the other side sends back (reliable messages in order),
/// and counts the bytes it received, so a test can measure what a host sends to an address that never answers properly.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "owns only a MemoryStream, which holds no OS resource")]
sealed class NetplayRaw
{
    public const ushort Magic = 0x4E52;
    public const byte MHello = 1, MJoin = 9, MGame = 10, MRequest = 11, MChunk = 12;
    readonly SimNet _net;
    public readonly int Me;
    public int To;
    public uint Seq;
    public long BytesIn, PacketsIn;
    public readonly List<byte[]> Msgs = new();
    public readonly List<string> Rejects = new();
    readonly MemoryStream _asm = new();
    uint _recvNext;
    uint _lastStamp; bool _haveStamp;
    public int Version = NetplaySession.ProtocolVersion;

    public NetplayRaw(SimNet net, int me, int to) { _net = net; Me = me; To = to; }

    /// <summary>Next reliable sequence number this peer expects (what it acks).</summary>
    public uint RecvNext => _recvNext;

    /// <summary>One data datagram carrying <paramref name="msgs"/> as single-fragment reliable messages (next sequence numbers).</summary>
    public void Send(uint ack, params byte[][] msgs) => SendRaw(Datagram(ack, msgs));

    public byte[] Datagram(uint ack, params byte[][] msgs)
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write(Magic); w.Write((byte)Version); w.Write((byte)0);
            w.Write((uint)_net.Now); w.Write(_haveStamp ? _lastStamp : 0u); w.Write((ushort)0); w.Write((byte)(_haveStamp ? 1 : 0));
            w.Write(ack);
            w.Write((byte)msgs.Length);
            foreach (var m in msgs) { w.Write(Seq++); w.Write((byte)1); w.Write((ushort)m.Length); w.Write(m); }
            w.Write((byte)0);
        }
        return ms.ToArray();
    }

    public void SendRaw(byte[] d) => _net.Send(Me, To, d);

    public void SendReject(string why)
    {
        var b = Encoding.UTF8.GetBytes(why);
        var d = new byte[4 + b.Length];
        BitConverter.TryWriteBytes(d, Magic); d[2] = (byte)Version; d[3] = 1; b.CopyTo(d, 4);
        SendRaw(d);
    }

    /// <summary>Takes everything addressed to this peer; with <paramref name="echo"/> answers each data datagram with a keepalive
    /// (echoing its time stamp and acking what arrived), as a live but otherwise silent peer would.</summary>
    public void Drain(bool echo = false)
    {
        while (_net.TryReceive(Me, out int from, out var d))
        {
            if (from != To) continue;
            BytesIn += d.Length; PacketsIn++;
            if (d.Length >= 4 && d[3] == 1) { Rejects.Add(Encoding.UTF8.GetString(d, 4, d.Length - 4)); continue; }
            if (d.Length < 21 || d[3] != 0) continue;
            _lastStamp = BitConverter.ToUInt32(d, 4); _haveStamp = true;
            Parse(d);
            if (echo) Send(_recvNext);
        }
    }

    void Parse(byte[] d)
    {
        int o = 4 + 4 + 4 + 2 + 1 + 4;
        int n = d[o++];
        for (int i = 0; i < n && o + 7 <= d.Length; i++)
        {
            uint seq = BitConverter.ToUInt32(d, o); o += 4; bool end = d[o++] != 0; int len = BitConverter.ToUInt16(d, o); o += 2;
            if (o + len > d.Length) return;
            if (seq == _recvNext) { _recvNext++; _asm.Write(d, o, len); if (end) { Msgs.Add(_asm.ToArray()); _asm.SetLength(0); } }
            o += len;
        }
    }

    /// <summary>A Join message as the client writes it: version, name, hardcore, capabilities, padded to the size the host wants.</summary>
    public static byte[] Join(string name, byte caps, int version = NetplaySession.ProtocolVersion, bool pad = true)
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write(MJoin); w.Write((ushort)version); w.Write(name); w.Write(false); w.Write(caps);
            if (pad) w.Write(new byte[Math.Max(0, 1200 - (int)ms.Length)]);
        }
        return ms.ToArray();
    }

    /// <summary>The cookie of the host's Game message, once it arrived.</summary>
    public ulong? Cookie => Msgs.FirstOrDefault(m => m.Length > 9 && m[0] == MGame) is { } g ? BitConverter.ToUInt64(g, 1) : null;

    public static byte[] Request(ulong cookie, byte kind)
    {
        var b = new byte[10];
        b[0] = MRequest; BitConverter.TryWriteBytes(b.AsSpan(1), cookie); b[9] = kind;
        return b;
    }
}

/// <summary>Counts what a session sends to each address (amplification checks).</summary>
sealed class CountingTransport : INetplayTransport
{
    readonly INetplayTransport _in;
    public readonly Dictionary<object, long> BytesTo = new();
    public CountingTransport(INetplayTransport inner) { _in = inner; }
    public void Send(object to, ReadOnlySpan<byte> datagram) { lock (BytesTo) BytesTo[to] = BytesTo.GetValueOrDefault(to) + datagram.Length; _in.Send(to, datagram); }
    public bool TryReceive(out object from, out byte[] datagram) => _in.TryReceive(out from, out datagram);
    public bool WaitReceive(int ms) => _in.WaitReceive(ms);
    public void Dispose() => _in.Dispose();
    public long To(object ep) { lock (BytesTo) return BytesTo.GetValueOrDefault(ep); }
}
