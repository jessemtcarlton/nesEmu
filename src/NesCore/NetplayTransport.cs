using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace NesCore;

/// <summary>
/// Unreliable datagram transport used by <see cref="NetplaySession"/>. Endpoints are opaque keys compared with Equals
/// (IPEndPoint for UDP, anything for an in-process simulated network). Datagrams may be lost, duplicated or reordered:
/// the session copes with all of that.
/// </summary>
public interface INetplayTransport : IDisposable
{
    void Send(object to, ReadOnlySpan<byte> datagram);
    /// <summary>Non-blocking: the next received datagram, if any.</summary>
    bool TryReceive(out object from, out byte[] datagram);
    /// <summary>Blocks up to <paramref name="ms"/> until a datagram is available; true if one is.</summary>
    bool WaitReceive(int ms);
}

/// <summary>UDP socket transport (IPv4 or IPv6, one socket for every peer). A background thread receives into a queue.</summary>
public sealed class UdpTransport : INetplayTransport
{
    readonly Socket _s;
    readonly ConcurrentQueue<(object, byte[])> _q = new();
    readonly AutoResetEvent _avail = new(false);
    readonly Thread _rx;
    volatile bool _closed;

    public int Port => ((IPEndPoint)_s.LocalEndPoint!).Port;

    /// <summary>Host: bind to <paramref name="port"/> on every IPv4 interface. Client: port 0 (ephemeral) and the family of the host address.</summary>
    public UdpTransport(int port, AddressFamily family = AddressFamily.InterNetwork, bool loopbackOnly = false)
    {
        _s = new Socket(family, SocketType.Dgram, ProtocolType.Udp);
        if (OperatingSystem.IsWindows())
        {
            // Without this an ICMP "port unreachable" (peer not listening yet / gone) makes the next ReceiveFrom throw WSAECONNRESET.
            try { _s.IOControl(unchecked((int)0x9800000C), new byte[] { 0, 0, 0, 0 }, null); } catch { }
        }
        try { _s.ReceiveBufferSize = 1 << 20; _s.SendBufferSize = 1 << 20; } catch { }
        var any = family == AddressFamily.InterNetworkV6 ? (loopbackOnly ? IPAddress.IPv6Loopback : IPAddress.IPv6Any) : (loopbackOnly ? IPAddress.Loopback : IPAddress.Any);
        try { _s.Bind(new IPEndPoint(any, port)); }
        catch (SocketException e) { _s.Dispose(); throw new NetplayException($"Could not open UDP port {port}: {e.Message}"); }
        _rx = new Thread(RxLoop) { IsBackground = true, Name = "NetplayUdpRx" };
        _rx.Start();
    }

    void RxLoop()
    {
        var buf = new byte[65536];
        EndPoint any = _s.AddressFamily == AddressFamily.InterNetworkV6 ? new IPEndPoint(IPAddress.IPv6Any, 0) : new IPEndPoint(IPAddress.Any, 0);
        while (!_closed)
        {
            try
            {
                EndPoint ep = any;
                int n = _s.ReceiveFrom(buf, ref ep);
                if (n <= 0 || _q.Count >= MaxQueued) continue; // a flood (the port is open to the internet) is dropped, not buffered
                _q.Enqueue((ep, buf.AsSpan(0, n).ToArray()));
                _avail.Set();
            }
            catch (SocketException) when (!_closed) { } // ICMP errors etc.: keep listening
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { break; } // closed
        }
        try { _avail.Set(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Datagrams waiting for the session (it drains them every few ms; normal traffic is a handful per frame).</summary>
    const int MaxQueued = 4096;

    public void Send(object to, ReadOnlySpan<byte> datagram)
    {
        if (_closed) return;
        try { _s.SendTo(datagram, SocketFlags.None, (EndPoint)to); } catch (SocketException) { } catch (ObjectDisposedException) { }
    }

    public bool TryReceive(out object from, out byte[] datagram)
    {
        if (_q.TryDequeue(out var e)) { (from, datagram) = e; return true; }
        from = null!; datagram = null!; return false;
    }

    public bool WaitReceive(int ms)
    {
        if (!_q.IsEmpty) return true;
        if (_closed) { Thread.Sleep(Math.Min(ms, 5)); return false; }
        try { _avail.WaitOne(ms); }
        catch (ObjectDisposedException) { return false; } // closed by another thread while waiting
        return !_q.IsEmpty;
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _s.Dispose(); // also ends the receive thread (ReceiveFrom throws)
        _avail.Set();  // wake a waiter, then release the handle (a late waiter sees ObjectDisposedException, handled above)
        _avail.Dispose();
    }
}

/// <summary>Address helpers for the netplay dialogs.</summary>
public static class NetplayAddress
{
    /// <summary>Parses "host", "host:port" or "[v6]:port".</summary>
    public static (string host, int port) Parse(string text)
    {
        text = text.Trim();
        int i = text.LastIndexOf(':');
        if (i > 0 && text.IndexOf(':') == i && int.TryParse(text[(i + 1)..], out int p)) return (text[..i], p);
        if (text.StartsWith('[') && text.Contains("]:") && int.TryParse(text[(text.LastIndexOf(':') + 1)..], out p)) return (text[1..text.IndexOf(']')], p);
        if (text.StartsWith('[') && text.EndsWith(']')) return (text[1..^1], NetplaySession.DefaultPort);
        return (text, NetplaySession.DefaultPort);
    }

    /// <summary>Resolves a host name / literal (IPv4 preferred).</summary>
    public static IPEndPoint Resolve(string host, int port)
    {
        if (IPAddress.TryParse(host, out var ip)) return new IPEndPoint(ip, port);
        try
        {
            var list = Dns.GetHostAddresses(host);
            var a = list.FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork) ?? list.FirstOrDefault();
            if (a == null) throw new NetplayException("Unknown host " + host);
            return new IPEndPoint(a, port);
        }
        catch (SocketException e) { throw new NetplayException($"Unknown host {host}: {e.Message}"); }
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
}
