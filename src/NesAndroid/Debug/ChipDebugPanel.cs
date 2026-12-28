using System.Globalization;
using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Views;
using MusicCore.Studio;
using MusicCore.Studio.Export;
using NesCore;
using NesCore.ChipStudio;
using NesCore.Systems;

namespace NesAndroid.Debug;

/// <summary>
/// The Chips tab: the chip debugger (MusicCore.Studio, as the desktop's Debug > Chip Debugger). A sound chip of the running game, its
/// registers as written and the newest writes with their times; a capture of the writes between Start and Stop, shared as a chip
/// log (.chiplog) or a VGM; and the captured stretch played in a loop on the chip alone (the game pauses), with each channel's mute,
/// solo and scope. Open plays a chip log or a VGM from the device the same way. Reads of the core are under EmuLock (Capture).
/// </summary>
public sealed class ChipDebugPanel : DebugPanel
{
    /// <summary>The request code of the Open picker (DebugActivity routes the result here).</summary>
    public const int RequestOpen = 0x5D02;

    readonly Activity _act;
    readonly EmulatorHost _host;
    readonly float _d;
    readonly LinearLayout _root, _loopArea;
    readonly TextView _chipName, _status, _regs, _log;
    readonly Button _capture, _loop, _save, _vgm;
    readonly RegisterWrite[] _recent = new RegisterWrite[48];
    readonly object _audioLock = new();
    readonly StringBuilder _sb = new();
    List<LiveChip> _chips = [];
    int _pick;
    IConsoleCore? _core;
    string? _rom;
    LiveChipMonitor? _mon;
    RegisterLog? _captured;
    ChipLoopPlayer? _player;
    StudioAudio? _audio;
    bool _pausedByLoop;
    long _shownWrites = -1;
    string _regText = "", _logText = "", _statusText = "";
    readonly List<(CheckBox Mute, CheckBox Solo, ScopeView Scope)> _rows = [];
    ScopeView? _mixScope;
    bool _syncing;

    public ChipDebugPanel(Activity act, EmulatorHost host)
    {
        _act = act;
        _host = host;
        _d = act.Resources!.DisplayMetrics!.Density;
        _root = new LinearLayout(act) { Orientation = Android.Widget.Orientation.Vertical };
        _root.SetPadding((int)(6 * _d), (int)(4 * _d), (int)(6 * _d), (int)(4 * _d));
        var top = Row();
        var prev = UiUtil.Btn(act, "‹");
        var next = UiUtil.Btn(act, "›");
        prev.ContentDescription = "Previous chip";
        next.ContentDescription = "Next chip";
        _chipName = UiUtil.Label(act, 14);
        _chipName.Gravity = GravityFlags.CenterVertical;
        _chipName.SetPadding((int)(6 * _d), 0, (int)(6 * _d), 0);
        prev.Click += (_, _) => Choose(_pick - 1);
        next.Click += (_, _) => Choose(_pick + 1);
        top.AddView(prev);
        top.AddView(_chipName, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
        top.AddView(next);
        var bar = Row();
        _capture = Add(bar, "Capture", ToggleCapture);
        _loop = Add(bar, "Play loop", ToggleLoop);
        var bar2 = Row();
        _save = Add(bar2, "Share log", ShareLog);
        _vgm = Add(bar2, "Share VGM", ShareVgm);
        Add(bar2, "Open…", OpenFile);
        _status = UiUtil.Mono(act, 12);
        _status.SetTextColor(UiUtil.Warn);
        _regs = UiUtil.Mono(act, 11);
        _log = UiUtil.Mono(act, 11);
        var lists = Row();
        lists.AddView(Scroll(_regs), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1.2f) { RightMargin = (int)(4 * _d) });
        lists.AddView(Scroll(_log), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
        _loopArea = new LinearLayout(act) { Orientation = Android.Widget.Orientation.Vertical };
        _root.AddView(top);
        _root.AddView(bar);
        _root.AddView(bar2);
        _root.AddView(_status);
        _root.AddView(lists, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        var loopScroll = new ScrollView(act);
        loopScroll.AddView(_loopArea);
        _root.AddView(loopScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        _loop.Enabled = _save.Enabled = _vgm.Enabled = false;
    }

    LinearLayout Row() => new(_act) { Orientation = Android.Widget.Orientation.Horizontal };

    ScrollView Scroll(View v)
    {
        var s = new ScrollView(_act);
        s.SetBackgroundColor(Color.Rgb(0x18, 0x1B, 0x24));
        var hs = new HorizontalScrollView(_act);
        hs.AddView(v);
        s.AddView(hs);
        return s;
    }

    Button Add(LinearLayout row, string text, Action act)
    {
        var b = UiUtil.Btn(_act, text);
        b.Click += (_, _) => act();
        row.AddView(b, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = (int)(3 * _d), BottomMargin = (int)(3 * _d) });
        return b;
    }

    public override View View => _root;

    public override bool AppliesTo(bool nes) => true;

    /// <summary>The Debug screen closes: the monitor comes off the chip and a loop stops.</summary>
    public override void Close()
    {
        StopLoop();
        lock (_host.EmuLock) { _mon?.Detach(); _mon = null; }
    }

    /// <summary>The chips of the running game, found again when another game starts (EmuLock).</summary>
    void Track(IConsoleCore core)
    {
        if (ReferenceEquals(core, _core) && _rom == _host.RomName) return;
        _mon?.Detach();
        _mon = null;
        _core = core;
        _rom = _host.RomName;
        _chips = LiveChips.Find(core);
        _pick = 0;
        if (_chips.Count > 0) { _mon = new LiveChipMonitor(_chips[0]); _mon.Attach(); }
        _shownWrites = -1;
    }

    void Choose(int i)
    {
        if (_chips.Count == 0) return;
        lock (_host.EmuLock)
        {
            _pick = ((i % _chips.Count) + _chips.Count) % _chips.Count;
            _mon?.Detach();
            _mon = new LiveChipMonitor(_chips[_pick]);
            _mon.Attach();
            _shownWrites = -1;
        }
        _capture.Text = "Capture";
        Refresh();
    }

    void Refresh()
    {
        if (!_host.IsLoaded) return;
        lock (_host.EmuLock) Capture(_host.Nes);
        Render();
    }

    void Toast(string text) => Android.Widget.Toast.MakeText(_act, text, Android.Widget.ToastLength.Short)!.Show();

    // ---------------------------------------------------------------- capture and loop

    void ToggleCapture()
    {
        if (_mon == null) return;
        RegisterLog? log = null;
        lock (_host.EmuLock)
        {
            if (!_mon.Capturing) { _mon.StartCapture(); _capture.Text = "Stop capture"; return; }
            log = _mon.StopCapture();
        }
        _capture.Text = "Capture";
        if (log != null) LoadLoop(log);
        else Toast("Nothing was written to the chip");
    }

    void LoadLoop(RegisterLog log)
    {
        StopLoop();
        _captured = log;
        lock (_audioLock) { _player = new ChipLoopPlayer(log); _player.Chip.Scopes = true; }
        BuildLoopRows(_player.Chip);
        _loop.Enabled = _save.Enabled = true;
        _vgm.Enabled = VgmFile.HasCommand(log.Chip);
        _statusText = string.Create(CultureInfo.InvariantCulture, $"{SoundChips.Name(log.Chip, log.Variant)}: {log.Writes.Count} writes, {log.Seconds:0.00} s");
        _status.Text = _statusText;
    }

    void BuildLoopRows(SoundChip chip)
    {
        _loopArea.RemoveAllViews();
        _rows.Clear();
        int n = chip.ChannelCount;
        for (int c = 0; c <= n; c++)
        {
            var row = Row();
            var name = UiUtil.Label(_act, 12);
            name.Text = c < n ? chip.ChannelName(c) : "Mix";
            name.Gravity = GravityFlags.CenterVertical;
            row.AddView(name, new LinearLayout.LayoutParams((int)(76 * _d), ViewGroup.LayoutParams.MatchParent));
            var scope = new ScopeView(_act);
            if (c < n)
            {
                int ch = c;
                var mute = UiUtil.StyleCheck(_act, new CheckBox(_act) { Text = "Mute" });
                var solo = UiUtil.StyleCheck(_act, new CheckBox(_act) { Text = "Solo" });
                mute.CheckedChange += (_, e) => { if (_syncing) return; lock (_audioLock) chip.SetMuted(ch, e.IsChecked); SyncMutes(chip); };
                solo.CheckedChange += (_, e) => { if (_syncing) return; lock (_audioLock) chip.Solo(e.IsChecked ? ch : -1); SyncMutes(chip); };
                row.AddView(mute);
                row.AddView(solo);
                _rows.Add((mute, solo, scope));
            }
            else _mixScope = scope;
            row.AddView(scope, new LinearLayout.LayoutParams(0, (int)(40 * _d), 1f));
            _loopArea.AddView(row);
        }
    }

    /// <summary>The boxes from the chip's mutes (a solo shows on the one channel left).</summary>
    void SyncMutes(SoundChip chip)
    {
        _syncing = true;
        lock (_audioLock)
        {
            int only = -1, heard = 0;
            for (int c = 0; c < _rows.Count; c++) if (!chip.IsMuted(c)) { heard++; only = c; }
            for (int c = 0; c < _rows.Count; c++)
            {
                _rows[c].Mute.Checked = chip.IsMuted(c);
                _rows[c].Solo.Checked = heard == 1 && only == c && _rows.Count > 1;
            }
        }
        _syncing = false;
    }

    void ToggleLoop()
    {
        if (_audio != null) { StopLoop(); return; }
        if (_player == null) return;
        if (!_host.UserPaused) { _host.UserPaused = true; _pausedByLoop = true; }
        try { _audio = new StudioAudio(buf => { lock (_audioLock) _player?.Render(buf); }); }
        catch (Java.Lang.Exception ex) { Toast("Sound: " + ex.Message); StopLoop(); return; }
        _loop.Text = "Stop loop";
    }

    void StopLoop()
    {
        _audio?.Dispose();
        _audio = null;
        _loop.Text = "Play loop";
        if (_pausedByLoop) { _host.UserPaused = false; _pausedByLoop = false; }
    }

    void ShareLog()
    {
        if (_captured == null) return;
        try { ShareFiles.Share(_act, SoundChips.Code(_captured.Chip) + ".chiplog", _captured.ToBytes(), "application/octet-stream", "Share the chip log"); }
        catch (IOException ex) { Toast(ex.Message); }
    }

    void ShareVgm()
    {
        if (_captured == null) return;
        var skipped = new List<string>();
        try
        {
            var bytes = VgmFile.Write([_captured], loopSample: 0, skipped: skipped);
            ShareFiles.Share(_act, SoundChips.Code(_captured.Chip) + ".vgm", bytes, "application/octet-stream", "Share the VGM");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException) { Toast(ex.Message); return; }
        if (skipped.Count > 0) Toast("Left out of the VGM: " + string.Join(", ", skipped));
    }

    void OpenFile()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { _act.StartActivityForResult(intent, RequestOpen); }
        catch (ActivityNotFoundException) { Toast("No file picker on this device"); }
    }

    /// <summary>A picked chip log or VGM (DebugActivity.OnActivityResult): loaded as the loop.</summary>
    public void Opened(Android.Net.Uri uri)
    {
        try
        {
            var bytes = ReadAll(uri, 64 << 20);
            if (bytes.AsSpan().StartsWith("BRCHIPLOG"u8)) { LoadLoop(RegisterLog.Load(bytes)); return; }
            var logs = VgmFile.Read(bytes);
            if (logs.Count == 0) { Toast("The file has no chip the chip debugger plays"); return; }
            LoadLoop(logs[0]);
            if (logs.Count > 1) _status.Text += $" (the first of {logs.Count} chips)";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or Java.Lang.Exception)
        {
            Toast(ex.Message);
        }
    }

    byte[] ReadAll(Android.Net.Uri uri, long max)
    {
        using var stream = _act.ContentResolver!.OpenInputStream(uri) ?? throw new IOException("The file could not be opened");
        using var ms = new MemoryStream();
        var buf = new byte[1 << 16];
        int n;
        while ((n = stream.Read(buf, 0, buf.Length)) > 0)
        {
            if (ms.Length + n > max) throw new InvalidDataException("The file is too large");
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }

    // ---------------------------------------------------------------- capture / render

    public override void Capture(Nes nes)
    {
        var core = DebugHub.Host?.Core;
        if (core == null) return;
        Track(core);
        if (_mon == null) return;
        var regs = _mon.Registers;
        var sb = _sb.Clear();
        for (int i = 0; i < regs.Count; i++)
        {
            var info = regs.Info(i);
            sb.Append(info.Label.PadRight(8)).Append(' ').Append(regs.Known(i) ? regs.Hex(i).PadLeft(4) : "  --").Append("  ").Append(info.Name).Append('\n');
        }
        _regText = sb.ToString();
        if (_mon.TotalWrites != _shownWrites)
        {
            _shownWrites = _mon.TotalWrites;
            int n = _mon.Recent(_recent);
            sb.Clear();
            double tick = _mon.Chip.TickHz;
            for (int i = n - 1; i >= 0; i--)
            {
                var w = _recent[i];
                int slot = regs.Slot(w.Register);
                string name = slot >= 0 ? regs.Info(slot).Label : w.Register.ToString("X", CultureInfo.InvariantCulture);
                sb.Append(CultureInfo.InvariantCulture, $"{w.Time / tick,10:0.0000} {name,-8} {w.Value:X2}\n");
            }
            _logText = sb.ToString();
        }
        if (_mon.Capturing) _statusText = string.Create(CultureInfo.InvariantCulture, $"Capturing: {_mon.Captured} writes, {_mon.CaptureTicks / _mon.Chip.TickHz:0.0} s");
    }

    public override void Render()
    {
        if (!Loaded) { _status.Text = "No game is running."; return; }
        if (_chips.Count == 0)
        {
            _chipName.Text = "";
            _status.Text = "This system's sound chip is not one the chip debugger knows.";
            _capture.Enabled = false;
            return;
        }
        _capture.Enabled = true;
        string name = _chips[_pick].Name + (_chips.Count > 1 ? $"  ({_pick + 1} of {_chips.Count})" : "");
        if (_chipName.Text != name) _chipName.Text = name;
        if (_regs.Text != _regText) _regs.Text = _regText;
        if (_log.Text != _logText) _log.Text = _logText;
        if (_statusText.Length > 0 && _status.Text != _statusText) _status.Text = _statusText;
        if (_player != null)
        {
            lock (_audioLock)
            {
                var chip = _player.Chip;
                for (int c = 0; c < _rows.Count; c++) { var s = _rows[c].Scope; s.Count = chip.ReadScope(c, s.Data); s.Dim = chip.IsMuted(c); }
                if (_mixScope != null) _mixScope.Count = chip.ReadScope(_rows.Count, _mixScope.Data);
            }
            foreach (var r in _rows) r.Scope.Invalidate();
            _mixScope?.Invalidate();
        }
    }

    /// <summary>A channel's scope: the newest samples as a line.</summary>
    sealed class ScopeView : View
    {
        public readonly float[] Data = new float[SoundChip.ScopeLength];
        public int Count;
        public bool Dim;
        readonly Paint _line = new() { AntiAlias = true, StrokeWidth = 2f };
        readonly float[] _pts = new float[SoundChip.ScopeLength * 4];

        public ScopeView(Context c) : base(c) => SetBackgroundColor(Color.Rgb(0x10, 0x12, 0x18));

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            int n = Math.Min(Count, Data.Length);
            if (n < 2) return;
            _line.Color = Dim ? UiUtil.Dim : UiUtil.Accent;
            float w = Width, h = Height, mid = h / 2;
            int k = 0;
            for (int i = 1; i < n; i++)
            {
                _pts[k++] = (i - 1) * w / (n - 1); _pts[k++] = mid - Math.Clamp(Data[i - 1], -1f, 1f) * mid * 0.9f;
                _pts[k++] = i * w / (n - 1); _pts[k++] = mid - Math.Clamp(Data[i], -1f, 1f) * mid * 0.9f;
            }
            canvas.DrawLines(_pts, 0, k, _line);
        }
    }
}
