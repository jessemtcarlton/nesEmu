using System.Net;
using System.Net.Sockets;
using NesCore.Achievements;
using NesCore.Inspect;
using NesEmu;
using NesTest;

/// <summary>
/// debugmutetest (also run by inspecttest and netplaytest): the debug viewers' sound mutes on a running EmulatorHost, on real
/// emulation threads. With RetroAchievements hardcore mode on, a real frame clears a mute that was set, and a new mute is refused
/// with one notice. A mute set before a netplay session is cleared when the session starts (a real join on loopback).
/// Temp files go under the folder named by TEMP.
/// </summary>
static class DebugMuteHostTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) _fail++;
    }

    public static int Run(string[] a)
    {
        string dir = Path.Combine(Path.GetTempPath(), "beamracer-debugmutes-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            string rom = Path.Combine(dir, "debugmutes.nes");
            File.WriteAllBytes(rom, CheatTest.SyntheticRom());
            HardcoreFrame(rom);
            NetplayJoin(rom);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        Console.WriteLine(_fail == 0 ? "debugmutetest: all checks passed" : $"debugmutetest: {_fail} check(s) failed");
        return _fail == 0 ? 0 : 1;
    }

    static bool Muted(EmulatorHost host)
    {
        lock (host.EmuLock) return ((ISoundInspector)host.Core).SoundChannelMuted(0);
    }

    static bool WaitFor(Func<bool> cond, int ms = 15000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond()) { if (sw.ElapsedMilliseconds > ms) return false; Thread.Sleep(20); }
        return true;
    }

    static void HardcoreFrame(string rom)
    {
        using var srv = new FakeRaServer { Handler = RaClientTest.DefaultHandler };
        using var ses = new AchievementSession(new RaApi(srv.Url, RaClientTest.UA), null);
        ses.LoginAsync("tester", "hunter2").Wait();
        var host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        try
        {
            int notices = 0;
            // count the mute notices only: hardcore mode also announces other things (a restarted game)
            host.Notice += text => { if (text.Contains("mutes", StringComparison.Ordinal)) notices++; };
            host.InitAchievements(ses);
            host.LoadRom(rom);
            host.Start();
            Check(host.SetDebugSoundMutes(host.Core, 1) && Muted(host), "host: a mute is allowed with neither hardcore mode nor netplay");

            ses.HardcoreEnabled = true;
            ses.LoadGameAsync(File.ReadAllBytes(rom)).Wait();
            Check(WaitFor(() => host.Hardcore), "host: hardcore mode applies once the game is loaded");
            Check(WaitFor(() => !Muted(host)), "host: a real frame in hardcore mode clears the viewers' mutes");

            bool refused = !host.SetDebugSoundMutes(host.Core, 1);
            Check(refused && !Muted(host) && notices == 1, $"host: a mute is refused in hardcore mode with one notice ({notices} notices)");
            Check(host.SetDebugSoundMutes(host.Core, 0), "host: unmuting still works in hardcore mode");
        }
        finally { host.Dispose(); }
    }

    static void NetplayJoin(string rom)
    {
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
        var hostA = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        var hostB = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            hostA.LoadRom(rom); hostB.LoadRom(rom);
            hostA.Start(); hostB.Start();
            Check(hostB.SetDebugSoundMutes(hostB.Core, 1) && Muted(hostB), "netplay: a mute is set before the session");
            var hosting = hostA.StartNetplayHostAsync(port, 2, 0, 2, "A", _ => { }, cts.Token);
            // the host binds its port in the background: give it a moment, and try the join again if the first one finds nobody
            Thread.Sleep(1000);
            for (int attempt = 1; ; attempt++)
            {
                try { hostB.StartNetplayJoinAsync($"127.0.0.1:{port}", "B", _ => { }, cts.Token).Wait(cts.Token); break; }
                catch (AggregateException) when (attempt < 3 && !cts.IsCancellationRequested) { Thread.Sleep(1000); }
            }
            Check(hostB.NetplayActive, "netplay: the second host joined");
            Check(!Muted(hostB), "netplay: the session start clears the mute that was set before it");
            Check(!hostB.SetDebugSoundMutes(hostB.Core, 2), "netplay: a mute is refused during a session");
            hostB.DisconnectNetplay();
            cts.Cancel();
            try { hosting.Wait(5000); } catch (AggregateException) { }
        }
        catch (Exception e) { Check(false, $"netplay: the session ran ({e.GetType().Name}: {e.Message})"); }
        finally { hostB.Dispose(); hostA.Dispose(); }
    }
}
