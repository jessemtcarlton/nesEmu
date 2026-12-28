using System.Globalization;
using NesCore.Video;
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
        file.Items.Add(VideoOptionsMenu(c));
        file.Items.Add(new MenuNode { Text = "Open videos _folder", Click = c.OpenVideosFolder, Description = "Show the folder recordings go to." });
    }

    static MenuNode VideoOptionsMenu(AppCommands c)
    {
        var h = c.Session.Host;
        VideoOptions O() => c.Session.Settings.Video;
        var m = new MenuNode
        {
            Text = "Video _options", Enabled = () => !h.RecordingVideo, DisabledReason = () => " - not while recording",
            Description = "The picture, size, quality and sound of recordings.",
        };
        for (int i = 0; i < VideoOptions.PictureNames.Length; i++)
        {
            var p = (VideoPicture)i;
            m.Items.Add(new MenuNode { Text = VideoOptions.PictureNames[i], Checked = () => O().Picture == p, Click = () => c.SetVideoOptions(o => o.Picture = p) });
        }
        m.Items.Add(new MenuNode { Text = "(As displayed uses the CPU filters: no CRT curvature; HD packs and script drawing are not recorded)", Enabled = () => false });
        m.Items.Add(MenuNode.Separator());
        for (int s = VideoOptions.MinScale; s <= VideoOptions.MaxScale; s++)
        {
            int sc = s;
            m.Items.Add(new MenuNode { Text = string.Create(CultureInfo.InvariantCulture, $"Size {sc}x"), Checked = () => O().Scale == sc, Click = () => c.SetVideoOptions(o => o.Scale = sc) });
        }
        m.Items.Add(MenuNode.Separator());
        for (int i = 0; i < VideoOptions.QualityNames.Length; i++)
        {
            var q = (VideoQuality)i;
            m.Items.Add(new MenuNode { Text = "Quality: " + VideoOptions.QualityNames[i], Checked = () => O().Quality == q, Click = () => c.SetVideoOptions(o => o.Quality = q) });
        }
        m.Items.Add(MenuNode.Separator());
        m.Items.Add(new MenuNode { Text = "Record _sound", Checked = () => O().Audio, Click = () => c.SetVideoOptions(o => o.Audio = !o.Audio) });
        return m;
    }
}
