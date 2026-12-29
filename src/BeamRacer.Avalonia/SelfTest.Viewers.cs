namespace BeamRacer.CrossPlatform;

// The shared viewers on newer cores: BeamRacer's own Atari 7800 and Lynx test programs (run through the plugin host, so the
// viewers read the platform's core inside it). Each: the Tiles, Layers and Audio tools are offered, each window opens, refreshes
// without a failure and is saved as a shot; the audio viewer solos and mutes in the core.
static partial class SelfTest
{
    static void NewerViewerChecks(AppSession session, AppCommands commands, string rom)
    {
        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(rom))!, "..", ".."));
        foreach (var (tag, file) in new[] { ("7800", "box7800.a78"), ("Lynx", "box_lynx.lnx") })
        {
            string path = Path.Combine(root, "tools", "NesTest", "fixtures", "atari", file);
            if (!File.Exists(path)) { Console.WriteLine($"selftest: {tag} viewers skipped (no {path})"); continue; }
            if (!commands.OpenGame(path)) { Check(false, $"{tag} viewers: {file} opens"); continue; }
            var h = session.Host;
            WaitFrames(h, 3);
            Check(ToolWindows.Offered(ToolWindow.Tiles, h) && ToolWindows.Offered(ToolWindow.Layers, h) && ToolWindows.Offered(ToolWindow.Audio, h),
                $"{tag} viewers: Tiles, Layers and the audio viewer are offered");
            var t = new TilesWindow(h);
            t.Show();
            Pump();
            WaitFrames(h, 2);
            t.SafeRefresh();
            using (var shot = Shot(t, $"avalonia-tiles-{tag.ToLowerInvariant()}")) Check(shot != null, $"{tag} tiles: a shot");
            Check(t.RefreshFailures == 0, $"{tag} tiles: {t.Sprites} sprites, {t.RefreshFailures} failed refreshes");
            t.Close();
            var l = new LayersViewerWindow(h);
            l.Show();
            Pump();
            l.SafeRefresh();
            l.TestHover(8, 8);
            using (var shot = Shot(l, $"avalonia-layers-{tag.ToLowerInvariant()}")) Check(shot != null, $"{tag} layers: a shot");
            Check(l.RefreshFailures == 0 && l.Shown.MapWidth > 0, $"{tag} layers: a {l.Shown.MapWidth}x{l.Shown.MapHeight} layer, {l.RefreshFailures} failed refreshes");
            l.Close();
            AudioViewerChecks(h, tag);
            commands.CloseGame();
        }
    }
}
