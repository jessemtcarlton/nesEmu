using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using NesCore.Nsf;

namespace NesAndroid;

/// <summary>
/// Player screen shown over the (unused) game picture while an NSF / NSFe is loaded: title / artist / copyright, the
/// track list (playlist order, labels, lengths; tap to play), position, transport buttons (previous, play/pause, next),
/// repeat mode, channel switches (2A03 channels + the file's expansion chips) and WAV export of the current track.
/// Refreshes itself 5x per second while visible.
/// </summary>
public sealed class NsfPlayerScreen : LinearLayout
{
    static readonly string[] ApuNames = { "Pulse 1", "Pulse 2", "Triangle", "Noise", "DMC" };
    static readonly string[] RepeatNames = { "Repeat: off", "Repeat: list", "Repeat: track" };

    readonly EmulatorHost _host;
    readonly TextView _title, _artist, _copyright, _info, _time;
    readonly ProgressBar _progress;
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
        _progress = new ProgressBar(c, null, Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 1000 };
        posRow.AddView(_progress, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { Gravity = GravityFlags.CenterVertical });
        AddView(posRow, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = P(6) });

        var transport = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        Button Btn(string text, Action a, float weight)
        {
            var b = new Button(c) { Text = text, Focusable = true };
            b.SetAllCaps(false);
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
        _repeat = new Button(c); _repeat.SetAllCaps(false);
        _repeat.Click += (_, _) =>
        {
            var r = (NsfRepeat)(((int)_host.NsfRepeatMode + 1) % 3);
            _host.SetNsfRepeat(r);
            RepeatChanged?.Invoke(r);
            _repeat.Text = RepeatNames[(int)r];
        };
        _export = new Button(c) { Text = "Export WAV…" }; _export.SetAllCaps(false);
        _export.Click += (_, _) => ExportRequested?.Invoke();
        extra.AddView(_repeat, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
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
        bool loopOne = p.Repeat == NsfRepeat.One;
        _time.Text = NsfPlayer.FormatTime(el) + (loopOne ? " / ∞" : " / " + NsfPlayer.FormatTime(total));
        _progress.Progress = loopOne || total <= 0 ? 0 : (int)Math.Clamp(el / total * 1000, 0, 1000);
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
}
