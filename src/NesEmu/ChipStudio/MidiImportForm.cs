using System.Globalization;
using MusicCore.Studio;
using MusicCore.Studio.Midi;
using NesCore.ChipStudio;

namespace NesEmu.ChipStudio;

/// <summary>
/// MIDI import: the file's parts (a track and channel each, with its note range and how many notes it plays at once), the track
/// each goes to (Auto: by range and polyphony; Leave out; or a track of the song's chips), rows a beat and a transposition. OK
/// makes the song and keeps the transcoder's report.
/// </summary>
sealed class MidiImportForm : Form
{
    const int MaxRows = 48;
    readonly MidiFile _midi;
    readonly List<(ChipKind Kind, int Variant)> _chips;
    readonly List<MidiPart> _parts;
    readonly List<ComboBox> _maps = [];
    readonly NumericUpDown _rowsPerBeat = new() { Minimum = 1, Maximum = 16, Value = 4, Width = 55 };
    readonly NumericUpDown _transpose = new() { Minimum = -48, Maximum = 48, Width = 55 };
    readonly TextBox _report = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9f) };
    readonly string _name;
    readonly List<string> _trackNames = [];
    readonly ToolTip _tips = Tips.Track(new ToolTip());

    /// <summary>A dialog for <paramref name="midi"/> onto <paramref name="chips"/> (a 2A03 when the list is empty).</summary>
    public MidiImportForm(MidiFile midi, List<(ChipKind, int)> chips, string name)
    {
        _midi = midi;
        _chips = chips.Count > 0 ? chips : [(ChipKind.Apu2A03, 0)];
        _name = name;
        _parts = MidiTranscoder.Parts(midi);
        Text = "Import MIDI";
        Font = new Font("Segoe UI", 9f);
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 560);
        foreach (var (k, v) in _chips)
            foreach (var t in ChipDriver.Layout(k, v)) _trackNames.Add($"{SoundChips.Name(k, v)}: {t.Name}");
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(6) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        int row = 0;
        foreach (var p in _parts.Take(MaxRows))
        {
            string text = string.Create(CultureInfo.InvariantCulture,
                $"{(p.Name.Length > 0 ? p.Name : "Track " + p.Track)}, channel {p.Channel + 1}{(p.Drums ? " (drums)" : "")}: {p.Notes.Count} notes, {Cell.NoteText(Cell.NoteOfKey(p.LowKey))} to {Cell.NoteText(Cell.NoteOfKey(p.HighKey))}, {p.Polyphony} at once");
            table.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            var map = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            map.Items.Add("Auto");
            map.Items.Add("Leave out");
            foreach (var t in _trackNames) map.Items.Add(t);
            map.SelectedIndex = 0;
            _tips.SetToolTip(map, "Where the part plays: Auto (by range), Leave out, or a track.");
            _maps.Add(map);
            table.Controls.Add(map, 1, row);
            row++;
        }
        if (_parts.Count > MaxRows) table.Controls.Add(new Label { Text = $"… and {_parts.Count - MaxRows} more parts, placed automatically", AutoSize = true }, 0, row);
        var opts = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        var preview = new Button { Text = "Preview", AutoSize = true };
        preview.Click += (_, _) => Make();
        opts.Controls.AddRange([new Label { Text = "Rows a beat", AutoSize = true, Anchor = AnchorStyles.Left }, _rowsPerBeat,
            new Label { Text = "Transpose", AutoSize = true, Anchor = AnchorStyles.Left }, _transpose, preview,
            new Label { Text = string.Create(CultureInfo.InvariantCulture, $"{midi.Notes.Count} notes, {(midi.Notes.Count > 0 ? midi.Notes.Max(n => n.End) : 0):0.0} s, {midi.Bpm:0} BPM"), AutoSize = true, Anchor = AnchorStyles.Left }]);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        var ok = new Button { Text = "Import", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => Make();
        _tips.SetToolTip(preview, "Transcode with these choices and show the report.");
        _tips.SetToolTip(ok, "Make the song and open it in the studio.");
        _tips.SetToolTip(cancel, "Close without importing.");
        _tips.SetToolTip(_rowsPerBeat, "Rows a quarter note (4: a row is a sixteenth).");
        _tips.SetToolTip(_transpose, "Semitones added to every melodic note.");
        Disposed += (_, _) => _tips.Dispose();
        buttons.Controls.AddRange([cancel, ok]);
        AcceptButton = ok;
        CancelButton = cancel;
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 330 };
        split.Panel1.Controls.Add(table);
        split.Panel2.Controls.Add(_report);
        Controls.Add(split);
        Controls.Add(opts);
        Controls.Add(buttons);
        Theme.Apply(this, keepFont: true);
    }

    /// <summary>The song made (after Import or Preview).</summary>
    public Song? Result { get; private set; }
    /// <summary>One line on what the transcoder did.</summary>
    public string Summary { get; private set; } = "";

    /// <summary>Transcodes with the dialog's choices (the selftest calls it).</summary>
    internal void Make()
    {
        var o = new TranscodeOptions { RowsPerBeat = (int)_rowsPerBeat.Value, Transpose = (int)_transpose.Value };
        for (int i = 0; i < _maps.Count; i++)
        {
            int sel = _maps[i].SelectedIndex;
            if (sel == 1) o.Tracks[_parts[i].Index] = [];
            else if (sel >= 2) o.Tracks[_parts[i].Index] = [sel - 2];
        }
        var (song, rep) = MidiTranscoder.Transcode(_midi, _chips, o);
        if (song.Title.Length == 0) song.Title = _name;
        Result = song;
        Summary = $"MIDI: {rep.NotesPlaced} of {rep.NotesIn} notes placed, {rep.NotesDropped} left out, {rep.NotesTransposed} moved by octaves";
        _report.Text = Summary + "\r\n" + string.Join("\r\n", rep.Lines);
    }
}
