using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore.Nsf;

namespace NesAndroid;

/// <summary>
/// Player screen shown over the (unused) game picture while an NSF / NSFe is loaded: title / artist / copyright, the
/// track list (playlist order, labels, lengths; tap to play), position, transport buttons (previous, play/pause, next),
/// repeat mode, channel switches (2A03 channels + the file's expansion chips), WAV export of the current track, a scrub
/// bar (drag to seek; level outline and clip marks from the background scan; A-B region), A-B loop + clip export and a
/// clip light.
/// Refreshes itself 5x per second while visible.
/// </summary>
public sealed class NsfPlayerScreen : LinearLayout
{
    static readonly string[] ApuNames = { "Pulse 1", "Pulse 2", "Triangle", "Noise", "DMC" };
    static readonly string[] RepeatNames = { "Repeat: off", "Repeat: list", "Repeat: track" };

    readonly EmulatorHost _host;
    readonly TextView _title, _artist, _copyright, _info, _time;
    readonly ScrubBar _bar;
    readonly TextView _clipLight;
    readonly Button _ab, _exportClip;
    int _lastClipCount;
    long _clipLitUntil;
    readonly List<float> _outPeaks = new();
    readonly List<int> _outClips = new();
    readonly ListView _list;
    readonly Button _prev, _play, _next, _repeat, _export;
    readonly LinearLayout _channels;
    readonly List<(CheckBox box, int apuBit, NsfChips chip)> _switches = new();
    readonly Action _tick;
    NsfPlayer? _bound;
    int _shown = -1;
    bool _syncing, _ticking;

    /// <summary>Asks the activity to pick a file and export the current track.</summary>
    public Action? ExportRequested;
    /// <summary>Asks the activity to export the A-B clip (from, to in ms).</summary>
    public Action<double, double>? ExportClipRequested;
    /// <summary>The repeat mode was changed (persist it).</summary>
    public Action<NsfRepeat>? RepeatChanged;

    public NsfPlayerScreen(Context c, EmulatorHost host) : base(c)
    {
        _host = host;
        _tick = Tick;
        Orientation = Orientation.Vertical;
        SetBackgroundColor(Color.Rgb(0x14, 0x16, 0x1C));
        float d = c.Resources!.DisplayMetrics!.Density;
        int P(float dp) => (int)(dp * d);
        SetPadding(P(16), P(48), P(16), P(12));
        Clickable = true; // swallow touches: nothing below (touch controls) should react

        TextView Text(float size, Color color, TypefaceStyle style = TypefaceStyle.Normal)
        {
            var t = new TextView(c) { TextSize = size };
            t.SetTextColor(color);
            t.SetTypeface(Typeface.Default, style);
            t.SetSingleLine(false);
            AddView(t, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            return t;
        }
        _title = Text(22, Color.White, TypefaceStyle.Bold);
        _artist = Text(16, Color.Rgb(0xD0, 0xD0, 0xD0));
        _copyright = Text(13, Color.Rgb(0x90, 0x90, 0x98));
        _info = Text(12, Color.Rgb(0x90, 0x90, 0x98));

        _list = new ListView(c) { ChoiceMode = ChoiceMode.Single };
        _list.ItemClick += (_, e) => _host.NsfPlay(e.Position);
        AddView(_list, new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f) { TopMargin = P(8) });

        var posRow = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        _time = new TextView(c) { TextSize = 15 };
        _time.SetTextColor(Color.White);
        _time.Typeface = Typeface.Monospace;
        posRow.AddView(_time, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = P(10), Gravity = GravityFlags.CenterVertical });
        _bar = new ScrubBar(c);
        _bar.Scrub += (ms, final) => { _host.NsfSeek(ms); Refresh(); };
        posRow.AddView(_bar, new LayoutParams(0, P(44), 1f) { Gravity = GravityFlags.CenterVertical });
        _clipLight = new TextView(c) { Text = "CLIP", TextSize = 11, Gravity = GravityFlags.Center };
        _clipLight.SetTypeface(Typeface.Default, TypefaceStyle.Bold);
        _clipLight.SetTextColor(Color.Rgb(0x90, 0x90, 0x90));
        _clipLight.SetBackgroundColor(Color.Rgb(0x30, 0x34, 0x3C));
        _clipLight.SetPadding(P(6), P(3), P(6), P(3));
        posRow.AddView(_clipLight, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = P(8), Gravity = GravityFlags.CenterVertical });
        AddView(posRow, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = P(6) });

        var transport = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        Button Btn(string text, Action a, float weight)
        {
            var b = UiUtil.StyleBtn(c, new Button(c) { Text = text, Focusable = true });
            b.Click += (_, _) => a();
            transport.AddView(b, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, weight));
            return b;
        }
        _prev = Btn("⏮", () => _host.NsfPrevious(), 1);
        _play = Btn("⏸", () => _host.NsfTogglePlay(), 1.4f);
        _next = Btn("⏭", () => _host.NsfNext(), 1);
        _play.TextSize = 22; _prev.TextSize = 20; _next.TextSize = 20;
        AddView(transport, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = P(4) });

        var extra = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        _repeat = UiUtil.StyleBtn(c, new Button(c));
        _repeat.Click += (_, _) =>
        {
            var r = (NsfRepeat)(((int)_host.NsfRepeatMode + 1) % 3);
            _host.SetNsfRepeat(r);
            RepeatChanged?.Invoke(r);
            _repeat.Text = RepeatNames[(int)r];
        };
        _export = UiUtil.StyleBtn(c, new Button(c) { Text = "Export WAV…" });
        _export.Click += (_, _) => ExportRequested?.Invoke();
        _ab = UiUtil.StyleBtn(c, new Button(c) { Text = "A–B" });
        _ab.Click += (_, _) =>
        {
            _host.NsfDoQuiet(p =>
            {
                if (p.Looping) p.ClearLoop();
                else if (p.LoopA == null) p.SetLoopA(p.ElapsedMs);
                else p.SetLoopB(p.ElapsedMs);
            });
            Refresh();
        };
        _exportClip = UiUtil.StyleBtn(c, new Button(c) { Text = "Export clip…", Enabled = false });
        _exportClip.Click += (_, _) => { if (_host.Nsf is { Looping: true } lp) ExportClipRequested?.Invoke(lp.LoopA!.Value, lp.LoopB!.Value); };
        extra.AddView(_repeat, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        extra.AddView(_ab, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 0.8f));
        extra.AddView(_exportClip, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        extra.AddView(_export, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        AddView(extra, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var scroll = new HorizontalScrollView(c);
        _channels = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        scroll.AddView(_channels);
        AddView(scroll, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }

    /// <summary>Shows a (new) NSF.</summary>
    public void Bind(NsfPlayer p)
    {
        _bound = p;
        _shown = -1;
        var f = p.File;
        _title.Text = f.Title.Length > 0 ? f.Title : System.IO.Path.GetFileNameWithoutExtension(_host.RomName ?? "NSF");
        _artist.Text = f.Artist.Length > 0 ? f.Artist : "Unknown artist";
        _copyright.Text = f.Copyright + (f.Ripper.Length > 0 ? "  (ripped by " + f.Ripper + ")" : "");
        var chips = Enum.GetValues<NsfChips>().Where(ch => ch != NsfChips.None && ch != NsfChips.Vt02 && (f.Chips & ch) != 0).ToList();
        _info.Text = $"{(f.IsNsfe ? "NSFe" : f.Version >= 2 ? "NSF2" : "NSF")} · {f.SongCount} song{(f.SongCount == 1 ? "" : "s")} · "
            + (_host.Nes.Region == NesCore.Region.Pal ? "PAL" : "NTSC")
            + (chips.Count > 0 ? " · " + string.Join(" + ", chips.Select(ChipName)) : "")
            + (f.Text.Length > 0 ? "\n" + f.Text : "");

        var items = new List<string>();
        for (int i = 0; i < p.Order.Length; i++)
        {
            int song = p.Order[i];
            string label = f.TrackLabel(song);
            string? author = song < f.TrackAuthors.Length ? f.TrackAuthors[song] : null;
            if (!string.IsNullOrWhiteSpace(author)) label += " — " + author;
            string len = p.HasKnownLength(song) ? "   " + NsfPlayer.FormatTime(p.LengthMs(song)) : "";
            items.Add($"{i + 1}. {label}{len}");
        }
        _list.Adapter = new ArrayAdapter<string>(Context!, Android.Resource.Layout.SimpleListItemActivated1, items);

        _channels.RemoveAllViews();
        _switches.Clear();
        for (int i = 0; i < ApuNames.Length; i++) AddSwitch(ApuNames[i], i, NsfChips.None);
        foreach (var ch in chips) AddSwitch(ChipName(ch), -1, ch);
        _repeat.Text = RepeatNames[(int)p.Repeat];
        Refresh();
    }

    void AddSwitch(string name, int apuBit, NsfChips chip)
    {
        var box = new CheckBox(Context) { Text = name, Checked = true };
        UiUtil.StyleCheck(Context!, box); // the control tokens (NesCore.Branding.ControlTokens)
        box.SetTextColor(Color.White);
        box.CheckedChange += (_, _) =>
        {
            if (_syncing) return;
            int apu = 0, chips = 0;
            foreach (var (b, bit, c) in _switches)
                if (!b.Checked) { if (bit >= 0) apu |= 1 << bit; else chips |= (int)c; }
            _host.SetNsfMutes(apu, chips);
        };
        _channels.AddView(box);
        _switches.Add((box, apuBit, chip));
    }

    static string ChipName(NsfChips c) => c switch
    {
        NsfChips.Vrc6 => "VRC6", NsfChips.Vrc7 => "VRC7", NsfChips.Fds => "FDS", NsfChips.Mmc5 => "MMC5",
        NsfChips.N163 => "N163", NsfChips.Sunsoft5B => "5B", _ => c.ToString(),
    };

    protected override void OnVisibilityChanged(View changedView, ViewStates visibility)
    {
        base.OnVisibilityChanged(changedView, visibility);
        if (visibility == ViewStates.Visible && !_ticking) { _ticking = true; Post(_tick); }
    }

    void Tick()
    {
        if (Visibility != ViewStates.Visible || _host.Nsf == null || !IsAttachedToWindow) { _ticking = false; return; }
        Refresh();
        PostDelayed(_tick, 200);
    }

    /// <summary>Puts the D-pad focus on play / pause (the screen was opened from a remote or controller).</summary>
    public void FocusDefault() => _play.RequestFocus();

    /// <summary>Updates position, current track, play state and channel switches from the player.</summary>
    public void Refresh()
    {
        var p = _host.Nsf;
        if (p == null) return;
        if (p != _bound) { Bind(p); return; }
        int idx = p.Index;
        if (idx != _shown && idx < (_list.Adapter?.Count ?? 0))
        {
            _shown = idx;
            _list.SetItemChecked(idx, true);
            _list.SmoothScrollToPosition(idx);
        }
        double el = p.ElapsedMs, total = p.TotalMs(p.Song);
        var scan = p.Scan;
        if (scan is { Done: true, EndMs: > 0 }) total = Math.Max(total, scan.EndMs);
        bool loopOne = p.Repeat == NsfRepeat.One;
        _time.Text = NsfPlayer.FormatTime(_bar.Dragging ? _bar.DragMs : el) + (loopOne ? " / ∞" : " / " + NsfPlayer.FormatTime(total));
        int buckets = scan?.CopyOutline(_outPeaks, _outClips) ?? 0;
        if (scan == null) { _outPeaks.Clear(); _outClips.Clear(); }
        _bar.Set(total, el, p.LoopA, p.LoopB, _outPeaks, _outClips, buckets);
        _ab.Text = p.Looping ? "Clear A–B" : p.LoopA != null ? "Set B" : "A–B";
        _exportClip.Enabled = p.Looping;
        long now = Java.Lang.JavaSystem.CurrentTimeMillis();
        if (p.ClipCount < _lastClipCount) _lastClipCount = 0;
        if (p.ClipCount > _lastClipCount) { _lastClipCount = p.ClipCount; _clipLitUntil = now + 1500; }
        bool lit = now < _clipLitUntil;
        _clipLight.SetBackgroundColor(lit ? Color.Rgb(0xE0, 0x30, 0x30) : Color.Rgb(0x30, 0x34, 0x3C));
        _clipLight.SetTextColor(lit ? Color.White : Color.Rgb(0x90, 0x90, 0x90));
        string play = _host.NsfPlaying ? "⏸" : "▶";
        if (_play.Text != play) _play.Text = play;
        _syncing = true;
        int mm = _host.Nes.Apu.MuteMask, cm = p.Mapper.ChipMuteMask;
        foreach (var (b, bit, c) in _switches)
        {
            bool on = bit >= 0 ? (mm & (1 << bit)) == 0 : (cm & (int)c) == 0;
            if (b.Checked != on) b.Checked = on;
        }
        _syncing = false;
    }

    /// <summary>Scrub bar: level outline (played part brighter), red clip marks, the A-B region, the play head; drag to seek.</summary>
    sealed class ScrubBar : View
    {
        double _total = 1, _pos;
        double? _a, _b;
        float[] _peaks = Array.Empty<float>();
        int[] _clips = Array.Empty<int>();
        int _count;
        long _lastSeek;
        readonly Paint _paint = new() { AntiAlias = false };
        public bool Dragging { get; private set; }
        public double DragMs { get; private set; }
        public event Action<double, bool>? Scrub;

        /// <summary>Focusable, so a remote or controller can seek: D-pad left / right = 5 s back / ahead.</summary>
        public ScrubBar(Context c) : base(c) { Focusable = true; }

        public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
        {
            int dir = keyCode == Keycode.DpadLeft ? -1 : keyCode == Keycode.DpadRight ? 1 : 0;
            if (dir == 0) return base.OnKeyDown(keyCode, e);
            DragMs = Math.Clamp(_pos + dir * 5000.0, 0, _total);
            _lastSeek = 0;
            Seek(true);
            return true;
        }

        public void Set(double total, double pos, double? a, double? b, List<float> peaks, List<int> clips, int count)
        {
            _total = Math.Max(1, total); _pos = pos; _a = a; _b = b;
            if (count != _count) { _count = count; _peaks = peaks.ToArray(); _clips = clips.ToArray(); }
            Invalidate();
        }

        double MsAt(float x) => Math.Clamp(x / Math.Max(1, Width), 0, 1) * _total;
        float XAt(double ms) => (float)(Math.Clamp(ms / _total, 0, 1) * Width);

        public override bool OnTouchEvent(MotionEvent? e)
        {
            if (e == null) return false;
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                    Dragging = true; DragMs = MsAt(e.GetX()); Seek(false); return true;
                case MotionEventActions.Move:
                    if (!Dragging) return false;
                    DragMs = MsAt(e.GetX()); Seek(false); return true;
                case MotionEventActions.Up:
                    if (!Dragging) return false;
                    Dragging = false; DragMs = MsAt(e.GetX()); Seek(true); return true;
                case MotionEventActions.Cancel:
                    Dragging = false; Invalidate(); return true;
            }
            return base.OnTouchEvent(e);
        }

        void Seek(bool final)
        {
            long now = Java.Lang.JavaSystem.CurrentTimeMillis();
            Invalidate();
            if (!final && now - _lastSeek < 120) return; // live scrubbing, throttled
            _lastSeek = now;
            Scrub?.Invoke(DragMs, final);
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            int w = Width, h = Height;
            float mid = h / 2f, half = h / 2f - 2;
            _paint.Color = Color.Rgb(0x1C, 0x20, 0x28);
            canvas.DrawRect(0, 0, w, h, _paint);
            if (_a is double a)
            {
                float xa = XAt(a), xb = _b is double b && b > a ? XAt(b) : xa;
                _paint.Color = Color.Rgb(0x30, 0x40, 0x80);
                if (xb > xa) canvas.DrawRect(xa, 0, xb, h, _paint);
                _paint.Color = Color.Rgb(0x70, 0x90, 0xFF);
                canvas.DrawRect(xa - 1.5f, 0, xa + 1.5f, h, _paint);
                if (xb > xa) canvas.DrawRect(xb - 1.5f, 0, xb + 1.5f, h, _paint);
            }
            float xPos = XAt(Dragging ? DragMs : _pos);
            double bucketsPerPx = _total / NsfTrackScan.BucketMs / Math.Max(1, w);
            for (int x = 0; x < w; x++)
            {
                int b0 = (int)(x * bucketsPerPx), b1 = Math.Max(b0 + 1, (int)((x + 1) * bucketsPerPx));
                if (b0 >= _count) { _paint.Color = Color.Rgb(0x38, 0x40, 0x4C); canvas.DrawRect(x, mid - 0.5f, x + 1, mid + 0.5f, _paint); continue; }
                float pk = 0; bool clip = false;
                for (int i = b0; i < b1 && i < _count; i++) { pk = Math.Max(pk, _peaks[i]); clip |= _clips[i] > 0; }
                float hh = Math.Max(1, Math.Min(1f, pk) * half);
                _paint.Color = x < xPos ? Color.Rgb(0x60, 0xC0, 0xF0) : Color.Rgb(0x50, 0x70, 0x88);
                canvas.DrawRect(x, mid - hh, x + 1, mid + hh, _paint);
                if (clip) { _paint.Color = Color.Rgb(0xFF, 0x40, 0x40); canvas.DrawRect(x, 0, x + 1, 5, _paint); }
            }
            _paint.Color = Color.White;
            canvas.DrawRect(xPos - 1.5f, 0, xPos + 1.5f, h, _paint);
        }
    }
}
