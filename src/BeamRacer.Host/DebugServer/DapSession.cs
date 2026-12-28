using System.Globalization;
using System.Text.Json.Nodes;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;

namespace NesEmu.DebugServer;

/// <summary>
/// One IDE connected over the Debug Adapter Protocol (our own implementation of the protocol as microsoft.github.io/debug-adapter-protocol
/// specifies it; no third-party library). Threads are the console's processors; frames are a guessed call stack
/// (<see cref="NesCore.Inspect.Cpu.StackWalker"/>); scopes are the registers, the memory spaces and the program's symbols.
/// Breakpoints by source line (through the symbol files), by function or address, by instruction, and on data; conditions and hit
/// counts; continue, pause, step in, over and out by line or instruction; disassemble, readMemory, writeMemory and evaluate. Requests
/// are handled on the connection's thread; a second thread watches for stops, another game and strict-mode warnings.
/// Partial files: <c>DapSession.Breakpoints.cs</c>, <c>DapSession.State.cs</c>, <c>DapSession.Memory.cs</c>.
/// </summary>
public sealed partial class DapSession : IDisposable
{
    readonly IDebugHost _host;
    readonly DapStream _io;
    readonly object _gate = new();
    int _seq;
    DebugTarget? _target;
    long _gameKey = long.MinValue;
    int _lastStop = int.MinValue;
    bool _stopOnEntry, _configured, _closed;
    long _strictSeq;
    readonly List<string> _symbolFiles = [];
    volatile bool _quit;
    Thread? _watch;

    /// <summary>The processor source breakpoints and expressions use when the IDE names none (launch argument "cpu").</summary>
    int _cpu;

    public DapSession(IDebugHost host, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _io = new DapStream(stream);
    }

    /// <summary>The target the session holds now (tests).</summary>
    internal DebugTarget? Target => _target;

    /// <summary>Handles requests until the IDE disconnects or the stream ends. Blocks.</summary>
    public void Run()
    {
        _watch = new Thread(WatchLoop) { IsBackground = true, Name = "DAP watch" };
        _watch.Start();
        try
        {
            while (!_quit)
            {
                JsonObject? msg;
                try { msg = _io.Read(); }
                catch (IOException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (InvalidDataException ex) { Output("BeamRacer: " + ex.Message + "; closing the connection", "important"); break; }
                if (msg == null) break;
                if ((string?)msg["type"] != "request") continue;
                Handle(msg);
            }
        }
        finally { Close(); }
    }

    /// <summary>Ends the session: the target is given back and the console runs on.</summary>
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
                if (t.Broken) t.Continue();
                t.Release();
            }
        }
        _io.Dispose();
    }

    public void Dispose() => Close();

    // ---------------------------------------------------------------- messages

    void Send(JsonObject m)
    {
        m["seq"] = Interlocked.Increment(ref _seq);
        try { _io.Write(m); }
        catch (IOException) { _quit = true; }
        catch (ObjectDisposedException) { _quit = true; }
    }

    void Respond(JsonObject request, JsonObject? body = null, string? error = null)
    {
        var r = new JsonObject
        {
            ["type"] = "response",
            ["request_seq"] = (int?)request["seq"] ?? 0,
            ["command"] = (string?)request["command"] ?? "",
            ["success"] = error == null,
        };
        if (error != null) r["message"] = error;
        if (body != null) r["body"] = body;
        Send(r);
    }

    void Event(string name, JsonObject? body = null)
    {
        var e = new JsonObject { ["type"] = "event", ["event"] = name };
        if (body != null) e["body"] = body;
        Send(e);
    }

    /// <summary>A line in the IDE's debug console.</summary>
    void Output(string text, string category = "console") =>
        Event("output", new JsonObject { ["category"] = category, ["output"] = text.EndsWith('\n') ? text : text + "\n" });

    void Handle(JsonObject req)
    {
        string command = (string?)req["command"] ?? "";
        var args = req["arguments"] as JsonObject ?? [];
        try
        {
            lock (_gate)
            {
                switch (command)
                {
                    case "initialize": Initialize(req); return;
                    case "launch": Launch(req, args, launch: true); return;
                    case "attach": Launch(req, args, launch: false); return;
                    case "configurationDone": ConfigurationDone(req); return;
                    case "disconnect": case "terminate": Respond(req); _quit = true; return;
                    case "setBreakpoints": SetBreakpoints(req, args); return;
                    case "setFunctionBreakpoints": SetFunctionBreakpoints(req, args); return;
                    case "setInstructionBreakpoints": SetInstructionBreakpoints(req, args); return;
                    case "dataBreakpointInfo": DataBreakpointInfo(req, args); return;
                    case "setDataBreakpoints": SetDataBreakpoints(req, args); return;
                    case "setExceptionBreakpoints": Respond(req, new JsonObject { ["breakpoints"] = new JsonArray() }); return;
                    case "threads": Threads(req); return;
                    case "stackTrace": StackTrace(req, args); return;
                    case "scopes": Scopes(req, args); return;
                    case "variables": Variables(req, args); return;
                    case "setVariable": SetVariable(req, args); return;
                    case "continue": Run(req, t => t.Continue(), new JsonObject { ["allThreadsContinued"] = true }); return;
                    case "pause": Run(req, t => t.Pause(), null, needStopped: false); return;
                    case "next": Step(req, args, StepKind.Over); return;
                    case "stepIn": Step(req, args, StepKind.In); return;
                    case "stepOut": Step(req, args, StepKind.Out); return;
                    case "disassemble": Disassemble(req, args); return;
                    case "readMemory": ReadMemory(req, args); return;
                    case "writeMemory": WriteMemory(req, args); return;
                    case "evaluate": Evaluate(req, args); return;
                    case "loadedSources": LoadedSources(req); return;
                    default: Respond(req, error: $"BeamRacer does not support '{command}'"); return;
                }
            }
        }
        catch (FormatException ex) { Respond(req, error: ex.Message); }
        catch (InvalidOperationException ex) { Respond(req, error: ex.Message); }
        catch (ArgumentException ex) { Respond(req, error: ex.Message); }
    }

    void Initialize(JsonObject req)
    {
        Respond(req, new JsonObject
        {
            ["supportsConfigurationDoneRequest"] = true,
            ["supportsConditionalBreakpoints"] = true,
            ["supportsHitConditionalBreakpoints"] = true,
            ["supportsFunctionBreakpoints"] = true,
            ["supportsDataBreakpoints"] = true,
            ["supportsInstructionBreakpoints"] = true,
            ["supportsDisassembleRequest"] = true,
            ["supportsReadMemoryRequest"] = true,
            ["supportsWriteMemoryRequest"] = true,
            ["supportsSteppingGranularity"] = true,
            ["supportsEvaluateForHovers"] = true,
            ["supportsSetVariable"] = true,
            ["supportsLoadedSourcesRequest"] = true,
            ["supportsTerminateRequest"] = true,
            ["supportsLogPoints"] = false,
        });
        Event("initialized");
    }

    void Launch(JsonObject req, JsonObject args, bool launch)
    {
        if (_host.Refusal is { } refusal) { Respond(req, error: refusal); return; }
        _stopOnEntry = (bool?)args["stopOnEntry"] ?? false;
        _cpu = Math.Max(0, (int?)args["cpu"] ?? 0);
        _symbolFiles.Clear();
        switch (args["symbols"])
        {
            case JsonValue v when v.TryGetValue(out string? one) && !string.IsNullOrEmpty(one): _symbolFiles.Add(one); break;
            case JsonArray list:
                foreach (var n in list) if (n is JsonValue s && s.TryGetValue(out string? p) && !string.IsNullOrEmpty(p)) _symbolFiles.Add(p);
                break;
            default: break;
        }
        string? program = (string?)args["program"];
        if (launch && !string.IsNullOrEmpty(program))
        {
            if (!_host.LoadGame(program, out string? error)) { Respond(req, error: error ?? "The game could not be loaded"); return; }
        }
        Reacquire();
        if (_target == null) { Respond(req, error: "No game is running to debug: load one in BeamRacer, or give \"program\""); return; }
        if ((bool?)args["strict"] is bool strict && !_host.SetStrict(strict, out string? strictError)) Output("Strict mode: " + strictError, "important");
        Respond(req);
    }

    void ConfigurationDone(JsonObject req)
    {
        _configured = true;
        Respond(req);
        if (_stopOnEntry && _target is { } t)
        {
            lock (t.Lock) t.Pause();
        }
    }

    void Run(JsonObject req, Action<DebugTarget> act, JsonObject? body, bool needStopped = true)
    {
        var t = _target ?? throw new InvalidOperationException("No game is running");
        if (needStopped && !t.Broken) { Respond(req, body); return; }
        lock (t.Lock) act(t);
        Respond(req, body);
    }

    // ---------------------------------------------------------------- the target

    /// <summary>Opens a target on the running game (another game, or the first request), reads its symbols and sets every
    /// breakpoint again.</summary>
    void Reacquire()
    {
        var old = _target;
        _target = null;
        old?.Release();
        _gameKey = _host.GameKey;
        var t = _host.Acquire(out string? refusal);
        if (t == null)
        {
            if (refusal != null) Output("BeamRacer: " + refusal, "important");
            return;
        }
        var system = SystemOf(t);
        var map = SourceMapLoader.LoadForRom(_host.RomPath, system);
        foreach (var f in _symbolFiles) SourceMapLoader.Load(map, f, system);
        t.Symbols = map;
        _target = t;
        _lastStop = t.Broken ? int.MinValue : t.StopCount;
        Output(map.Files.Count == 0
            ? $"BeamRacer: debugging {Path.GetFileName(_host.RomPath ?? "the game")}; no symbol files found (put game.dbg, game.elf, game.sym... next to it, or give \"symbols\")"
            : $"BeamRacer: {map.Symbols.Count} symbols and {map.LineCount} source lines from {string.Join(", ", map.Files.Select(Path.GetFileName))}");
        foreach (var w in map.Warnings) Output("BeamRacer: " + w, "important");
        ReapplyBreakpoints();
        Event("invalidated", new JsonObject { ["areas"] = new JsonArray("threads", "stacks", "variables") });
    }

    static SymbolSystem SystemOf(DebugTarget t) => t switch
    {
        NesTarget => SymbolSystem.Nes,
        CpuSessionTarget c => c.Cpus.Count > 0 ? SourceMapLoader.SystemFor(c.Cpus[0].Disassembler.Name) : SymbolSystem.Generic,
        _ => SymbolSystem.Generic,
    };

    void WatchLoop()
    {
        while (!_quit)
        {
            Thread.Sleep(15);
            try
            {
                lock (_gate)
                {
                    if (_closed) return;
                    if (_host.Refusal is { } refusal)
                    {
                        Output("BeamRacer: " + refusal + "; the debug session ends", "important");
                        Event("terminated");
                        _quit = true;
                        return;
                    }
                    if (_target != null && (!_target.Alive || _host.GameKey != _gameKey)) { Output("BeamRacer: the game changed"); Reacquire(); }
                    else if (_target == null && _host.GameKey != _gameKey) Reacquire();
                    if (_target is { } t && _configured)
                    {
                        if (t.Broken && t.StopCount != _lastStop) { _lastStop = t.StopCount; Stopped(t); }
                    }
                    ForwardStrict();
                }
            }
            catch (InvalidOperationException) { } // the console changed under a read: the next round sees the new one
        }
    }

    void Stopped(DebugTarget t)
    {
        TargetBreakpoint? bp;
        int cpu;
        string reason, text;
        StopCause cause;
        lock (t.Lock)
        {
            if (!t.Broken) return;
            bp = t.StoppedBreakpoint;
            cpu = t.StoppedCpu;
            cause = t.StopCause;
            text = t.StopReason;
            if (bp != null && bp.RomOffset >= 0 && t.Cpus.Count > cpu)
            {
                long rom = t.RomOffsetOf(cpu, t.Cpus[cpu].Pc);
                if (rom >= 0 && rom != bp.RomOffset) { t.Continue(); return; } // the line's bank is not mapped: not this line
            }
        }
        reason = cause switch
        {
            StopCause.Breakpoint => bp != null && _functionIds.Contains(bp.Id) ? "function breakpoint" : bp != null && _instructionIds.Contains(bp.Id) ? "instruction breakpoint" : "breakpoint",
            StopCause.Data => "data breakpoint",
            StopCause.Step => "step",
            StopCause.Pause => _stopOnEntry && !_enteredOnce ? "entry" : "pause",
            _ => "pause",
        };
        _enteredOnce = true;
        var body = new JsonObject
        {
            ["reason"] = reason,
            ["threadId"] = cpu + 1,
            ["allThreadsStopped"] = true,
            ["description"] = text,
        };
        if (bp != null) body["hitBreakpointIds"] = new JsonArray(bp.Id);
        Event("stopped", body);
    }

    bool _enteredOnce;

    void ForwardStrict()
    {
        var log = _host.StrictLog;
        if (log == null) return;
        foreach (var w in log.Since(_strictSeq))
        {
            _strictSeq = w.Sequence;
            Output(w.ToString(), "important");
        }
    }

    // ---------------------------------------------------------------- shared helpers

    DebugTarget TargetOrThrow() => _target ?? throw new InvalidOperationException("No game is running");

    int CpuOf(int threadId, DebugTarget t)
    {
        int cpu = threadId - 1;
        if (cpu < 0 || cpu >= t.Cpus.Count) throw new ArgumentException($"no thread {threadId}");
        return cpu;
    }

    static string Hex(long v) => "0x" + v.ToString("X", CultureInfo.InvariantCulture);

    /// <summary>The memory reference of an address of processor <paramref name="cpu"/>: "0x1234" for the main one, "c1:0x38" for others.</summary>
    static string MemRef(int cpu, long address) => cpu == 0 ? Hex(address) : $"c{cpu}:{Hex(address)}";

    /// <summary>Reads a memory reference: (processor, -1, address) or (-1, region, offset).</summary>
    static (int Cpu, int Region, long Address) ParseRef(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("no memory reference");
        text = text.Trim();
        int cpu = 0, region = -1;
        int colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0)
        {
            string head = text[..colon];
            if (head.StartsWith('c') && int.TryParse(head.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int c)) cpu = c;
            else if (head.StartsWith('r') && int.TryParse(head.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int r)) { region = r; cpu = -1; }
            else throw new FormatException($"memory reference '{text}' is not one BeamRacer gave");
            text = text[(colon + 1)..];
        }
        if (!TryNumber(text, out long a)) throw new FormatException($"memory reference '{text}' is not a number");
        return (cpu, region, a);
    }

    /// <summary>"0x1F", "$1F", "1Fh" (hex) or "31" (decimal).</summary>
    internal static bool TryNumber(string text, out long v)
    {
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return long.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
        if (text.StartsWith('$')) return long.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
        if (text.EndsWith('h') || text.EndsWith('H')) return long.TryParse(text.AsSpan(0, text.Length - 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
    }
}
