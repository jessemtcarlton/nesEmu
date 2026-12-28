using System.Net.Sockets;
using System.Text.Json.Nodes;
using NesEmu.DebugServer;

// The Debug Adapter Protocol server over a real socket, as an IDE drives it, on the NES fixture program with its ld65 debug file.
static partial class IdeDebugTest
{
    /// <summary>The IDE's side: requests out, responses and events in.</summary>
    sealed class DapClient : IDisposable
    {
        readonly TcpClient _tcp;
        readonly DapStream _io;
        readonly List<JsonObject> _events = [];
        readonly Thread _reader;
        readonly Dictionary<int, JsonObject> _responses = [];
        readonly object _lock = new();
        int _seq;

        public DapClient(int port)
        {
            _tcp = new TcpClient();
            _tcp.Connect("127.0.0.1", port);
            _io = new DapStream(_tcp.GetStream());
            _reader = new Thread(() =>
            {
                try
                {
                    while (_io.Read() is { } m)
                        lock (_lock)
                        {
                            if ((string?)m["type"] == "response") _responses[(int?)m["request_seq"] ?? 0] = m;
                            else _events.Add(m);
                            Monitor.PulseAll(_lock);
                        }
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
                lock (_lock) { Closed = true; Monitor.PulseAll(_lock); }
            }) { IsBackground = true, Name = "idedebugtest DAP client" };
            _reader.Start();
        }

        public bool Closed { get; private set; }

        public JsonObject Request(string command, JsonObject? args = null)
        {
            int seq;
            lock (_lock) seq = ++_seq;
            var m = new JsonObject { ["seq"] = seq, ["type"] = "request", ["command"] = command };
            if (args != null) m["arguments"] = args;
            _io.Write(m);
            var until = DateTime.UtcNow.AddSeconds(10);
            lock (_lock)
            {
                while (!_responses.ContainsKey(seq) && !Closed && DateTime.UtcNow < until) Monitor.Wait(_lock, 100);
                return _responses.Remove(seq, out var r) ? r : new JsonObject { ["success"] = false, ["message"] = "no response" };
            }
        }

        /// <summary>The first event named <paramref name="name"/> not yet taken (waits up to <paramref name="ms"/>).</summary>
        public JsonObject? Event(string name, int ms = 10000)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            lock (_lock)
            {
                while (true)
                {
                    int i = _events.FindIndex(e => (string?)e["event"] == name);
                    if (i >= 0) { var e = _events[i]; _events.RemoveAt(i); return e; }
                    if (Closed || DateTime.UtcNow >= until) return null;
                    Monitor.Wait(_lock, 50);
                }
            }
        }

        /// <summary>Every "output" event's text so far.</summary>
        public string Outputs()
        {
            lock (_lock) return string.Concat(_events.Where(e => (string?)e["event"] == "output").Select(e => (string?)e["body"]?["output"]));
        }

        public void Dispose()
        {
            _tcp.Dispose();
            _reader.Join(5000);
        }
    }

    static bool Ok(JsonObject r) => (bool?)r["success"] == true;

    static JsonObject? Var(JsonArray? vars, string name) => vars?.OfType<JsonObject>().FirstOrDefault(v => (string?)v["name"] == name);

    static void Dap(string tmp)
    {
        var (ines, labels) = NesProgram("ide.s");
        // the game beside its debug file and source, as a developer's build leaves them
        string rom = Path.Combine(tmp, "ide.nes");
        File.WriteAllBytes(rom, ines);
        File.Copy(Fixture("ide.dbg"), Path.Combine(tmp, "ide.dbg"), true);
        File.Copy(Fixture("ide.s"), Path.Combine(tmp, "ide.s"), true);
        string source = Path.GetFullPath(Path.Combine(tmp, "ide.s"));

        using var rig = new NesRig(ines);
        var host = new TestHost(rig.Target, rom);
        DapSession? session = null;
        using var server = new LoopbackServer(0, s => session = new DapSession(host, s), c => ((DapSession)c).Run(), "DAP");
        using (var ide = new DapClient(server.Port))
        {
            var init = ide.Request("initialize", new JsonObject { ["adapterID"] = "beamracer", ["linesStartAt1"] = true });
            Check(Ok(init) && (bool?)init["body"]?["supportsDataBreakpoints"] == true && (bool?)init["body"]?["supportsReadMemoryRequest"] == true
                  && ide.Event("initialized") != null,
                "DAP: initialize answers with the capabilities, then the initialized event");
            var attach = ide.Request("attach", new JsonObject());
            Check(Ok(attach) && ide.Outputs().Contains("5 symbols and 13 source lines from ide.dbg", StringComparison.Ordinal),
                $"DAP: attach opens the running game and reads ide.dbg beside it ({ide.Outputs().Trim()})");
            using (var second = new TcpClient())
            {
                second.Connect("127.0.0.1", server.Port);
                var buf = new byte[1];
                second.ReceiveTimeout = 3000;
                int n;
                try { n = second.GetStream().Read(buf); } catch (IOException) { n = 0; }
                Check(n == 0, "DAP: a second IDE is refused while one is connected");
            }

            var bps = ide.Request("setBreakpoints", new JsonObject
            {
                ["source"] = new JsonObject { ["path"] = source },
                ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 13 }, new JsonObject { ["line"] = 1 }),
            });
            var list = bps["body"]?["breakpoints"] as JsonArray;
            Check(Ok(bps) && list?.Count == 2 && (bool?)list[0]?["verified"] == true && (int?)list[0]?["line"] == 13
                  && (bool?)list[1]?["verified"] == true && (int?)list[1]?["line"] == 4,
                $"DAP: a breakpoint by source line is verified; one on a comment moves to the next line with code ({bps["body"]?.ToJsonString()})");
            // the comment line's breakpoint moved to reset (line 4), which has run already: take it away again
            ide.Request("setBreakpoints", new JsonObject { ["source"] = new JsonObject { ["path"] = source }, ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 13 }) });
            Check(Ok(ide.Request("configurationDone")), "DAP: configurationDone");
            var stop = ide.Event("stopped");
            Check((string?)stop?["body"]?["reason"] == "breakpoint" && (int?)stop?["body"]?["threadId"] == 1,
                $"DAP: the console stops at the breakpoint on line 13 ({stop?.ToJsonString()})");

            var threads = ide.Request("threads")["body"]?["threads"] as JsonArray;
            Check(threads?.Count == 1 && (string?)threads[0]?["name"] == "6502" && (int?)threads[0]?["id"] == 1,
                $"DAP: one thread, the NES's processor ({threads?.ToJsonString()})");

            var st = ide.Request("stackTrace", new JsonObject { ["threadId"] = 1 });
            var frames = st["body"]?["stackFrames"] as JsonArray;
            var top = frames?[0] as JsonObject;
            var caller = frames?.Count > 1 ? frames[1] as JsonObject : null;
            Check((string?)top?["name"] == "bump" && (int?)top?["line"] == 13 && (string?)top?["source"]?["path"] == source
                  && (string?)top?["instructionPointerReference"] == "0xC013",
                $"DAP: the top frame is bump at ide.s:13, $C013 ({top?.ToJsonString()})");
            Check(caller != null && ((string?)caller["name"] ?? "").StartsWith("main", StringComparison.Ordinal) && (int?)caller["line"] == 9
                  && ((string?)caller["name"] ?? "").Contains("(guessed)", StringComparison.Ordinal),
                $"DAP: the caller is guessed from the return address on the stack: main, line 9 ({caller?.ToJsonString()})");

            var scopes = ide.Request("scopes", new JsonObject { ["frameId"] = (int?)top?["id"] ?? 0 })["body"]?["scopes"] as JsonArray;
            int regRef = (int?)scopes?.OfType<JsonObject>().FirstOrDefault(s => (string?)s["name"] == "Registers")?["variablesReference"] ?? 0;
            var regs = ide.Request("variables", new JsonObject { ["variablesReference"] = regRef })["body"]?["variables"] as JsonArray;
            Check((string?)Var(regs, "PC")?["value"] == "$C013" && (string?)Var(regs, "SP")?["value"] == "$FD" && Var(regs, "flags") != null,
                $"DAP: the Registers scope has PC $C013, SP $FD (after JSR) and the flags ({regs?.ToJsonString()})");
            int symRef = (int?)scopes?.OfType<JsonObject>().FirstOrDefault(s => (string?)s["name"] == "Symbols")?["variablesReference"] ?? 0;
            var syms = ide.Request("variables", new JsonObject { ["variablesReference"] = symRef })["body"]?["variables"] as JsonArray;
            Check(((string?)Var(syms, "counter")?["value"] ?? "").EndsWith("at $10", StringComparison.Ordinal) && Var(syms, "bump") == null,
                $"DAP: the Symbols scope lists the program's variables with their values, not its code labels ({syms?.ToJsonString()})");

            // stepping: without the breakpoint on line 13 (a breakpoint inside a call that is stepped over stops it, as it should)
            ide.Request("setBreakpoints", new JsonObject { ["source"] = new JsonObject { ["path"] = source }, ["breakpoints"] = new JsonArray() });

            // step by line: line 13 -> 14 -> 15 -> (rts) back in main at line 10
            int[] lines = [14, 15, 10];
            bool steps = true;
            string seen = "";
            foreach (int want in lines)
            {
                var r = ide.Request("next", new JsonObject { ["threadId"] = 1 });
                var s = ide.Event("stopped");
                var f = (ide.Request("stackTrace", new JsonObject { ["threadId"] = 1 })["body"]?["stackFrames"] as JsonArray)?[0];
                seen += $" {(int?)f?["line"]}";
                steps &= Ok(r) && (string?)s?["body"]?["reason"] == "step" && (int?)f?["line"] == want;
            }
            Check(steps, $"DAP: next steps a source line at a time, out of bump back to main (lines{seen})");
            // step over a call: line 10 -> 11 -> 12 -> 9 -> (over jsr bump) 10
            foreach (int _ in new[] { 11, 12, 9 }) { ide.Request("next", new JsonObject { ["threadId"] = 1 }); ide.Event("stopped"); }
            long before = rig.Nes.Ram[0x10];
            ide.Request("next", new JsonObject { ["threadId"] = 1 });
            ide.Event("stopped");
            var f2 = (ide.Request("stackTrace", new JsonObject { ["threadId"] = 1 })["body"]?["stackFrames"] as JsonArray)?[0];
            Check((int?)f2?["line"] == 10 && rig.Nes.Ram[0x10] == (byte)(before + 1),
                $"DAP: next on a jsr runs the whole call and stops on the line after it ({(int?)f2?["line"]}, $10 {before:X2} -> {rig.Nes.Ram[0x10]:X2})");
            // step into, by instruction
            ide.Request("next", new JsonObject { ["threadId"] = 1 }); ide.Event("stopped"); // 11
            ide.Request("next", new JsonObject { ["threadId"] = 1 }); ide.Event("stopped"); // 12
            ide.Request("next", new JsonObject { ["threadId"] = 1 }); ide.Event("stopped"); // 9
            ide.Request("stepIn", new JsonObject { ["threadId"] = 1, ["granularity"] = "instruction" });
            ide.Event("stopped");
            var f3 = (ide.Request("stackTrace", new JsonObject { ["threadId"] = 1 })["body"]?["stackFrames"] as JsonArray)?[0];
            Check((int?)f3?["line"] == 13 && (string?)f3?["instructionPointerReference"] == "0xC013", $"DAP: stepIn on the jsr goes into bump ({f3?.ToJsonString()})");
            ide.Request("stepOut", new JsonObject { ["threadId"] = 1 });
            ide.Event("stopped");
            var f4 = (ide.Request("stackTrace", new JsonObject { ["threadId"] = 1 })["body"]?["stackFrames"] as JsonArray)?[0];
            Check((string?)f4?["instructionPointerReference"] == "0xC00B", $"DAP: stepOut returns to the instruction after the jsr ({f4?.ToJsonString()})");

            // memory
            var mem = ide.Request("readMemory", new JsonObject { ["memoryReference"] = "0xC000", ["count"] = 4 });
            Check(Ok(mem) && (string?)mem["body"]?["data"] == Convert.ToBase64String(ines.AsSpan(16, 4)) && (string?)mem["body"]?["address"] == "0xC000",
                $"DAP: readMemory reads the program's first bytes at $C000 ({mem["body"]?.ToJsonString()})");
            var wr = ide.Request("writeMemory", new JsonObject { ["memoryReference"] = "0x0400", ["data"] = Convert.ToBase64String([0xAB, 0xCD]) });
            Check(Ok(wr) && rig.Nes.Ram[0x400] == 0xAB && rig.Nes.Ram[0x401] == 0xCD, "DAP: writeMemory writes RAM");
            var ev = ide.Request("evaluate", new JsonObject { ["expression"] = "bump", ["context"] = "watch" });
            Check(((string?)ev["body"]?["result"] ?? "").StartsWith("$C013", StringComparison.Ordinal) && (string?)ev["body"]?["memoryReference"] == "0xC013",
                $"DAP: evaluate gives a symbol's address and a memory reference ({ev["body"]?.ToJsonString()})");
            var ev2 = ide.Request("evaluate", new JsonObject { ["expression"] = "A + 1", ["context"] = "watch" });
            Check(Ok(ev2) && ((string?)ev2["body"]?["result"] ?? "").Contains($"({rig.Nes.Cpu.A + 1})", StringComparison.Ordinal),
                $"DAP: evaluate works out an expression over the registers ({ev2["body"]?.ToJsonString()})");
            var dis = ide.Request("disassemble", new JsonObject { ["memoryReference"] = "0xC013", ["instructionCount"] = 3 });
            var ins = dis["body"]?["instructions"] as JsonArray;
            Check(ins?.Count == 3 && ((string?)ins[0]?["instruction"] ?? "").StartsWith("INC", StringComparison.OrdinalIgnoreCase) && (int?)ins[0]?["line"] == 13
                  && ((string?)ins[2]?["instruction"] ?? "").StartsWith("RTS", StringComparison.OrdinalIgnoreCase),
                $"DAP: disassemble gives the instructions with their source lines ({ins?.ToJsonString()})");
            var setv = ide.Request("setVariable", new JsonObject { ["variablesReference"] = regRef, ["name"] = "X", ["value"] = "$42" });
            Check(Ok(setv) && rig.Nes.Cpu.X == 0x42, "DAP: setVariable sets a register while stopped");

            // a data breakpoint: a write to $0300 (line 11)
            var info = ide.Request("dataBreakpointInfo", new JsonObject { ["name"] = "$0300" });
            string? dataId = (string?)info["body"]?["dataId"];
            ide.Request("setBreakpoints", new JsonObject { ["source"] = new JsonObject { ["path"] = source }, ["breakpoints"] = new JsonArray() });
            var db = ide.Request("setDataBreakpoints", new JsonObject { ["breakpoints"] = new JsonArray(new JsonObject { ["dataId"] = dataId, ["accessType"] = "write" }) });
            ide.Request("continue", new JsonObject { ["threadId"] = 1 });
            var dstop = ide.Event("stopped");
            Check(dataId != null && Ok(db) && (string?)dstop?["body"]?["reason"] == "data breakpoint",
                $"DAP: a data breakpoint on a write to $0300 stops the console ({dstop?.ToJsonString()})");
            ide.Request("setDataBreakpoints", new JsonObject { ["breakpoints"] = new JsonArray() });

            // a condition and a hit count on bump: stops only when $10 reaches a value
            ide.Request("setBreakpoints", new JsonObject
            {
                ["source"] = new JsonObject { ["path"] = source },
                ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 14, ["condition"] = "[$10] == $80" }),
            });
            ide.Request("continue", new JsonObject { ["threadId"] = 1 });
            var cstop = ide.Event("stopped");
            Check((string?)cstop?["body"]?["reason"] == "breakpoint" && rig.Nes.Ram[0x10] == 0x80 && rig.Nes.Cpu.PC == 0xC015,
                $"DAP: a conditional breakpoint stops when its condition holds ($10 = {rig.Nes.Ram[0x10]:X2}, PC {rig.Nes.Cpu.PC:X4})");
            ide.Request("setBreakpoints", new JsonObject
            {
                ["source"] = new JsonObject { ["path"] = source },
                ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 14, ["hitCondition"] = "5" }),
            });
            byte at = rig.Nes.Ram[0x10];
            ide.Request("continue", new JsonObject { ["threadId"] = 1 });
            ide.Event("stopped");
            Check(rig.Nes.Ram[0x10] == (byte)(at + 5), $"DAP: a hit count of 5 stops on the fifth pass ($10 {at:X2} -> {rig.Nes.Ram[0x10]:X2})");
            ide.Request("setBreakpoints", new JsonObject { ["source"] = new JsonObject { ["path"] = source }, ["breakpoints"] = new JsonArray() });

            // function breakpoints, pause
            ide.Request("setFunctionBreakpoints", new JsonObject { ["breakpoints"] = new JsonArray(new JsonObject { ["name"] = "bump" }) });
            ide.Request("continue", new JsonObject { ["threadId"] = 1 });
            var fstop = ide.Event("stopped");
            Check((string?)fstop?["body"]?["reason"] == "function breakpoint" && rig.Nes.Cpu.PC == labels["bump"], $"DAP: a function breakpoint on bump ({fstop?.ToJsonString()})");
            ide.Request("setFunctionBreakpoints", new JsonObject { ["breakpoints"] = new JsonArray() });
            ide.Request("continue", new JsonObject { ["threadId"] = 1 });
            Thread.Sleep(100);
            ide.Request("pause", new JsonObject { ["threadId"] = 1 });
            var pstop = ide.Event("stopped");
            Check((string?)pstop?["body"]?["reason"] == "pause" && rig.Debugger.Broken, $"DAP: pause stops the running console ({pstop?.ToJsonString()})");

            // hardcore mode / netplay starting: the session ends
            host.RefusalText = "Debugging is off in netplay";
            var term = ide.Event("terminated", 3000);
            Check(term != null, "DAP: netplay starting ends the session (the terminated event)");
        }
        // the server gives the target back: the console runs on
        Thread.Sleep(300);
        long frame = rig.Nes.Ppu.FrameCount;
        Thread.Sleep(300);
        Check(!rig.Debugger.Broken && rig.Nes.Ppu.FrameCount > frame && rig.Alive, "DAP: after the IDE leaves the console runs on");

        host.RefusalText = null;
        using (var ide = new DapClient(server.Port))
        {
            ide.Request("initialize", new JsonObject { ["adapterID"] = "beamracer" });
            host.RefusalText = "Debugging is off in RetroAchievements hardcore mode";
            var r = ide.Request("attach", new JsonObject());
            Check(!Ok(r) && ((string?)r["message"] ?? "").Contains("hardcore", StringComparison.Ordinal), $"DAP: attach is refused in hardcore mode ({r["message"]})");
        }
        _ = session;
    }
}
