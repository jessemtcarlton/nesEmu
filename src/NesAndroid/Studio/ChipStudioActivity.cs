using System.Globalization;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using MusicCore.Studio;
using NesCore.ChipStudio;

namespace NesAndroid.Studio;

/// <summary>
/// The chip studio on Android (Menu > Debugger and viewers > Chip studio): MusicCore's tracker, simplified for a phone. Four pages:
/// Pattern (the grid, <see cref="PatternView"/>, with a note keyboard and a hex pad under it), Order (the order list and its edits),
/// Instruments (the chip's settings, envelope, arpeggio and wave) and Mixer (volume, pan and mute per chip). Play / Stop through its
/// own sound output (<see cref="StudioAudio"/>); songs open and save as .brsong; MIDI import from a file picker; WAV, VGM and NSF
/// exports through the share sheet (ChipStudioActivity.Files.cs). Independent of the running game; the song is kept between visits
/// (an autosave in the app's folder), so leaving the screen loses nothing.
/// </summary>
[Activity(Label = "Chip studio", Theme = "@style/BeamRacer",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified, WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed partial class ChipStudioActivity : Activity
{
    static readonly string[] Pages = ["Pattern", "Order", "Instruments", "Mixer"];
    static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
    readonly object _lock = new();
    Song _song = Song.New(ChipKind.Apu2A03);
    StudioCursor _cursor = null!;
    PatternView _grid = null!;
    SongPlayer? _player;
    StudioAudio? _audio;
    FrameLayout _page = null!;
    View[] _pages = null!;
    Button[] _pageButtons = null!;
    Button _play = null!;
    TextView _status = null!, _octave = null!, _step = null!, _instrument = null!, _patternInfo = null!;
    LinearLayout _notePad = null!, _hexPad = null!, _orderList = null!, _instList = null!, _instEdit = null!, _mixer = null!;
    int _orderSel, _instSel;
    float _d;
    Handler? _handler;
    Java.Lang.Runnable? _follow;

    protected override void AttachBaseContext(Android.Content.Context? @base) => base.AttachBaseContext(Tv.Wrap(@base)); // larger text on a TV

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _d = Resources!.DisplayMetrics!.Density;
        LoadAutosave();
        _cursor = new StudioCursor(_song);
        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetPadding(P(6), P(4), P(6), P(4));
        var frame = new FrameLayout(this); // the system bars' insets go on the frame, so the root keeps its own padding
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        frame.AddView(root, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        var title = UiUtil.TitleText(this, "Chip studio", 20);
        root.AddView(HelpActivity.TitleRow(this, title, NesCore.Help.HelpTopics.AndroidChipStudio));

        var top = Row();
        _play = Btn(top, "Play", () => { if (_audio != null) Stop(); else Play(fromCursor: false); });
        Btn(top, "From row", () => Play(fromCursor: true));
        Btn(top, "File…", ShowFileMenu);
        Btn(top, "Chips…", ShowChipsMenu);
        root.AddView(top);

        var tabs = Row();
        _pageButtons = new Button[Pages.Length];
        for (int i = 0; i < Pages.Length; i++) { int k = i; _pageButtons[i] = Btn(tabs, Pages[i], () => ShowPage(k)); }
        root.AddView(tabs);

        _status = UiUtil.Mono(this, 11);
        _status.SetTextColor(UiUtil.Warn);
        root.AddView(_status);

        _page = new FrameLayout(this);
        root.AddView(_page, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        _pages = [BuildPatternPage(), BuildOrderPage(), BuildInstrumentPage(), BuildMixerPage()];
        SetContentView(frame);
        Tv.Setup(this);
        _handler = new Handler(Looper.MainLooper!);
        _follow = new Java.Lang.Runnable(Follow);
        ShowPage(savedInstanceState?.GetInt("page", 0) ?? 0);
        SongChanged(keepCursor: false);
    }

    int P(float dp) => (int)(dp * _d);

    LinearLayout Row() => new(this) { Orientation = Android.Widget.Orientation.Horizontal };

    Button Btn(LinearLayout row, string text, Action click, float weight = 1f)
    {
        var b = UiUtil.Btn(this, text);
        b.SetPadding(P(4), b.PaddingTop, P(4), b.PaddingBottom);
        b.Click += (_, _) => click();
        row.AddView(b, new LinearLayout.LayoutParams(weight > 0 ? 0 : ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, weight) { RightMargin = P(3), BottomMargin = P(3) });
        return b;
    }

    TextView Text(string text, float sp = 13)
    {
        var t = UiUtil.Label(this, sp);
        t.Text = text;
        return t;
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        outState.PutInt("page", Array.IndexOf(_pages, _page.ChildCount > 0 ? _page.GetChildAt(0) : null));
    }

    protected override void OnPause()
    {
        Stop();
        SaveAutosave();
        base.OnPause();
    }

    void ShowPage(int i)
    {
        i = Math.Clamp(i, 0, _pages.Length - 1);
        _page.RemoveAllViews();
        _page.AddView(_pages[i], new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        for (int k = 0; k < _pageButtons.Length; k++) UiUtil.Select(this, _pageButtons[k], k == i);
        if (i == 1) ShowOrder();
        if (i == 2) ShowInstruments();
        if (i == 3) ShowMixer();
    }

    /// <summary>Everything shown again after the song changed (another song, chips added or removed).</summary>
    void SongChanged(bool keepCursor)
    {
        if (!keepCursor) _cursor.Song = _song;
        _orderSel = Math.Clamp(_orderSel, 0, Math.Max(0, _song.Order.Count - 1));
        _instSel = Math.Clamp(_instSel, 0, Math.Max(0, _song.Instruments.Count - 1));
        _cursor.Instrument = _instSel;
        if (_song.Order.Count > 0) _cursor.ShowPattern(_song.Order[_orderSel]);
        UpdatePatternInfo();
        _grid.Invalidate();
        ShowOrder();
        ShowInstruments();
        ShowMixer();
    }

    // ---------------------------------------------------------------- the pattern page

    View BuildPatternPage()
    {
        var page = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        var info = Row();
        Btn(info, "‹", () => StepPattern(-1), 0);
        _patternInfo = Text("", 12);
        _patternInfo.Gravity = GravityFlags.Center;
        info.AddView(_patternInfo, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
        Btn(info, "›", () => StepPattern(1), 0);
        page.AddView(info);
        _grid = new PatternView(this, _cursor, _lock);
        _grid.Changed += () => { UpdatePad(); UpdatePatternInfo(); };
        page.AddView(_grid, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        var settings = Row();
        Btn(settings, "Oct−", () => { _cursor.Octave = Math.Max(0, _cursor.Octave - 1); UpdatePad(); });
        _octave = Text("", 12); _octave.Gravity = GravityFlags.Center;
        settings.AddView(_octave, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
        Btn(settings, "Oct+", () => { _cursor.Octave = Math.Min(7, _cursor.Octave + 1); UpdatePad(); });
        Btn(settings, "Step", () => { _cursor.Step = (_cursor.Step + 1) % 5; UpdatePad(); });
        _step = Text("", 12); _step.Gravity = GravityFlags.Center;
        settings.AddView(_step, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
        Btn(settings, "Inst", () => { if (_song.Instruments.Count > 0) { _instSel = (_instSel + 1) % _song.Instruments.Count; _cursor.Instrument = _instSel; UpdatePad(); } });
        _instrument = Text("", 12); _instrument.Gravity = GravityFlags.Center;
        settings.AddView(_instrument, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
        page.AddView(settings);

        var moves = Row();
        Btn(moves, "▲", () => Move(-1, 0));
        Btn(moves, "▼", () => Move(1, 0));
        Btn(moves, "◀", () => Move(0, -1));
        Btn(moves, "▶", () => Move(0, 1));
        Btn(moves, "Off", () => Edit(c => c.OffKey()));
        Btn(moves, "Del", () => Edit(c => c.DeleteKey()));
        page.AddView(moves);

        // the note keyboard (the note column) and the hex pad (the other columns): the one for the cursor's column is shown
        _notePad = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        foreach (int octaveUp in new[] { 1, 0 })
        {
            var sharps = Row(); var naturals = Row();
            int[] nat = [0, 2, 4, 5, 7, 9, 11], sh = [1, 3, -1, 6, 8, 10, -1];
            for (int i = 0; i < 7; i++)
            {
                int n = nat[i] + octaveUp * 12;
                Btn(naturals, NoteNames[nat[i]] + (octaveUp > 0 ? "'" : ""), () => Edit(c => c.NoteKey(n)));
                if (sh[i] >= 0)
                {
                    int s = sh[i] + octaveUp * 12;
                    Btn(sharps, NoteNames[sh[i]] + (octaveUp > 0 ? "'" : ""), () => Edit(c => c.NoteKey(s)));
                }
                else sharps.AddView(new View(this), new LinearLayout.LayoutParams(0, 1, 1f));
            }
            _notePad.AddView(sharps);
            _notePad.AddView(naturals);
        }
        _hexPad = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        for (int r = 0; r < 2; r++)
        {
            var row = Row();
            for (int k = 0; k < 8; k++)
            {
                int digit = r * 8 + k;
                Btn(row, digit.ToString("X", CultureInfo.InvariantCulture), () => Edit(c => c.HexKey(digit)));
            }
            _hexPad.AddView(row);
        }
        page.AddView(_notePad);
        page.AddView(_hexPad);
        UpdatePad();
        return page;
    }

    void Move(int rows, int cols)
    {
        if (rows != 0) _cursor.MoveRows(rows);
        if (cols != 0) _cursor.MoveColumns(cols);
        _grid.Invalidate();
        UpdatePad();
    }

    void Edit(Action<StudioCursor> key)
    {
        lock (_lock) key(_cursor);
        _grid.Invalidate();
        UpdatePad();
    }

    void StepPattern(int delta)
    {
        if (_song.Order.Count == 0) return;
        _orderSel = Math.Clamp(_orderSel + delta, 0, _song.Order.Count - 1);
        _cursor.ShowPattern(_song.Order[_orderSel]);
        UpdatePatternInfo();
        _grid.Invalidate();
    }

    void UpdatePatternInfo()
    {
        if (_patternInfo == null) return;
        string track = "";
        if (_cursor.CanEdit)
        {
            var (chip, t) = _song.Locate(_cursor.Track);
            track = $" · {_song.Chips[chip].Name}: {ChipDriver.Layout(_song.Chips[chip].Kind, _song.Chips[chip].Variant)[t].Name}";
        }
        _patternInfo.Text = string.Create(CultureInfo.InvariantCulture, $"order {_orderSel:X2} · pattern {_cursor.Pattern:X2} · row {_cursor.Row:X2}{track}");
    }

    void UpdatePad()
    {
        if (_octave == null) return;
        _octave.Text = "octave " + _cursor.Octave.ToString(CultureInfo.InvariantCulture);
        _step.Text = "step " + _cursor.Step.ToString(CultureInfo.InvariantCulture);
        var inst = _song.InstrumentAt(_cursor.Instrument);
        _instrument.Text = inst == null ? "no instrument" : _cursor.Instrument.ToString("X2", CultureInfo.InvariantCulture) + " " + inst.Name;
        bool note = _cursor.Column == 0;
        _notePad.Visibility = note ? ViewStates.Visible : ViewStates.Gone;
        _hexPad.Visibility = note ? ViewStates.Gone : ViewStates.Visible;
        UpdatePatternInfo();
    }

    // ---------------------------------------------------------------- the order page

    View BuildOrderPage()
    {
        var page = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        var b1 = Row(); var b2 = Row(); var b3 = Row();
        Btn(b1, "New", () => Order(OrderEdit.New)); Btn(b1, "Repeat", () => Order(OrderEdit.Repeat)); Btn(b1, "Copy", () => Order(OrderEdit.Copy));
        Btn(b2, "Remove", () => Order(OrderEdit.Remove)); Btn(b2, "Up", () => Order(OrderEdit.Up)); Btn(b2, "Down", () => Order(OrderEdit.Down));
        Btn(b3, "Loop here", () => Order(OrderEdit.LoopHere)); Btn(b3, "Pattern +1", () => Order(OrderEdit.NextPattern)); Btn(b3, "Pattern −1", () => Order(OrderEdit.PreviousPattern));
        page.AddView(b1); page.AddView(b2); page.AddView(b3);
        var song = Row();
        Btn(song, "Speed", () => Ask("Speed (ticks a row, 1-32)", _song.Speed.ToString(CultureInfo.InvariantCulture), v => { if (int.TryParse(v, out int s)) lock (_lock) _song.Speed = Math.Clamp(s, 1, 32); ShowOrder(); }));
        Btn(song, "Ticks/s", () => Ask("Ticks a second (10-1000)", _song.TickHz.ToString("0.##", CultureInfo.InvariantCulture), v => { if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double t)) lock (_lock) _song.TickHz = Math.Clamp(t, 10, 1000); ShowOrder(); }));
        Btn(song, "Rows", () => Ask("Rows of the selected pattern (1-256)", _cursor.Rows.ToString(CultureInfo.InvariantCulture), v => { if (int.TryParse(v, out int r) && _song.Patterns.Count > 0) lock (_lock) _song.Patterns[_cursor.Pattern].Resize(Math.Clamp(r, 1, Song.MaxRows)); _cursor.ShowPattern(_cursor.Pattern); ShowOrder(); _grid.Invalidate(); }));
        Btn(song, "Title", () => Ask("Title", _song.Title, v => { _song.Title = v.Trim(); ShowOrder(); }));
        page.AddView(song);
        _orderList = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        var scroll = new ScrollView(this);
        scroll.AddView(_orderList);
        page.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        return page;
    }

    void Order(OrderEdit edit)
    {
        lock (_lock)
        {
            try { _orderSel = StudioEdit.Order(_song, edit, _orderSel); }
            catch (InvalidOperationException e) { _status.Text = e.Message; return; }
        }
        _cursor.ShowPattern(_song.Order[_orderSel]);
        ShowOrder();
        _grid.Invalidate();
    }

    void ShowOrder()
    {
        if (_orderList == null) return;
        _orderList.RemoveAllViews();
        _orderList.AddView(Text(string.Create(CultureInfo.InvariantCulture, $"{(_song.Title.Length > 0 ? _song.Title : "untitled")}: speed {_song.Speed}, {_song.TickHz:0.##} ticks/s, {_song.Patterns.Count} pattern{(_song.Patterns.Count == 1 ? "" : "s")}"), 12));
        for (int i = 0; i < _song.Order.Count; i++)
        {
            int k = i;
            var t = UiUtil.Mono(this, 13);
            t.Text = StudioEdit.OrderText(_song, i);
            t.SetPadding(P(8), P(10), P(8), P(10)); // a row a finger can hit
            t.SetBackgroundColor(i == _orderSel ? UiUtil.Panel : UiUtil.Bg);
            t.Click += (_, _) => { _orderSel = k; _cursor.ShowPattern(_song.Order[k]); ShowOrder(); _grid.Invalidate(); };
            _orderList.AddView(t);
        }
    }

    void Ask(string title, string value, Action<string> done)
    {
        var edit = UiUtil.StyleInput(this, new EditText(this) { Text = value });
        var box = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        box.SetPadding(P(16), P(8), P(16), 0);
        box.AddView(edit);
        var dlg = new AlertDialog.Builder(this).SetTitle(title)!.SetView(box)!
            .SetPositiveButton("OK", (_, _) => done(edit.Text ?? ""))!.SetNegativeButton("Cancel", (_, _) => { })!.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(this, dlg);
    }

    // ---------------------------------------------------------------- the instrument page

    View BuildInstrumentPage()
    {
        var page = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        var bar = Row();
        Btn(bar, "Add", () => { int i; lock (_lock) i = StudioEdit.AddInstrument(_song, _cursor.Track); if (i >= 0) { _instSel = i; ShowInstruments(); } });
        Btn(bar, "Copy", () =>
        {
            var inst = _song.InstrumentAt(_instSel);
            if (inst == null || _song.Instruments.Count >= Song.MaxInstruments) return;
            var c = inst.Clone();
            c.Name += " copy";
            lock (_lock) _song.Instruments.Add(c);
            _instSel = _song.Instruments.Count - 1;
            ShowInstruments();
        });
        Btn(bar, "Rename", () => { if (_song.InstrumentAt(_instSel) is { } inst) Ask("Rename instrument", inst.Name, v => { inst.Name = v.Trim(); ShowInstruments(); }); });
        page.AddView(bar);
        var scroll = new ScrollView(this);
        var inner = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        _instList = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        _instEdit = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        inner.AddView(_instList);
        inner.AddView(_instEdit);
        scroll.AddView(inner);
        page.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        return page;
    }

    void ShowInstruments()
    {
        if (_instList == null) return;
        _instList.RemoveAllViews();
        for (int i = 0; i < _song.Instruments.Count; i++)
        {
            int k = i;
            var t = UiUtil.Mono(this, 13);
            t.Text = string.Create(CultureInfo.InvariantCulture, $"{i:X2} {_song.Instruments[i].Name} ({SoundChips.Name(_song.Instruments[i].Kind)})");
            t.SetPadding(P(8), P(10), P(8), P(10));
            t.SetBackgroundColor(i == _instSel ? UiUtil.Panel : UiUtil.Bg);
            t.Click += (_, _) => { _instSel = k; _cursor.Instrument = k; ShowInstruments(); UpdatePad(); };
            _instList.AddView(t);
        }
        _instEdit.RemoveAllViews();
        var inst = _song.InstrumentAt(_instSel);
        if (inst == null) return;
        _instEdit.AddView(UiUtil.Header(this, "Settings of " + inst.Name));
        foreach (var (name, meaning) in Instrument.ParamNames(inst.Kind))
        {
            var row = Row();
            var label = Text(name, 13);
            label.ContentDescription = meaning;
            if (OperatingSystem.IsAndroidVersionAtLeast(26)) label.TooltipText = meaning;
            row.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var value = UiUtil.StyleInput(this, new EditText(this) { Text = inst.Get(name, 0).ToString(CultureInfo.InvariantCulture) }, mono: true);
            value.InputType = Android.Text.InputTypes.ClassNumber | Android.Text.InputTypes.NumberFlagSigned;
            string n = name;
            value.FocusChange += (_, e) =>
            {
                if (e.HasFocus) return;
                if (int.TryParse(value.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) lock (_lock) inst.Params[n] = v;
                value.Text = inst.Get(n, 0).ToString(CultureInfo.InvariantCulture);
            };
            row.AddView(value, new LinearLayout.LayoutParams(P(110), ViewGroup.LayoutParams.WrapContent));
            _instEdit.AddView(row);
            var caption = Text(meaning, 11);
            caption.SetTextColor(UiUtil.Dim);
            _instEdit.AddView(caption);
        }
        Sequence("Volume envelope (0-15 a tick)", inst.Envelope, 0, 15, Instrument.MaxSequence);
        Sequence("Arpeggio (semitones a tick)", inst.Arpeggio, -96, 96, Instrument.MaxSequence);
        if (StudioEdit.HasWave(inst.Kind))
        {
            _instEdit.AddView(UiUtil.Header(this, "Wave (32 values 0-63)"));
            var wave = UiUtil.StyleInput(this, new EditText(this) { Text = string.Join(' ', inst.Wave) }, multiLine: true, mono: true);
            wave.FocusChange += (_, e) =>
            {
                if (e.HasFocus) return;
                var values = StudioEdit.Numbers(wave.Text, 0, 63, Instrument.WaveLength);
                if (values.Count == Instrument.WaveLength) lock (_lock) values.CopyTo(inst.Wave);
                wave.Text = string.Join(' ', inst.Wave);
            };
            _instEdit.AddView(wave);
        }
    }

    void Sequence(string title, List<int> list, int min, int max, int count)
    {
        _instEdit.AddView(UiUtil.Header(this, title));
        var edit = UiUtil.StyleInput(this, new EditText(this) { Text = string.Join(' ', list), Hint = "e.g. 15 12 9 6" }, mono: true);
        edit.FocusChange += (_, e) =>
        {
            if (e.HasFocus) return;
            var values = StudioEdit.Numbers(edit.Text, min, max, count);
            lock (_lock) { list.Clear(); list.AddRange(values); }
            edit.Text = string.Join(' ', values);
        };
        _instEdit.AddView(edit);
    }

    // ---------------------------------------------------------------- the mixer page

    View BuildMixerPage()
    {
        var scroll = new ScrollView(this);
        _mixer = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        scroll.AddView(_mixer);
        return scroll;
    }

    void ShowMixer()
    {
        if (_mixer == null) return;
        _mixer.RemoveAllViews();
        foreach (var sc in _song.Chips)
        {
            var head = Row();
            head.AddView(UiUtil.Header(this, sc.Name), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var mute = UiUtil.StyleCheck(this, new CheckBox(this) { Text = "Mute", Checked = sc.Muted });
            mute.CheckedChange += (_, e) => { lock (_lock) sc.Muted = e.IsChecked; _grid.Invalidate(); };
            head.AddView(mute);
            _mixer.AddView(head);
            _mixer.AddView(Slider("Volume (the middle is as it plays)", 100, (int)Math.Round(sc.Volume * 50), v => { lock (_lock) sc.Volume = v / 50f; }));
            _mixer.AddView(Slider("Pan (left to right)", 20, (int)Math.Round(sc.Pan * 10) + 10, v => { lock (_lock) sc.Pan = (v - 10) / 10f; }));
        }
    }

    View Slider(string label, int max, int value, Action<int> changed)
    {
        var box = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        box.AddView(Text(label, 12));
        var seek = UiUtil.StyleSeek(this, new SeekBar(this) { Max = max, Progress = Math.Clamp(value, 0, max) });
        seek.ProgressChanged += (_, e) => { if (e.FromUser) changed(e.Progress); };
        box.AddView(seek);
        return box;
    }

    // ---------------------------------------------------------------- playing

    void Play(bool fromCursor)
    {
        Stop();
        if (_song.Order.Count == 0 || _song.Chips.Count == 0) return;
        int order = fromCursor ? _orderSel : 0, row = fromCursor ? _cursor.Row : 0;
        lock (_lock)
        {
            _player = new SongPlayer(_song);
            _player.Restart(order, row);
        }
        try { _audio = new StudioAudio(buf => { lock (_lock) _player?.Render(buf); }); }
        catch (Java.Lang.Exception ex) { _status.Text = "Sound: " + ex.Message; Stop(); return; }
        _play.Text = "Stop";
        _handler?.PostDelayed(_follow!, 50);
    }

    void Stop()
    {
        _audio?.Dispose();
        _audio = null;
        lock (_lock) _player = null;
        if (_grid != null) { _grid.PlayRow = -1; _grid.Invalidate(); }
        if (_play != null) _play.Text = "Play";
        if (_status.Text?.StartsWith("Playing", StringComparison.Ordinal) == true) _status.Text = "";
        _handler?.RemoveCallbacks(_follow!);
    }

    /// <summary>While playing: the grid follows the player's pattern and lights its row.</summary>
    void Follow()
    {
        int order, row;
        lock (_lock)
        {
            if (_player == null) return;
            order = _player.OrderIndex;
            row = _player.Row;
        }
        if (order < _song.Order.Count && _song.Order[order] != _cursor.Pattern) { _orderSel = order; _cursor.ShowPattern(_song.Order[order]); }
        _grid.PlayRow = _song.Order.Count > order && _song.Order[order] == _cursor.Pattern ? row : -1;
        _grid.Invalidate();
        _status.Text = string.Create(CultureInfo.InvariantCulture, $"Playing order {order:X2}, row {row:X2}");
        _handler?.PostDelayed(_follow!, 50);
    }
}

