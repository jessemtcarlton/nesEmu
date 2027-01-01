using System.Diagnostics;
using System.Runtime.InteropServices;
using NesCore;
using NesCore.Scripting;

/// <summary>
/// `runaheadtest [romDir]`: run-ahead correctness, latency and cost (see NesCore/RunAhead.cs).
///  (a) real-frame timeline with run-ahead N = 1..4 is identical to no run-ahead (per-frame state hash + audio hash);
///  (b) the presented picture at host frame t with run-ahead N equals the plain frame t+N when the input is held;
///  (c) Lua hook / callback counts are unaffected by speculative frames;
///  (d) SMB jump latency (frames from input to first changed presented frame) for N = 0, 1, 2;
///  (e) cost: host frames per second for N = 0, 1, 2, 4 on SMB3 and an MMC5 game.
/// </summary>
static class RunAheadTest
{
    const string DefaultDir = @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)";
    static int _fail, _pass;
    static void Check(bool ok, string what)
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
    }

    static ulong HashBytes(ReadOnlySpan<byte> d)
    {
        ulong h = 14695981039346656037UL;
        foreach (byte b in d) { h ^= b; h *= 1099511628211UL; }
        return h;
    }
    static ulong Hash<T>(ReadOnlySpan<T> d) where T : struct => HashBytes(MemoryMarshal.AsBytes(d));
    static ulong Hash(MemoryStream ms) => HashBytes(ms.GetBuffer().AsSpan(0, (int)ms.Length));

    static Nes Load(string rom) { var n = new Nes(); n.LoadCartridge(Cartridge.Load(n, rom)); return n; }

    /// <summary>A varied input script: menus via Start, then running right with periodic jumps / B.</summary>
    static PortInput Script(int f)
    {
        byte p = 0;
        if (f is >= 120 and < 126 or >= 260 and < 266 or >= 400 and < 406) p = Controller.Start;
        else if (f >= 450)
        {
            p = Controller.Right;
            if ((f / 37) % 3 == 0) p |= Controller.A;
            if ((f / 53) % 4 == 0) p |= Controller.B;
            if ((f / 211) % 5 == 4) p = Controller.Left;
        }
        return new PortInput { Pad1 = p };
    }

    public static int Run(string[] a)
    {
        string dir = a.Length > 1 ? a[1] : DefaultDir;
        string smb3 = Path.Combine(dir, "Super Mario Bros. 3.zip"), smb = Path.Combine(dir, "Super Mario Bros. 1.zip");
        string mmc5 = Path.Combine(dir, "Castlevania III - Dracula's Curse.zip");
        foreach (var r in new[] { smb3, smb, mmc5 }) if (!File.Exists(r)) { Console.WriteLine("ROM not found: " + r); return 2; }

        // ---- (a) + (b): timeline identity and presented-frame lookahead
        const int Frames = 1500;
        var refState = new ulong[Frames]; var refAudio = new ulong[Frames]; var refPic = new ulong[Frames + 8];
        var samples = new float[16384];
        long refFc = 0;
        {
            var n = Load(smb3);
            var ms = new MemoryStream();
            for (int f = 0; f < Frames + 8; f++)
            {
                n.ApplyInput(Script(f));
                n.RunFrame();
                refPic[f] = Hash<uint>(n.Ppu.FrameBuffer);
                int c = n.Apu.ReadSamples(samples);
                if (f == Frames - 1) refFc = n.Ppu.FrameCount;
                if (f >= Frames) continue;
                refAudio[f] = Hash<float>(samples.AsSpan(0, c));
                n.SaveStateRaw(ms);
                refState[f] = Hash(ms);
            }
        }
        for (int ahead = 1; ahead <= 4; ahead++)
        {
            var n = Load(smb3);
            var ms = new MemoryStream();
            int stateBad = -1, audioBad = -1, picChecked = 0, picBad = 0;
            for (int f = 0; f < Frames; f++)
            {
                n.ApplyInput(Script(f));
                n.RunFrameAhead(ahead);
                int c = n.Apu.ReadSamples(samples);
                if (audioBad < 0 && Hash<float>(samples.AsSpan(0, c)) != refAudio[f]) audioBad = f;
                n.SaveStateRaw(ms);
                if (stateBad < 0 && Hash(ms) != refState[f]) stateBad = f;
                bool held = true;
                for (int k = 1; k <= ahead; k++) if (!Script(f + k).Equals(Script(f))) held = false;
                if (held) { picChecked++; if (Hash<uint>(n.Ppu.FrameBuffer) != refPic[f + ahead]) picBad++; }
            }
            Check(stateBad < 0, $"(a) N={ahead}: state after every real frame identical to no run-ahead ({Frames} frames){(stateBad >= 0 ? " first diff @" + stateBad : "")}");
            Check(audioBad < 0, $"(a) N={ahead}: audio of every real frame identical{(audioBad >= 0 ? " first diff @" + audioBad : "")}");
            Check(picBad == 0 && picChecked > Frames / 2, $"(b) N={ahead}: presented frame t == plain frame t+{ahead} with held input ({picChecked - picBad}/{picChecked})");
            Check(n.Ppu.FrameCount == refFc, $"(a) N={ahead}: frame counter {n.Ppu.FrameCount} == plain run {refFc}");
        }

        // ---- (c) Lua hooks and callbacks only see real frames
        {
            const string Lua = @"
                local w, x, af = 0, 0, 0
                local nmi = memory.readbyte(0xFFFA) + memory.readbyte(0xFFFB) * 256
                memory.registerwrite(0x0000, 0x800, function() w = w + 1 end)
                memory.registerexec(nmi, function() x = x + 1 end)
                emu.registerafter(function()
                    af = af + 1
                    if af == 600 then print('counts ' .. w .. ' ' .. x .. ' ' .. af .. ' ' .. emu.framecount()) end
                end)";
            string RunLua(int ahead)
            {
                var n = Load(smb3);
                var lua = new LuaHost(n, new LuaEnvironment());
                var lines = new List<string>();
                lua.ConsoleLine += lines.Add;
                if (!lua.Start(Lua, "t")) return "start failed: " + string.Join("|", lines);
                for (int f = 0; f < 600; f++)
                {
                    n.ApplyInput(lua.BeforeFrame(Script(f)));
                    n.RunFrameAhead(ahead);
                    lua.AfterFrame();
                }
                return lines.FirstOrDefault(l => l.StartsWith("counts")) ?? "no output: " + string.Join("|", lines);
            }
            string r0 = RunLua(0), r2 = RunLua(2), r4 = RunLua(4);
            Console.WriteLine($"      lua N=0: {r0} | N=2: {r2} | N=4: {r4}");
            Check(r0.StartsWith("counts") && r0 == r2 && r0 == r4, "(c) Lua write/exec hook and registerafter counts identical with run-ahead 0, 2, 4");
        }

        // ---- (d) latency: SMB, press A (jump) at frame T, first presented frame that differs from a no-jump run
        Console.WriteLine("(d) SMB jump latency (0 = visible in the very frame emulated with the new input):");
        int[] lat = new int[3];
        for (int ahead = 0; ahead <= 2; ahead++)
        {
            const int T = 330;
            PortInput In(int f, bool jump)
            {
                byte p = f is >= 40 and < 46 ? Controller.Start : f >= 250 ? Controller.Right : (byte)0;
                if (jump && f >= T) p |= Controller.A;
                return new PortInput { Pad1 = p };
            }
            Nes n1 = Load(smb), n2 = Load(smb);
            lat[ahead] = -1;
            for (int f = 0; f < T + 30 && lat[ahead] < 0; f++)
            {
                n1.ApplyInput(In(f, false)); n1.RunFrameAhead(ahead);
                n2.ApplyInput(In(f, true)); n2.RunFrameAhead(ahead);
                if (f >= T && !n1.Ppu.FrameBuffer.AsSpan().SequenceEqual(n2.Ppu.FrameBuffer)) lat[ahead] = f - T;
                if (f < T && !n1.Ppu.FrameBuffer.AsSpan().SequenceEqual(n2.Ppu.FrameBuffer)) { lat[ahead] = -2; break; }
            }
            Console.WriteLine($"      run-ahead {ahead}: {(lat[ahead] >= 0 ? lat[ahead] + " frame(s) after the input frame (" + (lat[ahead] + 1) + " presented frames incl. it)" : "no change detected")}");
        }
        Check(lat[0] >= 0 && lat[1] == Math.Max(0, lat[0] - 1) && lat[2] == Math.Max(0, lat[0] - 2), "(d) each run-ahead frame removes one frame of SMB jump latency");

        // ---- (e) cost
        Console.WriteLine("(e) host frames per second (headless, includes snapshot + restore):");
        foreach (var (name, rom) in new[] { ("SMB3", smb3), ("Castlevania III (MMC5)", mmc5) })
        {
            foreach (int ahead in new[] { 0, 1, 2, 4 })
            {
                var n = Load(rom);
                for (int f = 0; f < 120; f++) { n.ApplyInput(Script(f)); n.RunFrameAhead(ahead); n.Apu.ReadSamples(samples); }
                var sw = Stopwatch.StartNew();
                const int Bench = 1200;
                for (int f = 120; f < 120 + Bench; f++) { n.ApplyInput(Script(f)); n.RunFrameAhead(ahead); n.Apu.ReadSamples(samples); }
                double fps = Bench / sw.Elapsed.TotalSeconds;
                Console.WriteLine($"      {name,-24} run-ahead {ahead}: {fps,7:F0} fps ({1000.0 / fps:F2} ms per host frame)");
            }
        }

        Console.WriteLine($"runaheadtest: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }
}
