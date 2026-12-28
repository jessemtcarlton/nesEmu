using NesEmu;

namespace BeamRacer.CrossPlatform;

// The NSF player (as the Windows app's selftest): a small generated NSFe (2A03 + VRC6, three labelled tracks) opened like
// File > Open shows its panel instead of the picture, with the header, the tracks and the channel rows (5 APU + VRC6); Next
// plays the second track; a channel switched off mutes it in the APU; A–B set and cleared; a click on the bar seeks; Add to
// playlist writes a line the music player reads; a shot and tips; then the game brings the picture back.
static partial class SelfTest
{
    static void NsfChecks(AppSession session, AppCommands commands, string rom, string outDir)
    {
        var h = session.Host;
        string path = Path.Combine(Path.GetFullPath(outDir), "avalonia-selftest.nsfe");
        File.WriteAllBytes(path, SelftestMedia.Nsfe());
        int speed = h.SpeedPercent;
        h.SpeedPercent = 100;
        var window = new MainWindow(session, null);
        window.Show();
        try
        {
            Check(commands.OpenGame(path), "NSF: the NSFe opens");
            h.Paused = false;
            PumpUntil(() => { window.TestTick(); return window.NsfPanel.IsVisible; }, 3000);
            WaitFrames(h, 60);
            var panel = window.NsfPanel;
            panel.Tick();
            Check(h.Nsf != null && panel.IsVisible && !window.View.IsVisible && !window.Music.IsVisible, "NSF: the player shows instead of the game picture");
            Check(panel.TitleText == "Selftest Tune" && panel.TrackRows == 3 && panel.ChannelRows == 6, $"NSF: the header, 3 tracks and 6 channel rows (\"{panel.TitleText}\", {panel.TrackRows}, {panel.ChannelRows})");
            h.NsfNext();
            PumpUntil(() => h.Nsf?.Index == 1, 3000);
            panel.Tick();
            Check(h.Nsf?.Index == 1 && panel.TimeText.Contains(" / ", StringComparison.Ordinal), $"NSF: Next plays the second track ({panel.TimeText})");
            panel.SetChannel(0, false);
            int mute;
            lock (h.EmuLock) mute = h.Nes.Apu.MuteMask & 0x1F;
            panel.SetChannel(0, true);
            int unmuted;
            lock (h.EmuLock) unmuted = h.Nes.Apu.MuteMask & 0x1F;
            Check(mute == 1 && unmuted == 0, $"NSF: unticking Pulse 1 mutes it in the APU and ticking plays it again (mask {mute}, then {unmuted})");
            string? early = panel.Model.CycleAb();
            WaitFrames(h, 30);
            panel.Model.CycleAb();
            bool looping = h.Nsf?.Looping == true;
            panel.Model.CycleAb();
            Check(early == null && looping && h.Nsf?.LoopA == null, "NSF: A–B sets A, then B (a loop), then clears");
            panel.Tick();
            panel.Bar.ClickAt(0.5);
            double at = h.Nsf?.ElapsedMs ?? 0;
            Check(at > 1000, $"NSF: a click on the middle of the bar seeks there ({at:0} ms)");
            string list = Path.Combine(Path.GetFullPath(outDir), "avalonia-nsf.m3u");
            if (File.Exists(list)) File.Delete(list);
            string added = panel.Model.AddToPlaylist(list);
            Check(File.Exists(list) && File.ReadAllText(list).Contains("avalonia-selftest.nsfe::NSF,2,Middle", StringComparison.Ordinal), $"NSF: Add to playlist writes the track's line ({added})");
            h.Paused = true;
            panel.Tick();
            Pump();
            using (var shot = Shot(window, "avalonia-nsf-player")) Check(shot != null && DarkCorner(shot), "NSF: the player is drawn in the dark theme");
            TipsAudit(window, "NSF: player");
            h.Paused = false;
            Check(commands.OpenGame(rom), "NSF: the game opens again");
            PumpUntil(() => { window.TestTick(); return window.View.IsVisible; }, 3000);
            Check(h.Nsf == null && !panel.IsVisible && window.View.IsVisible, "NSF: the game picture is back after loading a game");
        }
        finally
        {
            h.SpeedPercent = speed;
            window.Close();
        }
    }
}
