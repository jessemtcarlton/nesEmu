using System.Net;
using System.Net.Sockets;

namespace NesEmu.DebugServer;

/// <summary>
/// A TCP listener on the loopback address only (127.0.0.1: nothing on another machine can connect), one client at a time: a second
/// client is refused while one is connected. Each client runs on its own background thread. The DAP and GDB servers are both one.
/// </summary>
public sealed class LoopbackServer : IDisposable
{
    readonly TcpListener _listener;
    readonly Func<Stream, IDisposable> _start;
    readonly Action<IDisposable> _run;
    readonly Thread _accept;
    readonly object _lock = new();
    IDisposable? _client;
    TcpClient? _tcp;
    volatile bool _stopped;

    /// <param name="port">The port (0: any free one, see <see cref="Port"/>).</param>
    /// <param name="start">Makes the session for a connection's stream.</param>
    /// <param name="run">Runs a session until the client leaves (on the client's thread).</param>
    /// <param name="name">For the threads' names.</param>
    public LoopbackServer(int port, Func<Stream, IDisposable> start, Action<IDisposable> run, string name)
    {
        _start = start;
        _run = run;
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        Name = name;
        _accept = new Thread(AcceptLoop) { IsBackground = true, Name = name + " accept" };
        _accept.Start();
    }

    /// <summary>The port it listens on.</summary>
    public int Port { get; }

    /// <summary>"DAP" or "GDB".</summary>
    public string Name { get; }

    /// <summary>True while a client is connected.</summary>
    public bool Connected { get { lock (_lock) return _client != null; } }

    void AcceptLoop()
    {
        while (!_stopped)
        {
            TcpClient tcp;
            try { tcp = _listener.AcceptTcpClient(); }
            catch (SocketException) { return; } // stopped
            catch (ObjectDisposedException) { return; }
            lock (_lock)
            {
                if (_client != null || _stopped)
                {
                    tcp.Dispose(); // one IDE at a time
                    continue;
                }
                tcp.NoDelay = true;
                _tcp = tcp;
                _client = _start(tcp.GetStream());
            }
            var client = _client;
            var t = new Thread(() =>
            {
                try { _run(client); }
                finally
                {
                    lock (_lock)
                    {
                        client.Dispose();
                        _tcp?.Dispose();
                        _tcp = null;
                        _client = null;
                    }
                }
            }) { IsBackground = true, Name = Name + " client" };
            t.Start();
        }
    }

    /// <summary>Stops listening and ends the connected session (its debugger is given back).</summary>
    public void Dispose()
    {
        _stopped = true;
        _listener.Stop();
        lock (_lock)
        {
            _client?.Dispose();
            _tcp?.Dispose();
        }
        _accept.Join(2000);
    }
}
