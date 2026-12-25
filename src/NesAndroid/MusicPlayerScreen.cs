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
    readonly TextView _editInfo;
    readonly Action _tick;
    int _shown = -2, _count = -1;
    int _sel = -1; // the row the list edits act on (long-press a track); -1: the playing track
    bool _ticking, _dragging;

    /// <summary>The file part of the list's editing (MainActivity.Playlists.cs): add the playing track to a playlist file, save the list as a
    /// playlist file, open a playlist.</summary>
    public Action? AddToPlaylistRequested, SaveListRequested, OpenListRequested;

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
        _list.ItemLongClick += (_, e) => { _sel = e.Position; Refresh(); };
        AddView(_list, new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f) { TopMargin = P(8) });
        _editInfo = Text(12, Color.Rgb(0x90, 0x90, 0x98));

        var posRow = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        _time = new TextView(c) { TextSize = 15, Typeface = Typeface.Monospace };
        _time.SetTextColor(Color.White);
        posRow.AddView(_time, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = P(10), Gravity = GravityFlags.CenterVertical });
        _seek = new SeekBar(c) { Max = 1000 };
        _seek.StartTrackingTouch += (_, _) => _dragging = true;
        _seek.StopTrackingTouch += (_, _) =>
        {
            _dragging = false;
            int total;
            lock (_host.EmuLock) total = _host.Music.Player.TotalMs;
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
        _prev = Btn(transport, "⏮", () => { _ = MusicPlayer.RunStepAsync(_host.WithMusic, p => p.PreviousTarget, p => p.Previous()); _host.UserPaused = false; }, 1);
        _play = Btn(transport, "⏸", () => _host.MusicTogglePlay(), 1.4f);
        _next = Btn(transport, "⏭", () => { _ = MusicPlayer.RunStepAsync(_host.WithMusic, p => p.NextTarget, p => p.Next()); _host.UserPaused = false; }, 1);
        _play.TextSize = 22; _prev.TextSize = 20; _next.TextSize = 20;
        AddView(transport, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = P(4) });

        var extra = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        _shuffle = Btn(extra, "Shuffle: off", () => { _host.WithMusic(p => p.Shuffle = !p.Shuffle); Refresh(); }, 1);
        _repeat = Btn(extra, RepeatNames[0], () => { _host.WithMusic(p => p.Repeat = (NsfRepeat)(((int)p.Repeat + 1) % 3)); Refresh(); }, 1);
        AddView(extra, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // the list's editing: the selected row (long-press; else the playing track) moves, goes, is renamed; the file part is the app's
        var edit = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        Btn(edit, "Up", () => EditList((p, i) => { if (i > 0) { p.Move(i, i - 1); _sel = i - 1; } }), 1);
        Btn(edit, "Down", () => EditList((p, i) => { if (i < p.Entries.Count - 1) { p.Move(i, i + 1); _sel = i + 1; } }), 1);
        Btn(edit, "Remove", () => EditList((p, i) => { p.RemoveAt(i); _sel = -1; }), 1);
        Btn(edit, "Rename", RenameSelected, 1);
        AddView(edit, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = P(4) });
        var files = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        Btn(files, "Add to playlist", () => AddToPlaylistRequested?.Invoke(), 1);
        Btn(files, "Save list", () => SaveListRequested?.Invoke(), 1);
        Btn(files, "Open list", () => OpenListRequested?.Invoke(), 1);
        AddView(files, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }

    /// <summary>The row an edit acts on: the selected one, else the playing track (under the emulation lock: the caller holds it).</summary>
    int SelectedRow(MusicPlayer p) => _sel >= 0 && _sel < p.Entries.Count ? _sel : p.Index;

    /// <summary>Changes the list at the selected row (under the emulation lock), then shows the list again.</summary>
    void EditList(Action<MusicPlayer, int> change)
    {
        _host.WithMusic(p =>
        {
            int i = SelectedRow(p);
            if (i >= 0 && i < p.Entries.Count) { change(p, i); p.Modified = true; }
        });
        Bind();
    }

    /// <summary>Asks for a new title of the selected track (an empty one is the file's own title).</summary>
    void RenameSelected()
    {
        // the track is the one chosen when the dialog opens: a list that changes while it is open does not rename another track
        MusicEntry? entry = null;
        string? title = null;
        lock (_host.EmuLock)
        {
            var p = _host.Music.Player;
            int i = SelectedRow(p);
            if (i >= 0 && i < p.Entries.Count) { entry = p.Entries[i]; title = p.TitleOf(entry); }
        }
        if (entry == null || title == null) { Toast.MakeText(Context!, "Choose a track first (long-press it).", ToastLength.Short)!.Show(); return; }
        var box = new EditText(Context!) { Text = title };
        new AlertDialog.Builder(Context!)!.SetTitle("Rename track")!.SetView(box)!
            .SetPositiveButton("OK", (_, _) => RenameEntry(entry, box.Text ?? ""))!
            .SetNegativeButton("Cancel", (_, _) => { })!.Show();
    }

    /// <summary>Renames the track that was chosen (its place in the list may have moved; a track no longer in the list is not renamed).</summary>
    void RenameEntry(MusicEntry entry, string title)
    {
        _host.WithMusic(p =>
        {
            int i = p.Entries.FindIndex(x => ReferenceEquals(x, entry));
            if (i >= 0) { p.Rename(i, title); p.Modified = true; }
        });
        Bind();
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
        // the emulation thread changes the list and the track: the snapshot (and the rows, when the list changed) is read under the
        // lock, and the views are set after it
        MusicSnapshot s;
        bool playing;
        List<string>? rows = null;
        string edit;
        var p = _host.Music.Player;
        lock (_host.EmuLock)
        {
            s = p.Snapshot();
            playing = _host.MusicPlaying;
            // the rows again when the list changed, and when the track did (a track that failed to play marks its row missing)
            if (s.Count != _count || s.Index != _shown)
                rows = p.Entries.Select((e, i) => $"{i + 1}. {p.TitleOf(e)}" + (e.LengthMs >= 0 ? "  " + MusicPlaylist.FormatTime(e.LengthMs) : "")
                    + (e.Error != null ? "  (missing or refused)" : "")).ToList();
            int sel = SelectedRow(p);
            edit = sel >= 0 && sel < p.Entries.Count
                ? (_sel >= 0 ? "Selected: " : "Track: ") + $"{sel + 1}. {p.TitleOf(p.Entries[sel])}" + (p.Entries[sel].Error != null ? " (missing or refused)" : "")
                : "";
        }
        _editInfo.Text = edit.Length > 0 ? edit : "Long-press a track to choose it for Up, Down, Remove and Rename.";
        if (rows != null)
        {
            _list.Adapter = new ArrayAdapter<string>(Context!, Android.Resource.Layout.SimpleListItemActivated1, rows);
            _count = rows.Count;
            _shown = -2;
        }
        bool changed = s.Index != _shown || rows != null;
        if (changed)
        {
            _shown = s.Index;
            if (s.Index >= 0 && s.Index < _count) { _list.SetItemChecked(s.Index, true); _list.SmoothScrollToPosition(s.Index); }
            _title.Text = s.Title;
            _artist.Text = s.Artist;
            _info.Text = s.Info;
        }
        string seeking = s.SeekFraction < 1 ? $"Seeking {(int)(s.SeekFraction * 100)}%   " : "";
        _time.Text = seeking + MusicPlaylist.FormatTime((int)s.ElapsedMs) + (s.UnknownLength ? "" : " / " + MusicPlaylist.FormatTime(s.TotalMs));
        if (!_dragging && s.TotalMs > 0) _seek.Progress = Math.Clamp((int)(s.ElapsedMs * 1000 / s.TotalMs), 0, 1000);
        _play.Text = playing ? "⏸" : "▶";
        _shuffle.Text = s.Shuffle ? "Shuffle: on" : "Shuffle: off";
        _repeat.Text = RepeatNames[(int)s.Repeat];
    }
}
