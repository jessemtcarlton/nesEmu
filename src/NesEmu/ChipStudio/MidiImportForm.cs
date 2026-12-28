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
    const int MaxRows = ChipToolsModel.MidiMaxRows;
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
        _trackNames.AddRange(ChipToolsModel.TrackChoices(_chips).Skip(2));
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(6) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        int row = 0;
        foreach (var p in _parts.Take(MaxRows))
        {
            string text = ChipToolsModel.PartText(p);
            table.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            var map = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            map.Items.Add("Auto");
            map.Items.Add("Leave out");
            foreach (var t in _trackNames) map.Items.Add(t);
            map.SelectedIndex = 0;
            _tips.SetToolTip(map, ChipToolsModel.MidiMapTip);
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
            new Label { Text = ChipToolsModel.MidiText(midi), AutoSize = true, Anchor = AnchorStyles.Left }]);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        var ok = new Button { Text = "Import", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => Make();
        _tips.SetToolTip(preview, ChipToolsModel.MidiPreviewTip);
        _tips.SetToolTip(ok, ChipToolsModel.MidiImportTip);
        _tips.SetToolTip(cancel, ChipToolsModel.MidiCancelTip);
        _tips.SetToolTip(_rowsPerBeat, ChipToolsModel.MidiRowsTip);
        _tips.SetToolTip(_transpose, ChipToolsModel.MidiTransposeTip);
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
        var (song, summary, report) = ChipToolsModel.Transcode(_midi, _chips, _parts, [.. _maps.Select(m => m.SelectedIndex)], (int)_rowsPerBeat.Value, (int)_transpose.Value, _name, "\r\n");
        Result = song;
        Summary = summary;
        _report.Text = report;
    }
}
