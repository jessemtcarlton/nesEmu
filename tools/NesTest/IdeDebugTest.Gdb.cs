using System.Globalization;
using System.Net.Sockets;
using System.Text;
using MdCore;
using NesCore.Inspect.Cpu;
using NesEmu.DebugServer;

// The GDB remote serial protocol server over a socket on a Mega Drive program: what GDB sends when it attaches and debugs.
static partial class IdeDebugTest
{
    /// <summary>GDB's side: packets out with their checksums, acknowledgements and replies in.</summary>
    sealed class GdbClient : IDisposable
    {
        readonly TcpClient _tcp = new();
        readonly NetworkStream _s;
        public bool NoAck;
        public readonly List<string> Console = [];

        public GdbClient(int port)
        {
            _tcp.Connect("127.0.0.1", port);
            _tcp.ReceiveTimeout = 10000;
            _s = _tcp.GetStream();
        }

        public void Raw(string text) => _s.Write(Encoding.Latin1.GetBytes(text));

        public void Send(string data) => _s.Write(GdbSession.Frame(data));

        /// <summary>A packet whose data is already escaped (binary 'X' data).</summary>
        public void SendEscaped(string body)
        {
            var b = Encoding.Latin1.GetBytes(body);
            Raw("$" + body + "#" + GdbSession.Checksum(b).ToString("x2", CultureInfo.InvariantCulture));
        }

        int Byte() { int b = _s.ReadByte(); if (b < 0) throw new IOException("closed"); return b; }

        /// <summary>The next acknowledgement byte ('+' or '-').</summary>
        public char Ack() => (char)Byte();

        /// <summary>The next reply packet (console output 'O' packets are collected, not returned); checks its checksum.</summary>
        public string Reply(bool expectAck = true)
        {
            if (expectAck && !NoAck)
            {
                char a = Ack();
                if (a != '+') throw new InvalidDataException("expected +, got " + a);
            }
            while (true)
            {
                while (Byte() != '$') { }
                var data = new List<byte>();
                int b;
                while ((b = Byte()) != '#') data.Add((byte)b);
                string cs = $"{(char)Byte()}{(char)Byte()}";
                if (int.Parse(cs, NumberStyles.HexNumber, CultureInfo.InvariantCulture) != GdbSession.Checksum([.. data]))
                    throw new InvalidDataException("bad checksum from the server");
                if (!NoAck) _s.WriteByte((byte)'+');
                // undo the escape
                var o = new StringBuilder();
                for (int i = 0; i < data.Count; i++) o.Append(data[i] == '}' ? (char)(data[++i] ^ 0x20) : (char)data[i]);
                string text = o.ToString();
                if (text.Length > 1 && text[0] == 'O' && text != "OK") { Console.Add(Encoding.UTF8.GetString(Convert.FromHexString(text[1..]))); continue; }
                return text;
            }
        }

        public string Ask(string packet) { Send(packet); return Reply(); }

        public void Dispose() => _tcp.Dispose();
    }

    static string Hex8(uint v) => v.ToString("x8", CultureInfo.InvariantCulture);

    static void Gdb()
    {
        Check(GdbSession.Checksum("qSupported"u8) == 0x37 && Encoding.ASCII.GetString(GdbSession.Frame("OK")) == "$OK#9a",
            "GDB: checksums are the byte sum modulo 256 ($OK#9a)");
        const string Escaped = "a}\u0003b}\u0004c}]d}\u000a";
        Check(Encoding.ASCII.GetString(GdbSession.Frame("a#b$c}d*")) == "$" + Escaped + "#" + GdbSession.Checksum(Encoding.ASCII.GetBytes(Escaped)).ToString("x2", CultureInfo.InvariantCulture),
            "GDB: '#', '$', '}' and '*' are escaped in replies");

        // the program: entry: moveq #0,d0 / loop: addq.l #1,d0 / mid: nop / bra.w loop
        const uint Entry = 0x200;
        var a = new Asm68k(Entry);
        a.Label("entry").Moveq(0, 0).Label("loop").Addq('l', 1, Asm68k.Ea.D(0)).Label("mid").Nop().B("ra", "loop");
        var code = a.Build();
        var rom = new byte[0x10000];
        void L(int at, uint v) { rom[at] = (byte)(v >> 24); rom[at + 1] = (byte)(v >> 16); rom[at + 2] = (byte)(v >> 8); rom[at + 3] = (byte)v; }
        L(0, 0x00FFFE00);
        for (int v = 1; v < 64; v++) L(v * 4, Entry);
        Encoding.ASCII.GetBytes("SEGA MEGA DRIVE ").CopyTo(rom, 0x100);
        code.CopyTo(rom, (int)Entry);
        uint mid = a.AddressOf("mid"), loop = a.AddressOf("loop");

        var md = new Md();
        md.Load(rom, "gdbtest.bin");
        var lk = new object();
        var session = new CpuDebugSession(md, lk);
        bool stop = false;
        var thread = new Thread(() => { while (!Volatile.Read(ref stop)) lock (lk) md.RunFrame(); }) { IsBackground = true, Name = "idedebugtest MD" };
        thread.Start();
        bool released = false;
        var host = new TestHost(() => new CpuSessionTarget(session, md, () => released = true), "gdbtest.bin");
        try
        {
            using var server = new LoopbackServer(0, s => new GdbSession(host, s), c => ((GdbSession)c).Run(), "GDB");
            using (var gdb = new GdbClient(server.Port))
            {
                string sup = gdb.Ask("qSupported:multiprocess+;swbreak+;hwbreak+;xmlRegisters=i386");
                Check(sup.Contains("PacketSize=", StringComparison.Ordinal) && sup.Contains("qXfer:features:read+", StringComparison.Ordinal) && sup.Contains("QStartNoAckMode+", StringComparison.Ordinal),
                    $"GDB: qSupported announces the packet size, the target description and no-ack mode ({sup})");
                gdb.Raw("$qAttached#00");
                Check(gdb.Ack() == '-', "GDB: a packet with a wrong checksum is answered '-'");
                string xml = "";
                for (int off = 0; ; )
                {
                    string part = gdb.Ask($"qXfer:features:read:target.xml:{off:x},80");
                    xml += part[1..];
                    off += part.Length - 1;
                    if (part[0] == 'l') break;
                }
                Check(xml.Contains("<architecture>m68k</architecture>", StringComparison.Ordinal) && xml.Contains("org.gnu.gdb.m68k.core", StringComparison.Ordinal)
                      && xml.Contains("name=\"pc\"", StringComparison.Ordinal),
                    "GDB: the target description, read in pieces, names the 68000 and its core registers");
                Check(gdb.Ask("QStartNoAckMode") == "OK", "GDB: no-ack mode");
                gdb.NoAck = true;
                string why = gdb.Ask("?");
                Check(why.StartsWith("T02", StringComparison.Ordinal) || why.StartsWith("T05", StringComparison.Ordinal), $"GDB: '?' stops the console and says why ({why})");
                string g = gdb.Ask("g");
                Check(g.Length == 18 * 8, $"GDB: 'g' gives 18 registers of 32 bits (d0-d7, a0-a5, fp, sp, ps, pc) ({g.Length / 2} bytes)");
                uint pc = uint.Parse(g.AsSpan(17 * 8, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                Check(pc >= Entry && pc < Entry + code.Length, $"GDB: the pc in 'g' is in the program (big-endian, {pc:X})");
                Check(gdb.Ask($"Z0,{mid:x},2") == "OK", "GDB: Z0 sets a breakpoint");
                gdb.Send("c");
                string stopped = gdb.Reply(expectAck: false);
                string pcHex = gdb.Ask("p11");
                Check(stopped.StartsWith("T05", StringComparison.Ordinal) && stopped.Contains("swbreak", StringComparison.Ordinal) && pcHex == Hex8(mid),
                    $"GDB: 'c' runs to the breakpoint: the stop reply says swbreak and 'p11' (pc) is mid ({stopped}, {pcHex})");
                Check(gdb.Ask("P0=12345678") == "OK" && gdb.Ask("p0") == "12345678" && md.Cpu.D[0] == 0x12345678, "GDB: 'P' sets d0 and 'p' reads it back");
                string all = gdb.Ask("g");
                string changed = string.Concat("00000077", all.AsSpan(8));
                Check(gdb.Ask("G" + changed) == "OK" && md.Cpu.D[0] == 0x77, "GDB: 'G' writes every register (d0 = 77)");
                Check(string.Equals(gdb.Ask($"m{Entry:x},4"), Convert.ToHexString(rom.AsSpan((int)Entry, 4)), StringComparison.OrdinalIgnoreCase), "GDB: 'm' reads the program from ROM");
                Check(gdb.Ask("Mff0100,2:abcd") == "OK" && gdb.Ask("mff0100,2") == "abcd", "GDB: 'M' writes RAM, 'm' reads it back");
                gdb.SendEscaped("Xff0102,3:}\x03}\x5dz"); // the bytes 23 ('#'), 7D ('}') and 7A, the first two escaped
                Check(gdb.Reply() == "OK" && gdb.Ask("mff0102,3") == "237d7a", "GDB: 'X' writes binary data with its escapes");
                gdb.Send("s");
                string stepped = gdb.Reply(expectAck: false);
                Check(stepped.StartsWith("T05", StringComparison.Ordinal) && gdb.Ask("p11") == Hex8(mid + 2), $"GDB: 's' runs one instruction (the nop) ({stepped})");
                Check(gdb.Ask($"z0,{mid:x},2") == "OK", "GDB: z0 takes the breakpoint away");
                gdb.Send("c");
                Thread.Sleep(100);
                gdb.Raw("\x03");
                string paused = gdb.Reply(expectAck: false);
                uint now = uint.Parse(gdb.Ask("p11"), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                Check(paused.StartsWith("T02", StringComparison.Ordinal) && now >= loop && now <= mid + 2, $"GDB: the interrupt byte stops the running console ({paused}, pc {now:X})");
                Check(gdb.Ask($"Z2,ff0100,2") == "OK", "GDB: Z2 sets a write watchpoint");
                gdb.Ask($"z2,ff0100,2");
                string mon = gdb.Ask("qRcmd," + Convert.ToHexString("cpus"u8));
                Check(mon == "OK" && gdb.Console.Any(c => c.Contains("Main 68000", StringComparison.Ordinal) && c.Contains("Z80", StringComparison.Ordinal)),
                    $"GDB: 'monitor cpus' lists the processors ({string.Join("|", gdb.Console).Trim()})");
                Check(gdb.Ask("vMustReplyEmpty").Length == 0, "GDB: an unknown packet gets the empty reply");
                Check(gdb.Ask("D") == "OK", "GDB: detach");
            }
            Thread.Sleep(300);
            Check(released && !session.Broken, "GDB: after detach the target is given back and the console runs on");
            // the Z80's layout (GDB's z80 architecture)
            var z = GdbArch.For(((ICpuDebugger)md).DebugCpus[1]);
            Check(z.Architecture == "z80" && z.Registers.Count == 13 && z.PacketBytes == 26, "GDB: the Z80 layout has 13 16-bit registers (af ... ir)");
            GdbLayouts();
        }
        finally
        {
            Volatile.Write(ref stop, true);
            session.Release();
            thread.Join(10000);
        }
    }

    /// <summary>The layouts of the processors added last: the SH-2 and the 386 in GDB's own architectures (sh2, i386), the others
    /// in the generic one built from the debugger's registers.</summary>
    static void GdbLayouts()
    {
        static DebugCpu Fake(IDisassembler d, string[] names, long pc = 0x1234) =>
            new DebugCpuOf("test", d, 32, names, i => i + 1, () => pc, () => 0, () => 0, _ => 0, _ => { });
        var sh = GdbArch.For(Fake(DisasmSh2.Instance,
            ["R0", "R1", "R2", "R3", "R4", "R5", "R6", "R7", "R8", "R9", "R10", "R11", "R12", "R13", "R14", "R15", "PC", "SR", "GBR", "VBR", "MACH", "MACL", "PR"]));
        Check(sh.Architecture == "sh2" && sh.BigEndian && sh.Registers.Count == 23 && sh.PcIndex == 16 && sh.Registers[17].Name == "pr"
            && sh.Registers[22].Name == "sr" && sh.Registers[17].Get(Fake(DisasmSh2.Instance, ["PR"])) == 1,
            "GDB: the SH-2 layout is GDB's sh2 (r0-r15, pc, pr, gbr, vbr, mach, macl, sr, big-endian), read through the debugger's names");
        var x86 = GdbArch.For(Fake(DisasmX86.Instance, ["EAX", "ECX", "EDX", "EBX", "ESP", "EBP", "ESI", "EDI", "EIP", "EFLAGS", "ES", "CS", "SS", "DS", "FS", "GS", "CR0", "CR3"]));
        Check(x86.Architecture == "i386" && !x86.BigEndian && x86.PcIndex == 8 && x86.Registers[10].Name == "cs" && x86.Registers.Count == 32
            && x86.PacketBytes == 16 * 4 + 8 * 10 + 8 * 4,
            "GDB: the 386 layout is GDB's i386 (eight general registers, eip, eflags, cs ss ds es fs gs, the x87 registers as zero)");
        var v = GdbArch.For(Fake(DisasmV810.Instance, ["R0", "R1", "PC", "PSW"]));
        Check(!v.GdbKnows && v.Registers.Count == 4 && v.PcIndex == 2 && v.TargetXml().Contains("org.beamracer.", StringComparison.Ordinal),
            "GDB: a processor GDB has no architecture for (the V810) gets the generic layout of the debugger's registers, PC as the pc");
        // the PlayStation's R3000A (on the debugger's stand-in boot ROM): the generic layout of its 109 registers, its lower-case
        // "pc" found as the pc, little-endian
        var ps = new Ps1Core.Playstation { BiosFor = _ => CpuDebugTest.Ps1StandIn() };
        ps.LoadBiosOnly();
        ps.RunFrame();
        var r3 = ((ICpuDebugger)ps).DebugCpus[0];
        var mips = GdbArch.For(r3);
        Check(!mips.GdbKnows && !mips.BigEndian && mips.Registers.Count == r3.RegisterNames.Count && mips.PcIndex == 32 && mips.Registers[32].Get(r3) == r3.Pc
            && mips.Registers[29].Name == "sp" && mips.TargetXml().Contains("org.beamracer.r3000a", StringComparison.Ordinal),
            $"GDB: the PlayStation's R3000A gets the generic layout ({mips.Registers.Count} registers, pc at {mips.PcIndex}), little-endian");
    }
}
