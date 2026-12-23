using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore.Music;
using NesCore.Nsf;

namespace NesAndroid;

/// <summary>
/// Player screen shown over the (unused) game picture while the music player runs (GBS, VGM / VGZ, SPC, SID, HES, KSS, SAP, GSF):
/// the playing track's tags, the track list (tap to play), position and a seek bar, transport (previous, play / pause, next),
/// shuffle and repeat. Refreshes itself 5 times a second while visible.
/// </summary>
public sealed class MusicPlayerScreen : LinearLayout
{
    static readonly string[] RepeatNames = { "Repeat: off", "Repeat: list", "Repeat: track" };
    readonly EmulatorHost _host;
    readonly TextView _title, _artist, _info, _time;
    readonly SeekBar _seek;
    readonly ListView _list;
    readonly Button _prev, _play, _next, _repeat, _shuffle;
    readonly Action _tick;
    int _shown = -2, _count = -1;
    bool _ticking, _dragging;

    public MusicPlayerScreen(Context c, EmulatorHost host) : base(c)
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
            AddView(t, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            return t;
        }
        _title = Text(22, Color.White, TypefaceStyle.Bold);
        _artist = Text(16, Color.Rgb(0xD0, 0xD0, 0xD0));
        _info = Text(12, Color.Rgb(0x90, 0x90, 0x98));

        _list = new ListView(c) { ChoiceMode = ChoiceMode.Single };
        _list.ItemClick += (_, e) => _host.MusicPlay(e.Position);
        AddView(_list, new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f) { TopMargin = P(8) });

        var posRow = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        _time = new TextView(c) { TextSize = 15, Typeface = Typeface.Monospace };
        _time.SetTextColor(Color.White);
        posRow.AddView(_time, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = P(10), Gravity = GravityFlags.CenterVertical });
        _seek = new SeekBar(c) { Max = 1000 };
        _seek.StartTrackingTouch += (_, _) => _dragging = true;
        _seek.StopTrackingTouch += (_, _) =>
        {
            _dragging = false;
            int total = _host.Music.Player.TotalMs;
            if (total > 0) { double ms = _seek.Progress / 1000.0 * total; _host.WithMusic(p => p.Seek(ms)); }
        };
        posRow.AddView(_seek, new LayoutParams(0, P(44), 1f) { Gravity = GravityFlags.CenterVertical });
        AddView(posRow, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = P(6) });

        var transport = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        Button Btn(LinearLayout row, string text, Action a, float weight)
        {
            var b = new Button(c) { Text = text, Focusable = true };
            b.SetAllCaps(false);
            b.Click += (_, _) => a();
            row.AddView(b, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, weight));
            return b;
        }
        _prev = Btn(transport, "⏮", () => { _host.WithMusic(p => p.Previous()); _host.UserPaused = false; }, 1);
        _play = Btn(transport, "⏸", () => _host.MusicTogglePlay(), 1.4f);
        _next = Btn(transport, "⏭", () => { _host.WithMusic(p => p.Next()); _host.UserPaused = false; }, 1);
        _play.TextSize = 22; _prev.TextSize = 20; _next.TextSize = 20;
        AddView(transport, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = P(4) });

        var extra = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        _shuffle = Btn(extra, "Shuffle: off", () => { _host.WithMusic(p => p.Shuffle = !p.Shuffle); Refresh(); }, 1);
        _repeat = Btn(extra, RepeatNames[0], () => { _host.WithMusic(p => p.Repeat = (NsfRepeat)(((int)p.Repeat + 1) % 3)); Refresh(); }, 1);
        AddView(extra, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }

    /// <summary>Shows the music player's list (after a load).</summary>
    public void Bind()
    {
        _shown = -2;
        _count = -1;
        Refresh();
    }

    protected override void OnVisibilityChanged(View changedView, ViewStates visibility)
    {
        base.OnVisibilityChanged(changedView, visibility);
        if (visibility == ViewStates.Visible && !_ticking) { _ticking = true; Post(_tick); }
    }

    void Tick()
    {
        if (Visibility != ViewStates.Visible || !_host.MusicActive || !IsAttachedToWindow) { _ticking = false; return; }
        Refresh();
        PostDelayed(_tick, 200);
    }

    /// <summary>Puts the D-pad focus on play / pause.</summary>
    public void FocusDefault() => _play.RequestFocus();

    public void Refresh()
    {
        // the emulation thread changes the list and the track: the player is read under its lock (a snapshot), the views are set after
        int count, index, total;
        double el;
        bool unknown, shuffle, changed;
        NsfRepeat repeat;
        string title = "", artist = "", info = "";
        List<string>? rows = null;
        var p = _host.Music.Player;
        lock (_host.EmuLock)
        {
            count = p.Entries.Count;
            index = p.Index;
            if (count != _count)
                rows = p.Entries.Select((e, i) => $"{i + 1}. {p.TitleOf(e)}" + (e.LengthMs >= 0 ? "  " + MusicPlaylist.FormatTime(e.LengthMs) : "")).ToList();
            changed = index != _shown || rows != null;
            if (changed)
            {
                var e = p.Current;
                var tags = p.Engine?.Tags;
                title = e == null ? "Music player" : p.TitleOf(e);
                artist = tags == null ? "" : string.Join(" · ", new[] { tags.Artist, tags.Game }.Where(s => s.Length > 0));
                info = tags == null ? "" : $"{tags.Format} · {NesCore.Systems.ConsoleSystems.Name(tags.System)} · {tags.Chips}"
                    + (tags.Copyright.Length > 0 ? " · " + tags.Copyright : "");
            }
            el = p.ElapsedMs;
            total = p.TotalMs;
            unknown = p.UnknownLength;
            shuffle = p.Shuffle;
            repeat = p.Repeat;
        }
        if (rows != null)
        {
            _list.Adapter = new ArrayAdapter<string>(Context!, Android.Resource.Layout.SimpleListItemActivated1, rows);
            _count = rows.Count;
            _shown = -2;
        }
        if (changed)
        {
            _shown = index;
            if (index >= 0 && index < _count) { _list.SetItemChecked(index, true); _list.SmoothScrollToPosition(index); }
            _title.Text = title;
            _artist.Text = artist;
            _info.Text = info;
        }
        _time.Text = MusicPlaylist.FormatTime((int)el) + (unknown ? "" : " / " + MusicPlaylist.FormatTime(total));
        if (!_dragging && total > 0) _seek.Progress = Math.Clamp((int)(el * 1000 / total), 0, 1000);
        _play.Text = _host.MusicPlaying ? "⏸" : "▶";
        _shuffle.Text = shuffle ? "Shuffle: on" : "Shuffle: off";
        _repeat.Text = RepeatNames[(int)repeat];
    }
}
