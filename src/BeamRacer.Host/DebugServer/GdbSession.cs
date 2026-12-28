using System.Globalization;
using System.Text;
using NesCore.Inspect.Cpu;

namespace NesEmu.DebugServer;

/// <summary>
/// One client of the GDB remote serial protocol (our own implementation of the protocol as the GDB manual's "Remote Protocol"
/// appendix gives it): packets "$data#cs" with their acknowledgements (and no-ack mode), the interrupt byte, the target description
/// (qXfer:features), registers (g, G, p, P), memory (m, M, X), breakpoints and watchpoints (Z0-Z4, z0-z4), continue and step (c, s,
/// vCont), stop replies, detach and monitor commands (qRcmd). It serves one processor of the console at a time: the first one GDB has
/// an architecture for (the GBA's ARM7TDMI, the Mega Drive's 68000, a Z80), else the main one; "monitor cpu n" picks another.
/// </summary>
public sealed class GdbSession : IDisposable
{
    readonly IDebugHost _host;
    readonly Stream _s;
    readonly object _write = new();
    readonly object _gate = new();
    readonly Dictionary<(char Type, long Address, long Kind), TargetBreakpoint> _bps = [];
    DebugTarget? _target;
    long _gameKey = long.MinValue;
    int _cpu;
    GdbArch? _arch;
    bool _noAck, _running, _closed;
    int _lastStop;
    byte[] _lastPacket = [];
    volatile bool _quit;
    int _nextId = 1;

    public GdbSession(IDebugHost host, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _s = stream;
    }

    /// <summary>The largest packet accepted (GDB sends at most the PacketSize we announce).</summary>
    public const int MaxPacket = 0x4000;

    /// <summary>Serves the client until it leaves. Blocks.</summary>
    public void Run()
    {
        var watch = new Thread(WatchLoop) { IsBackground = true, Name = "GDB watch" };
        watch.Start();
        try
        {
            var packet = new List<byte>();
            while (!_quit)
            {
                int b;
                try { b = _s.ReadByte(); }
                catch (IOException) { break; }
                catch (ObjectDisposedException) { break; }
                if (b < 0) break;
                if (b == '+') continue;
                if (b == '-') { Raw(_lastPacket); continue; }
                if (b == 0x03) { lock (_gate) _target?.Pause(); continue; } // Ctrl-C from GDB
                if (b != '$') continue;
                packet.Clear();
                bool ok = ReadPacket(packet, out bool good);
                if (!ok) break;
                if (!_noAck) Raw(good ? "+"u8.ToArray() : "-"u8.ToArray());
                if (!good) continue;
                Handle(Unescape(packet));
            }
        }
        finally { Close(); }
    }

    bool ReadPacket(List<byte> packet, out bool good)
    {
        good = false;
        int sum = 0;
        while (true)
        {
            int b = _s.ReadByte();
            if (b < 0) return false;
            if (b == '#') break;
            if (packet.Count >= MaxPacket) return false; // a client that ignores PacketSize
            packet.Add((byte)b);
            sum = (sum + b) & 0xFF;
        }
        int h = _s.ReadByte(), l = _s.ReadByte();
        if (h < 0 || l < 0) return false;
        good = int.TryParse($"{(char)h}{(char)l}", NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cs) && cs == sum;
        return true;
    }

    /// <summary>The binary escape: '}' then the byte xor 0x20. (Run-length encoding is only ever sent to GDB, never by it.)</summary>
    static byte[] Unescape(List<byte> p)
    {
        var o = new List<byte>(p.Count);
        for (int i = 0; i < p.Count; i++)
        {
            if (p[i] == '}' && i + 1 < p.Count) { o.Add((byte)(p[++i] ^ 0x20)); continue; }
            o.Add(p[i]);
        }
        return [.. o];
    }

    /// <summary>Checksum of a packet's data: the sum of its bytes, modulo 256.</summary>
    public static byte Checksum(ReadOnlySpan<byte> data)
    {
        int sum = 0;
        foreach (var b in data) sum += b;
        return (byte)sum;
    }

    /// <summary>"$data#cs" for <paramref name="data"/>, escaping '#', '$', '}' and '*'.</summary>
    public static byte[] Frame(string data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var body = new List<byte>();
        foreach (byte b in Encoding.Latin1.GetBytes(data))
        {
            if (b is (byte)'#' or (byte)'$' or (byte)'}' or (byte)'*') { body.Add((byte)'}'); body.Add((byte)(b ^ 0x20)); }
            else body.Add(b);
        }
        var cs = Checksum(body.ToArray());
        var o = new List<byte> { (byte)'$' };
        o.AddRange(body);
        o.Add((byte)'#');
        o.AddRange(Encoding.ASCII.GetBytes(cs.ToString("x2", CultureInfo.InvariantCulture)));
        return [.. o];
    }

    void Raw(byte[] bytes)
    {
        lock (_write)
        {
            try { _s.Write(bytes); _s.Flush(); }
            catch (IOException) { _quit = true; }
            catch (ObjectDisposedException) { _quit = true; }
        }
    }

    void Send(string data)
    {
        var f = Frame(data);
        lock (_write) _lastPacket = f;
        Raw(f);
    }

    public void Close()
    {
        _quit = true;
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            var t = _target;
            _target = null;
            if (t != null)
            {
                lock (t.Lock) foreach (var b in _bps.Values) t.Remove(b);
                _bps.Clear();
                if (t.Broken) t.Continue();
                t.Release();
            }
        }
        _s.Dispose();
    }

    public void Dispose() => Close();

    // ---------------------------------------------------------------- the target

    DebugTarget? Target()
    {
        if (_target is { Alive: true } t && _host.GameKey == _gameKey) return t;
        var old = _target;
        _target = null;
        _bps.Clear();
        old?.Release();
        _gameKey = _host.GameKey;
        _target = _host.Acquire(out _);
        if (_target == null) return null;
        _cpu = 0;
        for (int i = 0; i < _target.Cpus.Count; i++)
            if (GdbArch.For(_target.Cpus[i]).GdbKnows) { _cpu = i; break; }
        _arch = GdbArch.For(_target.Cpus[_cpu]);
        _lastStop = _target.StopCount;
        return _target;
    }

    void WatchLoop()
    {
        while (!_quit)
        {
            Thread.Sleep(10);
            string? reply = null;
            lock (_gate)
            {
                if (_closed) return;
                if (_host.Refusal != null) { _quit = true; break; }
                if (_running && _target is { } t && t.Broken && t.StopCount != _lastStop)
                {
                    _running = false;
                    _lastStop = t.StopCount;
                    reply = StopReply(t);
                }
            }
            if (reply != null) Send(reply);
        }
    }

    string StopReply(DebugTarget t)
    {
        lock (t.Lock)
        {
            var sb = new StringBuilder();
            bool pause = t.StopCause == StopCause.Pause;
            sb.Append(pause ? "T02" : "T05").Append("thread:").Append((_cpu + 1).ToString("x2", CultureInfo.InvariantCulture)).Append(';');
            if (t.StopCause == StopCause.Breakpoint) sb.Append("swbreak:;");
            else if (t.StopCause == StopCause.Data && t.StoppedBreakpoint is { } b)
                sb.Append(b.Both ? "awatch:" : b.Kind == CpuBreakKind.Read ? "rwatch:" : "watch:").Append(b.Start.ToString("x", CultureInfo.InvariantCulture)).Append(';');
            return sb.ToString();
        }
    }

    // ---------------------------------------------------------------- packets

    void Handle(byte[] raw)
    {
        string p = Encoding.Latin1.GetString(raw);
        string? reply;
        try { lock (_gate) reply = Dispatch(p, raw); }
        catch (FormatException) { reply = "E01"; }
        catch (ArgumentException) { reply = "E01"; }
        catch (InvalidOperationException) { reply = "E01"; }
        if (reply != null) Send(reply);
    }

    /// <summary>The reply to packet <paramref name="p"/>; null when there is none yet (a continue: the stop reply comes later).</summary>
    string? Dispatch(string p, byte[] raw)
    {
        if (p.Length == 0) return "";
        if (p.StartsWith("qSupported", StringComparison.Ordinal))
            return $"PacketSize={MaxPacket:x};qXfer:features:read+;QStartNoAckMode+;swbreak+;hwbreak+;vContSupported+";
        if (p == "QStartNoAckMode") { Send("OK"); _noAck = true; return null; }
        if (p == "?") return Question();
        if (p.StartsWith("qXfer:features:read:target.xml:", StringComparison.Ordinal)) return Xfer(p);
        if (p == "qAttached") return "1";
        if (p == "qC") return "QC" + (_cpu + 1).ToString("x", CultureInfo.InvariantCulture);
        if (p == "qfThreadInfo") return "m" + (_cpu + 1).ToString("x", CultureInfo.InvariantCulture);
        if (p == "qsThreadInfo") return "l";
        if (p == "qOffsets") return "Text=0;Data=0;Bss=0";
        if (p.StartsWith("qSymbol", StringComparison.Ordinal)) return "OK";
        if (p.StartsWith("qRcmd,", StringComparison.Ordinal)) return Monitor(p[6..]);
        if (p.StartsWith('H') || p.StartsWith('T')) return "OK";
        if (p == "vCont?") return "vCont;c;C;s;S;t";
        if (p.StartsWith("vCont;", StringComparison.Ordinal)) return Resume(p.Contains(";s", StringComparison.Ordinal) || p.Contains(";S", StringComparison.Ordinal));
        if (p == "D" || p.StartsWith("D;", StringComparison.Ordinal)) { Send("OK"); _quit = true; return null; }
        if (p == "k") { _quit = true; return null; }
        var t = Target();
        if (t == null || _arch == null) return "E02";
        switch (p[0])
        {
            case 'g': return ReadRegisters(t);
            case 'G': return WriteRegisters(t, p[1..]);
            case 'p': return ReadRegister(t, p[1..]);
            case 'P': return WriteRegister(t, p[1..]);
            case 'm': return ReadMemory(t, p[1..]);
            case 'M': return WriteMemoryHex(t, p[1..]);
            case 'X': return WriteMemoryBinary(t, p, raw);
            case 'c': return Resume(step: false);
            case 's': return Resume(step: true);
            case 'Z': return Breakpoint(t, p[1..], add: true);
            case 'z': return Breakpoint(t, p[1..], add: false);
            default: return "";
        }
    }

    string Question()
    {
        var t = Target();
        if (t == null) return "W00";
        if (!t.Broken)
        {
            lock (t.Lock) t.Pause();
            t.WaitForStop(3000);
        }
        _lastStop = t.StopCount;
        return t.Broken ? StopReply(t) : "S00";
    }

    string Xfer(string p)
    {
        var t = Target();
        if (t == null || _arch == null) return "E02";
        var (offset, length) = Pair(p["qXfer:features:read:target.xml:".Length..], ',');
        string xml = _arch.TargetXml();
        if (offset >= xml.Length) return "l";
        string part = xml.Substring((int)offset, (int)Math.Min(length, xml.Length - offset));
        return (offset + part.Length >= xml.Length ? "l" : "m") + part;
    }

    string? Resume(bool step)
    {
        var t = Target();
        if (t == null) return "W00";
        lock (t.Lock)
        {
            _lastStop = t.StopCount;
            _running = true;
            if (!t.Broken) return null; // already running: the stop reply comes when it stops
            if (step) t.StepInto(_cpu); else t.Continue();
        }
        return null;
    }

    string ReadRegisters(DebugTarget t)
    {
        var sb = new StringBuilder();
        lock (t.Lock)
        {
            var dc = t.Cpus[_cpu];
            for (int i = 0; i < _arch!.Registers.Count; i++) _arch.AppendHex(sb, i, dc);
        }
        return sb.ToString();
    }

    string WriteRegisters(DebugTarget t, string hex)
    {
        if (!t.Broken) return "E03";
        lock (t.Lock)
        {
            var dc = t.Cpus[_cpu];
            int pos = 0;
            bool all = true;
            for (int i = 0; i < _arch!.Registers.Count && pos < hex.Length; i++)
            {
                var r = _arch.Registers[i];
                long v = _arch.ParseHex(i, hex.AsSpan(pos));
                pos += r.Bits / 4;
                if (v != r.Get(dc) && !r.Set(dc, v)) all = false;
            }
            return all ? "OK" : "E01";
        }
    }

    string ReadRegister(DebugTarget t, string arg)
    {
        int n = int.Parse(arg, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        if (n < 0 || n >= _arch!.Registers.Count) return "E00";
        var sb = new StringBuilder();
        lock (t.Lock) _arch.AppendHex(sb, n, t.Cpus[_cpu]);
        return sb.ToString();
    }

    string WriteRegister(DebugTarget t, string arg)
    {
        int eq = arg.IndexOf('=', StringComparison.Ordinal);
        if (eq < 0) return "E01";
        int n = int.Parse(arg[..eq], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        if (n < 0 || n >= _arch!.Registers.Count || !t.Broken) return "E01";
        lock (t.Lock) return _arch.Registers[n].Set(t.Cpus[_cpu], _arch.ParseHex(n, arg.AsSpan(eq + 1))) ? "OK" : "E01";
    }

    static (long A, long B) Pair(string text, char sep)
    {
        int i = text.IndexOf(sep, StringComparison.Ordinal);
        if (i < 0) throw new FormatException("missing separator");
        return (long.Parse(text[..i], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                long.Parse(text[(i + 1)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    string ReadMemory(DebugTarget t, string arg)
    {
        var (a, n) = Pair(arg, ',');
        n = Math.Min(n, MaxPacket / 2 - 8);
        var sb = new StringBuilder();
        lock (t.Lock)
        {
            var dc = t.Cpus[_cpu];
            long limit = dc.AddressBits >= 63 ? long.MaxValue : 1L << dc.AddressBits;
            for (long i = 0; i < n && a + i < limit; i++) sb.Append(dc.Peek(a + i).ToString("x2", CultureInfo.InvariantCulture));
        }
        return sb.Length == 0 && n > 0 ? "E01" : sb.ToString();
    }

    string WriteMemoryHex(DebugTarget t, string arg)
    {
        int colon = arg.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0) return "E01";
        var (a, n) = Pair(arg[..colon], ',');
        string hex = arg[(colon + 1)..];
        if (hex.Length < n * 2) return "E01";
        var data = Convert.FromHexString(hex.AsSpan(0, (int)n * 2));
        lock (t.Lock) return t.WriteMemory(_cpu, a, data) ? "OK" : "E01";
    }

    string WriteMemoryBinary(DebugTarget t, string p, byte[] raw)
    {
        int colon = p.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0) return "E01";
        var (a, n) = Pair(p[1..colon], ',');
        if (raw.Length - colon - 1 < n) return "E01";
        var data = raw.AsSpan(colon + 1, (int)n).ToArray();
        if (n == 0) return "OK"; // GDB's probe for X support
        lock (t.Lock) return t.WriteMemory(_cpu, a, data) ? "OK" : "E01";
    }

    string Breakpoint(DebugTarget t, string arg, bool add)
    {
        var parts = arg.Split(',');
        if (parts.Length < 3 || parts[0].Length != 1) return "E01";
        char type = parts[0][0];
        long a = long.Parse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        long kind = long.Parse(parts[2].Split(';')[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var key = (type, a, kind);
        lock (t.Lock)
        {
            if (!add)
            {
                if (_bps.Remove(key, out var old)) t.Remove(old);
                return "OK";
            }
            if (_bps.ContainsKey(key)) return "OK";
            long end = type is '0' or '1' ? a : a + Math.Max(1, kind) - 1;
            TargetBreakpoint b = type switch
            {
                '0' or '1' => t.Add(_cpu, CpuBreakKind.Exec, a, a, false, null, 0, -1, _nextId++),
                '2' => t.Add(_cpu, CpuBreakKind.Write, a, end, false, null, 0, -1, _nextId++),
                '3' => t.Add(_cpu, CpuBreakKind.Read, a, end, false, null, 0, -1, _nextId++),
                '4' => t.Add(_cpu, CpuBreakKind.Write, a, end, true, null, 0, -1, _nextId++),
                _ => throw new FormatException("unknown breakpoint type"),
            };
            _bps[key] = b;
            return "OK";
        }
    }

    string Monitor(string hex)
    {
        string cmd = Encoding.Latin1.GetString(Convert.FromHexString(hex)).Trim();
        string text;
        var parts = cmd.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string verb = parts.Length > 0 ? parts[0].ToLowerInvariant() : "help";
        string rest = parts.Length > 1 ? parts[1] : "";
        var t = Target();
        switch (verb)
        {
            case "cpu" when t != null && int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n < t.Cpus.Count:
                lock (t.Lock) foreach (var b in _bps.Values) t.Remove(b);
                _bps.Clear();
                _cpu = n;
                _arch = GdbArch.For(t.Cpus[n]);
                text = $"Now serving {t.Cpus[n].Name}{(_arch.GdbKnows ? "" : " (GDB has no architecture for it)")}: disconnect and connect again so GDB reads its registers";
                break;
            case "cpus" when t != null:
                text = string.Join("\n", t.Cpus.Select((c, i) => $"{i}: {c.Name} ({c.Disassembler.Name}){(i == _cpu ? " *" : "")}"));
                break;
            case "strict":
                text = rest is "on" or "off" ? (_host.SetStrict(rest == "on", out string? e) ? "Strict hardware mode " + rest : "Strict mode: " + e)
                    : _host.StrictLog is { } log ? string.Join("\n", log.Since(0).Select(w => w.ToString())) : "Strict hardware mode is off (monitor strict on)";
                break;
            case "profile":
                text = _host.Profile(rest.Length == 0 ? "report" : rest);
                break;
            default:
                text = "BeamRacer monitor commands: cpus, cpu <n>, strict on|off|(list), profile start|stop|report|reset";
                break;
        }
        Send("O" + Convert.ToHexString(Encoding.UTF8.GetBytes(text + "\n")).ToLowerInvariant());
        return "OK";
    }
}
