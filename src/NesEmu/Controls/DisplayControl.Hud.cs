using System.Drawing.Imaging;
using System.Text;
using NesCore;

namespace NesEmu.Controls;

// The HUD in the top-left corner: FPS counter plus the TAS OSD (frame / lag counters, rerecords, movie mode, input display).
// Same lines on both paths: drawn directly by GDI, or rendered into the premultiplied HUD bitmap the Direct3D renderer blends.
// Sizes follow the view's DPI like the FPS counter (pixel-sized fonts: a bitmap's Graphics would assume 96 DPI).
public sealed unsafe partial class DisplayControl
{
    OsdItems _osd;
    /// <summary>The on-screen display items; the input display's on / off choice is kept by the host's <see cref="NesCore.InputDisplay"/>.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public OsdItems Osd { get => _osd; set { _osd = value; _host.InputDisplay.UserEnabled = (value & OsdItems.InputDisplay) != 0; } }

    /// <summary>Repaint with the current front buffer / HUD, also while paused (the Direct3D view presents it from the idle loop).</summary>
    public void Redraw() { _gpuDirty = true; Invalidate(); }

    readonly record struct HudLine(string Text, Color Color, bool Mono);

    static readonly Color HudYellow = Color.Yellow, HudWhite = Color.White, HudRed = Color.FromArgb(255, 80, 80), HudGreen = Color.FromArgb(110, 255, 110), HudCyan = Color.FromArgb(120, 220, 255);

    /// <summary>Size of the slowdown indicator in game pixels (a red square at the visible picture's top left).</summary>
    const int AlertSize = NesCore.Display.SlowdownMark.Size;

    /// <summary>Paints the slowdown indicator into a picture buffer of w x h covering the whole 256x240 frame (any scale).</summary>
    static void MarkAlert(uint[] buf, int w, int h, NesCore.Display.DisplayOptions o) => NesCore.Display.SlowdownMark.Paint(buf, w, h, o);

    List<HudLine> HudLines(bool gpu)
    {
        var lines = new List<HudLine>(8);
        if (ShowFps)
            lines.Add(new($"{_host.Fps:0.0} fps" + (_host.RateText is { Length: > 0 } rt ? " " + rt : "") + (_host.Paused ? " (paused)" : _host.IsFastForwarding ? " (FF)" : gpu && _host.PacingLocked ? " (vsync)" : ""), HudYellow, false));
        // RetroAchievements popups (unlocks, progress, leaderboard attempts) and running leaderboard trackers
        foreach (var (text, kind) in _host.AchievementOsdLines())
            lines.Add(new(text, kind switch
            {
                NesCore.Achievements.RaNotificationKind.Unlocked or NesCore.Achievements.RaNotificationKind.Mastered => HudYellow,
                NesCore.Achievements.RaNotificationKind.Error or NesCore.Achievements.RaNotificationKind.LeaderboardFailed => HudRed,
                NesCore.Achievements.RaNotificationKind.LeaderboardStarted or NesCore.Achievements.RaNotificationKind.LeaderboardSubmitted => HudCyan,
                NesCore.Achievements.RaNotificationKind.Progress => HudGreen,
                _ => HudWhite,
            }, false));
        var osd = Osd;
        if (osd == OsdItems.None || !_host.IsLoaded) return lines;
        foreach (var l in NesCore.Osd.Lines(osd, _host.OsdNow())) // the shared OSD text (NesCore/Osd.cs, also used by Android)
            lines.Add(new(l.Text, l.Color switch { OsdColor.Red => HudRed, OsdColor.Green => HudGreen, OsdColor.Cyan => HudCyan, _ => HudWhite }, l.Mono));
        return lines;
    }

    Font? _monoFont;
    int _monoDpi;
    Font MonoFont(int dpi)
    {
        if (_monoFont == null || _monoDpi != dpi) { _monoFont?.Dispose(); _monoFont = new Font("Consolas", 11f * dpi / 72f, FontStyle.Bold, GraphicsUnit.Pixel); _monoDpi = dpi; }
        return _monoFont;
    }

    /// <summary>Draws the HUD lines at (x, y) with a 1-device-pixel-per-96-DPI black shadow; returns the size used.</summary>
    SizeF DrawHudLines(Graphics g, List<HudLine> lines, Font text, Font mono, float x, float y, int sh)
    {
        float w = 0, h = 0;
        foreach (var l in lines)
        {
            var f = l.Mono ? mono : text;
            var sz = g.MeasureString(l.Text, f);
            using var br = new SolidBrush(l.Color);
            g.DrawString(l.Text, f, Brushes.Black, x + sh, y + h + sh);
            g.DrawString(l.Text, f, br, x, y + h);
            w = Math.Max(w, sz.Width);
            h += f.GetHeight(g) * 0.95f;
        }
        return new SizeF(w, h);
    }

    /// <summary>GDI path: HUD straight onto the view.</summary>
    void DrawHud(Graphics g)
    {
        var lines = HudLines(false);
        if (lines.Count == 0) return;
        int p = this.Px(4), sh = Math.Max(1, this.Px(1));
        DrawHudLines(g, lines, ViewFont(), MonoFont(DeviceDpi), p, p, sh);
    }

    static string HudKey(List<HudLine> lines)
    {
        var sb = new StringBuilder();
        foreach (var l in lines) sb.Append(l.Text).Append('\u0001').Append(l.Color.ToArgb()).Append('\n');
        return sb.ToString();
    }

    /// <summary>--selftest: the HUD as the Direct3D path renders it (over black), or null when there is nothing to show.</summary>
    public Bitmap? RenderHudForTest()
    {
        var f = new GpuFrame();
        string keep = _hudText;
        UpdateGpuHud(f);
        _hudText = keep;
        if (f.Hud == null) return null;
        var bmp = new Bitmap(f.HudW, f.HudH, PixelFormat.Format32bppArgb);
        for (int y = 0; y < f.HudH; y++)
            for (int x = 0; x < f.HudW; x++) bmp.SetPixel(x, y, Color.FromArgb(255, Color.FromArgb((int)f.Hud[y * f.HudW + x])));
        return bmp;
    }

    /// <summary>Direct3D path: (re)renders the HUD bitmap when its content changed.</summary>
    void UpdateGpuHud(GpuFrame f)
    {
        var lines = HudLines(true);
        if (lines.Count == 0) { f.Hud = null; _hudText = ""; return; }
        string key = HudKey(lines);
        if (key == _hudText && f.Hud != null) return;
        _hudText = key;
        int dpi = DeviceDpi;
        using var font = new Font("Segoe UI", 11f * dpi / 72f, GraphicsUnit.Pixel);
        var mono = MonoFont(dpi);
        int sh = Math.Max(1, dpi / 96);
        SizeF sz;
        using (var mb = new Bitmap(1, 1)) using (var mg = Graphics.FromImage(mb))
        {
            float w = 0, h = 0;
            foreach (var l in lines) { var ft = l.Mono ? mono : font; w = Math.Max(w, mg.MeasureString(l.Text, ft).Width); h += ft.GetHeight(mg) * 0.95f; }
            sz = new SizeF(w, h);
        }
        int bw = (int)Math.Ceiling(sz.Width) + sh + 2, bh = (int)Math.Ceiling(sz.Height) + sh + 4;
        using var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            DrawHudLines(g, lines, font, mono, 0, 0, sh);
        }
        f.HudX = f.HudY = 4 * dpi / 96;
        var px = new uint[bw * bh];
        var bd = bmp.LockBits(new Rectangle(0, 0, bw, bh), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try { fixed (uint* pp = px) Buffer.MemoryCopy((void*)bd.Scan0, pp, (long)bw * bh * 4, (long)bw * bh * 4); }
        finally { bmp.UnlockBits(bd); }
        f.Hud = px; f.HudW = bw; f.HudH = bh; f.HudChanged = true;
    }
}
