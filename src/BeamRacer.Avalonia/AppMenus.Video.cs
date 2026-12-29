using NesEmu;

namespace BeamRacer.CrossPlatform;

// File > Record video, Render movie to video, Video options and Open videos folder, as the Windows app's (MainForm.Video.cs).
static partial class AppMenus
{
    static void VideoItems(AppCommands c, MenuNode file)
    {
        var h = c.Session.Host;
        string NoEncoder() => AppCommands.CanRecordVideo ? "" : " - no video encoder on this system yet";
        file.Items.Add(new MenuNode
        {
            Text = "Record _video…",
            Label = () => h.RecordingVideo ? "Stop _video recording" : "Record _video…",
            Click = c.RecordOrStopVideo,
            Enabled = () => h.RecordingVideo || (h.IsLoaded && AppCommands.CanRecordVideo && !h.MusicActive),
            DisabledReason = () => !h.IsLoaded ? " - no game is running" : h.MusicActive ? " - the music player has no picture" : NoEncoder(),
            Shortcut = () => MenuKey(c, Hotkey.RecordVideo),
            Description = "Record the game's picture and sound to an MP4 file, or stop the recording.",
        });
        file.Items.Add(new MenuNode
        {
            Text = "Render _movie to video…", Click = c.RenderMovieToVideo,
            Enabled = () => h.IsLoaded && AppCommands.CanRecordVideo, DisabledReason = () => h.IsLoaded ? NoEncoder() : " - open the movie's game first",
            Description = "Turn a recorded movie into an MP4 file, faster than real time.",
        });
        file.Items.Add(Moved(c, "Video _options", "recording")); // for one release: Settings > Recording
        file.Items.Add(new MenuNode { Text = "Open videos _folder", Click = c.OpenVideosFolder, Description = "Show the folder recordings go to." });
    }
}
