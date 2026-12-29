using System.Globalization;
using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore;
using NesCore.Inspect;
using NesCore.Systems;

namespace NesAndroid.Debug;

/// <summary>
/// A tab of the debug screen for the systems other than the NES: it reads the running core through the shared viewer interfaces
/// (NesCore.Inspect, docs/DEBUG.md), the same ones the desktop viewers use. Capture runs under EmuLock and copies what Render
/// shows; a core without the panel's interface shows a line saying so. Reading never changes the console.
/// </summary>
public abstract class CorePanel : DebugPanel
{
    protected readonly Context Ctx;
    protected readonly float D;
    protected readonly LinearLayout Root;
    protected readonly LinearLayout Bar;
    protected readonly TextView Info;

    protected CorePanel(Context c)
    {
        Ctx = c;
        D = c.Resources!.DisplayMetrics!.Density;
        Root = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Vertical };
        Root.SetBackgroundColor(UiUtil.Bg);
        Bar = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Horizontal };
        Bar.SetPadding((int)(4 * D), (int)(4 * D), (int)(4 * D), (int)(4 * D));
        var hs = new HorizontalScrollView(c) { HorizontalScrollBarEnabled = false };
        hs.AddView(Bar);
        Root.AddView(hs);
        Info = UiUtil.Mono(c, 12);
        Info.SetPadding((int)(6 * D), 0, (int)(6 * D), (int)(4 * D));
        Root.AddView(Info);
    }

    public override View View => Root;

    public override bool AppliesTo(bool nes) => !nes;

    /// <summary>The core's interface: null shows "not on this system".</summary>
    public sealed override void Capture(Nes nes)
    {
        var core = DebugHub.Host?.Core;
        if (core != null) CaptureCore(core);
    }

    protected abstract void CaptureCore(IConsoleCore core);

    /// <summary>A "‹ label ›" picker in the bar; the label is set by the caller through the returned view.</summary>
    protected TextView Picker(Action prev, Action next)
    {
        var p = UiUtil.Btn(Ctx, "‹");
        var n = UiUtil.Btn(Ctx, "›");
        var label = UiUtil.Label(Ctx, 13);
        label.SetPadding((int)(6 * D), 0, (int)(6 * D), 0);
        label.Gravity = GravityFlags.CenterVertical;
        p.Click += (_, _) => prev();
        n.Click += (_, _) => next();
        Bar.AddView(p);
        Bar.AddView(label, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.MatchParent));
        Bar.AddView(n, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = (int)(8 * D) });
        return label;
    }

    protected static int Wrap(int v, int count) => count <= 0 ? 0 : ((v % count) + count) % count;
}

/// <summary>A picture made by a viewer interface (0xAARRGGBB, alpha 0 transparent), drawn scaled to fit with square pixels.</summary>
sealed unsafe class PictureView : View
{
    readonly Paint _paint = new() { FilterBitmap = false, Dither = false };
    readonly RectF _dst = new();
    PixelBitmap? _bmp;

    public PictureView(Context c) : base(c) { }

    /// <summary>UI thread: shows <paramref name="px"/> (<paramref name="w"/> x <paramref name="h"/>); transparent pixels as a
    /// dark checker.</summary>
    public void Show(uint[] px, int w, int h)
    {
        if (w <= 0 || h <= 0) { _bmp = null; Invalidate(); return; }
        if (_bmp == null || _bmp.W != w || _bmp.H != h) _bmp = new PixelBitmap(w, h);
        uint* o = _bmp.Px;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                uint v = px[y * w + x];
                o[y * w + x] = (v >> 24) == 0 ? (((x >> 3) + (y >> 3) & 1) == 0 ? 0xFF202020u : 0xFF303030u) : Gfx.ToNative(v);
            }
        _bmp.Upload();
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        canvas.DrawColor(UiUtil.Bg);
        if (_bmp == null) return;
        float s = Math.Min(Width / (float)_bmp.W, Height / (float)_bmp.H);
        if (s >= 1) s = MathF.Floor(s);
        float w = _bmp.W * s, h = _bmp.H * s, x = (Width - w) / 2, y = 0;
        _dst.Set(x, y, x + w, y + h);
        canvas.DrawBitmap(_bmp.Bitmap, null, _dst, _paint);
    }
}

/// <summary>Tile sheets (<see cref="ITileInspector"/>) with a palette choice.</summary>
public sealed class CoreTilesPanel : CorePanel
{
    readonly PictureView _pic;
    readonly TextView _sheetLabel, _palLabel;
    int _sheet, _pal, _w, _h, _shownVersion = -1, _version;
    uint[] _px = [];
    string _sheetName = "", _palName = "", _text = "";

    public CoreTilesPanel(Context c) : base(c)
    {
        _sheetLabel = Picker(() => { _sheet--; }, () => { _sheet++; });
        _palLabel = Picker(() => { _pal--; }, () => { _pal++; });
        _pic = new PictureView(c);
        Root.AddView(_pic, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
    }

    protected override void CaptureCore(IConsoleCore core)
    {
        if (InspectTarget.Of(core) is not ITileInspector t || InspectTarget.Of(core) is not IPaletteInspector p || t.TileSheetCount == 0) { _text = "No tile viewer on this system."; _w = 0; _version++; return; }
        _sheet = Wrap(_sheet, t.TileSheetCount);
        _pal = Wrap(_pal, p.PaletteCount);
        t.GetTileSheet(_sheet, out var info);
        int w = info.Columns * 8, h = info.Rows * 8;
        if (_px.Length != w * h) _px = new uint[w * h];
        t.RenderTileSheet(_sheet, _pal, _px);
        _w = w; _h = h;
        _sheetName = $"{_sheet + 1}/{t.TileSheetCount} {info.Name}";
        _palName = p.PaletteName(_pal);
        _text = $"{info.Columns}x{info.Rows} tiles, {info.BitsPerPixel} bits per pixel, from ${info.BaseAddress.ToString("X", CultureInfo.InvariantCulture)}";
        _version++;
    }

    public override void Render()
    {
        if (!Loaded) { Info.Text = "No game loaded."; return; }
        if (_shownVersion == _version) return;
        _shownVersion = _version;
        _sheetLabel.Text = _sheetName;
        _palLabel.Text = _palName;
        Info.Text = _text;
        _pic.Show(_px, _w, _h);
    }
}

/// <summary>Background layers (<see cref="ILayerInspector"/>): the whole map and the layer's note.</summary>
public sealed class CoreLayersPanel : CorePanel
{
    readonly PictureView _pic;
    readonly TextView _label;
    int _layer, _w, _h, _shownVersion = -1, _version;
    uint[] _px = [];
    string _name = "", _text = "";

    public CoreLayersPanel(Context c) : base(c)
    {
        _label = Picker(() => _layer--, () => _layer++);
        _pic = new PictureView(c);
        Root.AddView(_pic, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
    }

    protected override void CaptureCore(IConsoleCore core)
    {
        if (InspectTarget.Of(core) is not ILayerInspector l || l.LayerCount == 0) { _text = "No layer viewer on this system."; _w = 0; _version++; return; }
        _layer = Wrap(_layer, l.LayerCount);
        l.GetLayer(_layer, out var info);
        int w = info.MapWidth, h = info.MapHeight;
        if (_px.Length != w * h) _px = new uint[w * h];
        if (w * h > 0) l.RenderLayer(_layer, _px);
        _w = w; _h = h;
        _name = $"{_layer + 1}/{l.LayerCount} {info.Name}";
        _text = $"{w}x{h}  scroll {info.ScrollX},{info.ScrollY}{(info.Enabled ? "" : "  (off)")}\n{info.Note}";
        _version++;
    }

    public override void Render()
    {
        if (!Loaded) { Info.Text = "No game loaded."; return; }
        if (_shownVersion == _version) return;
        _shownVersion = _version;
        _label.Text = _name;
        Info.Text = _text;
        _pic.Show(_px, _w, _h);
    }
}

/// <summary>Sprites (<see cref="ISpriteInspector"/>) as a list: position, size, tile, palette, flips, priority and the system's note.</summary>
public sealed class CoreSpritesPanel : CorePanel
{
    readonly TextView _list;
    string _text = "", _shown = "";
    readonly StringBuilder _sb = new();

    public CoreSpritesPanel(Context c) : base(c)
    {
        _list = UiUtil.Mono(c, 11);
        _list.SetPadding((int)(6 * D), 0, (int)(6 * D), 0);
        var sv = new ScrollView(c);
        sv.AddView(_list);
        Root.AddView(sv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
    }

    protected override void CaptureCore(IConsoleCore core)
    {
        if (InspectTarget.Of(core) is not ISpriteInspector s) { _text = "No sprite viewer on this system."; return; }
        var sb = _sb;
        sb.Clear();
        for (int i = 0; i < s.SpriteCount; i++)
        {
            s.GetSprite(i, out var o);
            sb.Append(i.ToString(CultureInfo.InvariantCulture).PadLeft(3)).Append("  ")
              .Append(o.X.ToString(CultureInfo.InvariantCulture).PadLeft(4)).Append(',').Append(o.Y.ToString(CultureInfo.InvariantCulture).PadRight(4))
              .Append(' ').Append(o.Width).Append('x').Append(o.Height)
              .Append("  tile ").Append(o.Tile.ToString("X3", CultureInfo.InvariantCulture))
              .Append(" pal ").Append(o.Palette)
              .Append(o.FlipX ? " H" : "").Append(o.FlipY ? " V" : "").Append(o.BehindBackground ? " behind" : "");
            if (!string.IsNullOrEmpty(o.Note)) sb.Append("  ").Append(o.Note);
            sb.Append('\n');
        }
        _text = sb.ToString();
    }

    public override void Render()
    {
        if (!Loaded) { Info.Text = "No game loaded."; return; }
        Info.Text = "Sprite  x,y  size  tile  palette";
        if (_shown != _text) { _shown = _text; _list.Text = _text; }
    }
}

/// <summary>Palettes (<see cref="IPaletteInspector"/>): one row of swatches per palette.</summary>
public sealed class CorePalettesPanel : CorePanel
{
    readonly PictureView _pic;
    uint[] _px = [];
    int _w, _h, _version, _shownVersion = -1;
    string _text = "";

    public CorePalettesPanel(Context c) : base(c)
    {
        _pic = new PictureView(c);
        Root.AddView(_pic, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
    }

    protected override void CaptureCore(IConsoleCore core)
    {
        if (InspectTarget.Of(core) is not IPaletteInspector p || p.PaletteCount == 0) { _text = "No palette viewer on this system."; _w = 0; _version++; return; }
        const int Cell = 8;
        int w = p.ColorsPerPalette * Cell, h = p.PaletteCount * Cell;
        if (_px.Length != w * h) _px = new uint[w * h];
        for (int pal = 0; pal < p.PaletteCount; pal++)
            for (int k = 0; k < p.ColorsPerPalette; k++)
            {
                uint v = p.PaletteColor(pal, k) | 0xFF000000u;
                for (int y = 0; y < Cell; y++)
                    for (int x = 0; x < Cell; x++)
                        _px[(pal * Cell + y) * w + k * Cell + x] = x == Cell - 1 || y == Cell - 1 ? 0xFF000000u : v;
            }
        _w = w; _h = h;
        _text = $"{p.PaletteCount} palettes of {p.ColorsPerPalette} colours (rows: {p.PaletteName(0)} first)";
        _version++;
    }

    public override void Render()
    {
        if (!Loaded) { Info.Text = "No game loaded."; return; }
        if (_shownVersion == _version) return;
        _shownVersion = _version;
        Info.Text = _text;
        _pic.Show(_px, _w, _h);
    }
}

/// <summary>Sound channels (<see cref="ISoundInspector"/>): each one's state and level, and a debug mute that goes through the
/// shared rules (refused and cleared in hardcore mode and during netplay, <see cref="DebugMutes"/>).</summary>
public sealed class CoreAudioPanel : CorePanel
{
    readonly LinearLayout _rows;
    readonly TextView _descView;
    readonly List<(TextView Text, Button Mute)> _views = new();
    string[] _names = [], _states = [];
    bool[] _muted = [];
    int _want = -1; // channel whose mute the user toggled, applied in the next Capture
    string _desc = "", _notice = "";

    public CoreAudioPanel(Context c) : base(c)
    {
        _rows = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Vertical };
        _descView = UiUtil.Mono(c, 11);
        _descView.SetPadding((int)(6 * D), (int)(8 * D), (int)(6 * D), 0);
        var content = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Vertical };
        content.AddView(_rows);
        content.AddView(_descView); // the chip's whole state, under the channels
        var sv = new ScrollView(c);
        sv.AddView(content);
        Root.AddView(sv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
    }

    protected override void CaptureCore(IConsoleCore core)
    {
        if (InspectTarget.Of(core) is not ISoundInspector s) { _desc = "No sound viewer on this system."; _names = []; return; }
        int n = s.SoundChannelCount;
        if (_names.Length != n) { _names = new string[n]; _states = new string[n]; _muted = new bool[n]; }
        bool hardcore = DebugHub.Host?.Hardcore == true, netplay = DebugHub.Host?.NetplayActive == true;
        if (DebugMutes.ClearIfRestricted(core, hardcore, netplay) != 0) _notice = "Sound channel mutes are disabled in hardcore mode and during netplay";
        int want = Interlocked.Exchange(ref _want, -1);
        if (want >= 0 && want < n && !DebugMutes.TrySetMuted(core, want, !s.SoundChannelMuted(want), hardcore, netplay))
            _notice = "Sound channel mutes are disabled in hardcore mode and during netplay";
        for (int i = 0; i < n; i++)
        {
            _names[i] = s.SoundChannelName(i);
            int max = Math.Max(1, s.SoundChannelMaxLevel(i));
            _states[i] = $"{s.SoundChannelState(i)}  level {s.SoundChannelLevel(i) * 100 / max}%";
            _muted[i] = s.SoundChannelMuted(i);
        }
        _desc = s.SoundDescription();
    }

    /// <summary>Under EmuLock when the tab goes: the mutes are the viewer's, so they go with it.</summary>
    public override void Detach(Nes nes)
    {
        if (InspectTarget.Of(DebugHub.Host?.Core) is ISoundInspector s)
            for (int i = 0; i < s.SoundChannelCount; i++) s.SetSoundChannelMuted(i, false);
    }

    public override void Render()
    {
        if (!Loaded) { Info.Text = "No game loaded."; return; }
        string head = _names.Length > 0 ? $"{_names.Length} channels" : _desc;
        if (Info.Text != head) Info.Text = head;
        string rest = _names.Length > 0 ? _desc : "";
        if (_descView.Text != rest) _descView.Text = rest;
        if (_notice.Length > 0) { Toast.MakeText(Ctx, _notice, ToastLength.Short)!.Show(); _notice = ""; }
        while (_views.Count < _names.Length)
        {
            int idx = _views.Count;
            var row = new LinearLayout(Ctx) { Orientation = Android.Widget.Orientation.Horizontal };
            var mute = UiUtil.Btn(Ctx, "Mute");
            mute.Click += (_, _) => Volatile.Write(ref _want, idx);
            var text = UiUtil.Mono(Ctx, 12);
            text.SetPadding((int)(6 * D), 0, 0, 0);
            row.AddView(mute);
            row.AddView(text, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { Gravity = GravityFlags.CenterVertical });
            _rows.AddView(row);
            _views.Add((text, mute));
        }
        while (_views.Count > _names.Length) { _rows.RemoveViewAt(_views.Count - 1); _views.RemoveAt(_views.Count - 1); }
        for (int i = 0; i < _names.Length; i++)
        {
            string t = _names[i] + "\n" + _states[i];
            if (_views[i].Text.Text != t) _views[i].Text.Text = t;
            string m = _muted[i] ? "Unmute" : "Mute";
            if (_views[i].Mute.Text != m) _views[i].Mute.Text = m;
        }
    }
}

/// <summary>The core's memory spaces (<see cref="IConsoleCore.Memory"/>) as a hex view, 256 bytes a page; read only here.</summary>
public sealed class CoreMemoryPanel : CorePanel
{
    const int Page = 256;
    readonly TextView _spaceLabel, _pageLabel, _hex;
    readonly byte[] _buf = new byte[Page];
    readonly StringBuilder _sb = new();
    int _space, _page;
    string _text = "", _shown = "", _spaceName = "", _pageName = "";

    public CoreMemoryPanel(Context c) : base(c)
    {
        _spaceLabel = Picker(() => { _space--; _page = 0; }, () => { _space++; _page = 0; });
        _pageLabel = Picker(() => _page--, () => _page++);
        var big = UiUtil.Btn(c, "+16 pages");
        big.Click += (_, _) => _page += 16;
        Bar.AddView(big);
        _hex = UiUtil.Mono(c, 11);
        _hex.SetPadding((int)(6 * D), 0, (int)(6 * D), 0);
        var sv = new ScrollView(c);
        sv.AddView(_hex);
        Root.AddView(sv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
    }

    protected override void CaptureCore(IConsoleCore core)
    {
        var spaces = core.Memory;
        if (spaces.Count == 0) { _text = "This system lists no memory."; return; }
        _space = Wrap(_space, spaces.Count);
        var m = spaces[_space];
        int pages = Math.Max(1, (m.Size + Page - 1) / Page);
        _page = Wrap(_page, pages);
        int at = _page * Page, n = Math.Min(Page, m.Size - at);
        m.PeekBlock(at, _buf.AsSpan(0, n));
        _spaceName = $"{m.Name} ({m.Size.ToString("X", CultureInfo.InvariantCulture)}h bytes)";
        _pageName = $"${at.ToString("X", CultureInfo.InvariantCulture)}";
        var sb = _sb;
        sb.Clear();
        int digits = Math.Max(4, (m.Size - 1).ToString("X", CultureInfo.InvariantCulture).Length);
        for (int row = 0; row < n; row += 8)
        {
            sb.Append((at + row).ToString("X" + digits, CultureInfo.InvariantCulture)).Append(": ");
            int k = Math.Min(8, n - row);
            for (int i = 0; i < k; i++) sb.Append(_buf[row + i].ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
            sb.Append(' ');
            for (int i = 0; i < k; i++) { byte v = _buf[row + i]; sb.Append(v >= 32 && v < 127 ? (char)v : '.'); }
            sb.Append('\n');
        }
        _text = sb.ToString();
    }

    public override void Render()
    {
        if (!Loaded) { Info.Text = "No game loaded."; return; }
        _spaceLabel.Text = _spaceName;
        _pageLabel.Text = _pageName;
        if (_shown != _text) { _shown = _text; _hex.Text = _text; }
    }
}
