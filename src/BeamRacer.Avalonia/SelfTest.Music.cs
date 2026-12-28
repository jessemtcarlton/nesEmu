using System.Text;

namespace BeamRacer.CrossPlatform;

// The music player (as the Windows app's selftest): a small generated SAP rip (two songs, a POKEY tone toggled every frame) and
// a playlist of three tracks (Next and Previous from the first then go to different ones), opened like File > Open, in the panel that shows instead of the picture; the list, the title and the time;
// the next entry; a track edited through the shared model and the Edit track dialog's fields; the list saved and read back;
// a shot; then the game opened again brings the picture back.
static partial class SelfTest
{
    static void MusicChecks(AppSession session, AppCommands commands, string rom, string outDir)
    {
        var h = session.Host;
        var code = new byte[0x50];
        byte[] init = [0xAA, 0xA9, 0x00, 0x8D, 0x08, 0xD2, 0x8A, 0x0A, 0x0A, 0x0A, 0x0A, 0x18, 0x69, 0x40, 0x8D, 0x00, 0xD2, 0xA9, 0x03, 0x8D, 0x0F, 0xD2, 0x60];
        byte[] play = [0xA5, 0x80, 0x49, 0xAF, 0x85, 0x80, 0x8D, 0x01, 0xD2, 0x60];
        init.CopyTo(code, 0);
        play.CopyTo(code, 0x40);
        string head = "SAP\r\nAUTHOR \"NesEmu\"\r\nNAME \"Selftest SAP\"\r\nDATE \"2026\"\r\nSONGS 2\r\nTYPE B\r\nINIT 2000\r\nPLAYER 2040\r\n";
        byte[] sap = [.. Encoding.Latin1.GetBytes(head), 0xFF, 0xFF, 0x00, 0x20, (byte)(code.Length - 1), 0x20, .. code];
        File.WriteAllBytes(Path.Combine(outDir, "selftest.sap"), sap);
        string list = Path.Combine(outDir, "selftest.m3u");
        File.WriteAllText(list, "# selftest\nselftest.sap::SAP,0,Low tone,0:05,,0:01\nselftest.sap::SAP,1,High tone,0:05,,0:01\nselftest.sap::SAP,0,Third,0:05,,0:01\n");
        int speed = h.SpeedPercent;
        h.SpeedPercent = 100;
        try
        {
            Check(commands.OpenGame(list), "music: the playlist opens");
            h.Paused = false;
            var window = new MainWindow(session, null);
            window.Show();
            PumpUntil(() => { window.TestTick(); return window.Music.IsVisible; }, 3000);
            WaitFrames(h, 60);
            var panel = window.Music;
            panel.Tick();
            Pump();
            Check(h.MusicActive && panel.IsVisible && !window.View.IsVisible, $"music: the player shows instead of the game picture ({h.MusicActive}, {panel.IsVisible}, {window.View.IsVisible})");
            Check(panel.TitleText == "Low tone" && panel.Rows == 3 && panel.List.RowCount() == 3, $"music: the list and the title (\"{panel.TitleText}\", {panel.Rows} rows)");
            Check(h.Music.Player.ElapsedMs > 300 && panel.TimeText.Contains(" / 0:0", StringComparison.Ordinal), $"music: the first entry plays ({panel.TimeText})");
            panel.Model.Next();
            PumpUntil(() => h.Music.Player.Index == 1, 3000);
            WaitFrames(h, 10);
            panel.Tick();
            Check(h.Music.Player.Index == 1 && panel.TitleText == "High tone", $"music: Next plays the next entry ({panel.TitleText})");
            var fields = panel.Model.EditFields(0)!;
            var dialog = new TrackEditWindow(fields);
            dialog.Show();
            dialog.Boxes[0].Text = "Renamed";
            Pump();
            TipsAudit(dialog, "music: edit track");
            string? error = panel.Model.Edit(0, dialog.Fields);
            dialog.Close();
            panel.Bind();
            Check(error == null && panel.Model.Rows()[0][1] == "Renamed", $"music: a track edited through the dialog's fields ({error ?? "no error"}; {string.Join(" | ", panel.Model.Rows()[0])}; fields {string.Join(" | ", fields)})");
            string saved = Path.Combine(outDir, "selftest-saved.m3u");
            string said = panel.Model.SaveList(saved, out bool failed);
            Check(!failed && File.ReadAllText(saved).Contains("Renamed", StringComparison.Ordinal), $"music: the list is saved as a playlist ({said})");
            h.Paused = true;
            Pump();
            using (var shot = Shot(window, "avalonia-music-player")) Check(shot != null && DarkCorner(shot), "music: the player is drawn in the dark theme");
            TipsAudit(window, "music: player");
            h.Paused = false;
            Check(commands.OpenGame(rom), "music: the game opens again");
            PumpUntil(() => { window.TestTick(); return window.View.IsVisible; }, 3000);
            Check(!h.MusicActive && !panel.IsVisible && window.View.IsVisible, "music: the game picture is back after loading a game");
            window.Close();
        }
        finally { h.SpeedPercent = speed; }
    }
}
