using System.Text;
using NesCore.Music;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// Selftest: the music player. Writes a small generated SAP rip (two songs: a POKEY tone toggled every frame) and a playlist
    /// (.m3u, extended lines) of both songs and the NSF player pass's NSFe track to the output folder, opens the playlist like
    /// File > Open, checks the music player view replaces the game picture and plays, moves to the next entry (the NSF track,
    /// through the music player's NSF engine), screenshots music-player.png, then reopens the game.
    /// </summary>
    static int MusicPlayerTest(MainForm form, EmulatorHost host, string rom, string outDir, Action<Form, string> shot)
    {
        _selftestErrors = new();
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: music player: FAIL " + what); } }
        try
        {
            var code = new byte[0x50];
            byte[] init = [0xAA, 0xA9, 0x00, 0x8D, 0x08, 0xD2, 0x8A, 0x0A, 0x0A, 0x0A, 0x0A, 0x18, 0x69, 0x40, 0x8D, 0x00, 0xD2, 0xA9, 0x03, 0x8D, 0x0F, 0xD2, 0x60];
            byte[] play = [0xA5, 0x80, 0x49, 0xAF, 0x85, 0x80, 0x8D, 0x01, 0xD2, 0x60];
            init.CopyTo(code, 0); play.CopyTo(code, 0x40);
            string head = "SAP\r\nAUTHOR \"NesEmu\"\r\nNAME \"Selftest SAP\"\r\nDATE \"2026\"\r\nSONGS 2\r\nTYPE B\r\nINIT 2000\r\nPLAYER 2040\r\n";
            byte[] sap = [.. Encoding.Latin1.GetBytes(head), 0xFF, 0xFF, 0x00, 0x20, (byte)(code.Length - 1), 0x20, .. code];
            File.WriteAllBytes(Path.Combine(outDir, "selftest.sap"), sap);
            bool haveNsf = File.Exists(Path.Combine(outDir, "selftest.nsfe"));
            string list = Path.Combine(outDir, "selftest.m3u");
            File.WriteAllText(list, "# selftest\n"
                + "selftest.sap::SAP,0,Low tone,0:05,,0:01\n"
                + "selftest.sap::SAP,1,High tone,0:05,,0:01\n"
                + (haveNsf ? "selftest.nsfe::NSF,2,NSF middle,0:05,,0:01\n" : ""));
            host.SpeedPercent = 100;
            Check(form.OpenRom(list), "open the playlist");
            host.Paused = false;
            long f0 = Interlocked.Read(ref host.FramesRun);
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            while (Interlocked.Read(ref host.FramesRun) < f0 + 60 && t0.Elapsed.TotalSeconds < 10) Pump(20);
            var view = form.MusicView;
            Pump(150);
            Check(host.MusicActive && view.Visible && !form.GameView.Visible, "music player view replaces the game picture");
            Check(view.TitleText == "Low tone" && view.RowCount == (haveNsf ? 3 : 2), $"list and title (\"{view.TitleText}\", {view.RowCount} rows)");
            Check(host.Music.Player.ElapsedMs > 300, $"the first entry plays ({host.Music.Player.ElapsedMs:0} ms)");
            MusicPlayer.RunStepAsync(host.WithMusic, p => p.NextTarget, p => p.Next()).GetAwaiter().GetResult();
            Pump(300);
            Check(host.Music.Player.Index == 1 && host.Music.Player.ElapsedMs > 50, $"next entry plays (index {host.Music.Player.Index})");
            if (haveNsf)
            {
                MusicPlayer.RunStepAsync(host.WithMusic, p => p.NextTarget, p => p.Next()).GetAwaiter().GetResult();
                Pump(300);
                Check(host.Music.Player.Index == 2 && host.Music.Player.Engine?.Tags.Format.StartsWith("NSF", StringComparison.Ordinal) == true, "an NSF track in the list plays on the music player");
            }
            Console.WriteLine($"selftest: music player: {view.RowCount} entries, entry {host.Music.Player.Index + 1} at {host.Music.Player.ElapsedMs:0} ms, {host.Fps:0.0} fps");
            host.Paused = true;
            Pump(200);
            shot(form, "music-player");
            Check(form.OpenRom(rom), "reopen the game");
            Pump(100);
            Check(!host.MusicActive && !view.Visible && form.GameView.Visible, "game picture back after loading a game");
            Check(_selftestErrors.Count == 0, "no errors");
            Console.WriteLine("selftest: music player " + (fail == 0 ? "ok" : fail + " failures"));
            return fail == 0 ? 0 : 31;
        }
        finally { _selftestErrors = null; }
    }
}
