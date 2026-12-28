using System.Globalization;
using Android.Content;
using MusicCore.Studio;
using MusicCore.Studio.Export;
using MusicCore.Studio.Midi;
using NesCore.ChipStudio;

namespace NesAndroid.Studio;

// The chip studio's files: songs in and out (.brsong through the file pickers), MIDI import, the exports through the share sheet,
// the chips menu, and the autosave that keeps the song between visits.
public sealed partial class ChipStudioActivity
{
    const int RequestOpenSong = 0x5C01, RequestSaveSong = 0x5C02, RequestMidi = 0x5C03;

    string AutosavePath => Path.Combine(FilesDir!.AbsolutePath, "chipstudio-autosave.brsong");

    void LoadAutosave()
    {
        try
        {
            if (File.Exists(AutosavePath) && new FileInfo(AutosavePath).Length <= SongFile.MaxBytes) _song = SongFile.Read(File.ReadAllText(AutosavePath));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _song = Song.New(ChipKind.Apu2A03); // a damaged autosave: start a new song (the file is replaced at the next pause)
        }
    }

    void SaveAutosave()
    {
        try { NesCore.Sync.SaveSync.WriteAtomic(AutosavePath, System.Text.Encoding.UTF8.GetBytes(SongFile.Write(_song))); }
        catch (IOException) { } // the autosave is a convenience: the song stays in memory and the next pause tries again
        catch (UnauthorizedAccessException) { } // as above
    }

    void Choose(string title, string[] items, Action<int> picked)
    {
        var dlg = new AlertDialog.Builder(this).SetTitle(title)!.SetItems(items, (_, e) => picked(e.Which))!
            .SetNegativeButton("Cancel", (_, _) => { })!.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(this, dlg);
    }

    static string[] OfferedNames => [.. StudioEdit.Offered.Select(o => SoundChips.Name(o.Kind, o.Variant))];

    void ShowFileMenu() => Choose("File", ["New song…", "Open song…", "Save song…", "Import MIDI…", "Share as WAV", "Share as VGM", "Share as NSF", "Share chip logs"], i =>
    {
        switch (i)
        {
            case 0: Choose("New song for", OfferedNames, k => { Stop(); _song = Song.New(StudioEdit.Offered[k].Kind, StudioEdit.Offered[k].Variant); _orderSel = _instSel = 0; SongChanged(keepCursor: false); }); break;
            case 1: Pick(Intent.ActionOpenDocument, RequestOpenSong, null); break;
            case 2: Pick(Intent.ActionCreateDocument, RequestSaveSong, StudioEdit.SafeName(_song.Title, "song") + ".brsong"); break;
            case 3: Pick(Intent.ActionOpenDocument, RequestMidi, null); break;
            case 4: Export(".wav", "audio/wav", SongExport.Wav); break;
            case 5: ExportVgm(); break;
            case 6: Export(".nsf", "application/octet-stream", SongExport.Nsf); break;
            case 7: ExportLogs(); break;
        }
    });

    void ShowChipsMenu() => Choose("Chips", ["Add a chip…", "Remove a chip…"], i =>
    {
        if (i == 0)
            Choose("Add", OfferedNames, k =>
            {
                Stop();
                if (!StudioEdit.AddChip(_song, StudioEdit.Offered[k].Kind, StudioEdit.Offered[k].Variant, out string? error)) { _status.Text = error; return; }
                SongChanged(keepCursor: false);
            });
        else
            Choose("Remove", [.. _song.Chips.Select((c, n) => $"{n + 1}: {c.Name}")], k =>
            {
                if (_song.Chips.Count <= 1) { _status.Text = "A song keeps one chip at least."; return; }
                Stop();
                _song.RemoveChip(k);
                SongChanged(keepCursor: false);
            });
    });

    void Pick(string action, int request, string? name)
    {
        var intent = new Intent(action);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        if (name != null) intent.PutExtra(Intent.ExtraTitle, name);
        try { StartActivityForResult(intent, request); }
        catch (ActivityNotFoundException) { _status.Text = "No file picker on this device"; }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (resultCode != Result.Ok || data?.Data is not { } uri) return;
        try
        {
            switch (requestCode)
            {
                case RequestOpenSong:
                    Stop();
                    _song = SongFile.Read(System.Text.Encoding.UTF8.GetString(ReadAll(uri, SongFile.MaxBytes)));
                    _orderSel = _instSel = 0;
                    SongChanged(keepCursor: false);
                    _status.Text = "Opened " + (_song.Title.Length > 0 ? _song.Title : "the song");
                    break;
                case RequestSaveSong:
                    using (var o = ContentResolver!.OpenOutputStream(uri, "wt") ?? throw new IOException("The file could not be written"))
                    {
                        var bytes = System.Text.Encoding.UTF8.GetBytes(SongFile.Write(_song));
                        o.Write(bytes, 0, bytes.Length);
                    }
                    _status.Text = "Saved";
                    break;
                case RequestMidi:
                    ImportMidi(MidiFile.Parse(ReadAll(uri, MidiFile.MaxBytes)), Path.GetFileNameWithoutExtension(PatchStore.DisplayName(this, uri, "midi.mid")));
                    break;
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or Java.Lang.Exception)
        {
            _status.Text = e.Message;
        }
    }

    byte[] ReadAll(Android.Net.Uri uri, long max)
    {
        using var stream = ContentResolver!.OpenInputStream(uri) ?? throw new IOException("The file could not be opened");
        using var ms = new MemoryStream();
        var buf = new byte[1 << 16];
        int n;
        while ((n = stream.Read(buf, 0, buf.Length)) > 0)
        {
            if (ms.Length + n > max) throw new InvalidDataException("The file is larger than the studio reads");
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }

    void Export(string ext, string mime, Func<Song, byte[]> make)
    {
        try
        {
            _status.Text = "Rendering…";
            ShareFiles.Share(this, StudioEdit.SafeName(_song.Title, "song") + ext, make(_song), mime, "Share the song");
            _status.Text = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            _status.Text = e.Message;
        }
    }

    void ExportVgm()
    {
        var skipped = new List<string>();
        Export(".vgm", "application/octet-stream", s => SongExport.Vgm(s, skipped));
        if (skipped.Count > 0) _status.Text = "Left out of the VGM: " + string.Join(", ", skipped);
    }

    void ExportLogs()
    {
        try
        {
            var logs = SongExport.Logs(_song, out _);
            if (logs.Count == 0) { _status.Text = "The song writes no chip"; return; }
            string stem = StudioEdit.SafeName(_song.Title, "song");
            if (logs.Count == 1) { ShareFiles.Share(this, $"{stem}-{SoundChips.Code(logs[0].Chip)}.chiplog", logs[0].ToBytes(), "application/octet-stream", "Share the chip log"); return; }
            // several chips: one log a chip, in one zip
            using var ms = new MemoryStream();
            using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
                for (int i = 0; i < logs.Count; i++)
                {
                    using var e = zip.CreateEntry($"{stem}-{i + 1}-{SoundChips.Code(logs[i].Chip)}.chiplog").Open();
                    var bytes = logs[i].ToBytes();
                    e.Write(bytes, 0, bytes.Length);
                }
            ShareFiles.Share(this, stem + "-chiplogs.zip", ms.ToArray(), "application/zip", "Share the chip logs");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _status.Text = e.Message;
        }
    }

    /// <summary>MIDI import: each part (a track and channel, its range and polyphony) to Auto, Leave out or a track of the song's
    /// chips; rows a beat and a transposition; Import makes the song and shows the transcoder's report.</summary>
    void ImportMidi(MidiFile midi, string name)
    {
        var chips = _song.Chips.Select(c => (c.Kind, c.Variant)).ToList();
        if (chips.Count == 0) chips.Add((ChipKind.Apu2A03, 0));
        var parts = MidiTranscoder.Parts(midi);
        var trackNames = new List<string> { "Auto", "Leave out" };
        foreach (var (k, v) in chips)
            foreach (var t in ChipDriver.Layout(k, v)) trackNames.Add($"{SoundChips.Name(k, v)}: {t.Name}");
        var box = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        box.SetPadding(P(16), P(8), P(16), 0);
        box.AddView(Text(string.Create(CultureInfo.InvariantCulture, $"{midi.Notes.Count} notes, {(midi.Notes.Count > 0 ? midi.Notes.Max(n => n.End) : 0):0.0} s, {midi.Bpm:0} BPM; onto {string.Join(", ", chips.Select(c => SoundChips.Name(c.Kind, c.Variant)))}"), 12));
        var maps = new List<Spinner>();
        foreach (var p in parts.Take(32))
        {
            box.AddView(Text(string.Create(CultureInfo.InvariantCulture,
                $"{p.Name}: {p.Notes.Count} notes, {Cell.NoteText(Cell.NoteOfKey(p.LowKey))} to {Cell.NoteText(Cell.NoteOfKey(p.HighKey))}, {p.Polyphony} at once"), 12));
            var sp = UiUtil.StyleSpinner(this, new Spinner(this));
            sp.Adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerDropDownItem, trackNames);
            maps.Add(sp);
            box.AddView(sp);
        }
        if (parts.Count > 32) box.AddView(Text($"… and {parts.Count - 32} more parts, placed automatically", 12));
        var rpb = UiUtil.StyleInput(this, new EditText(this) { Text = "4", Hint = "Rows a beat (1-16)" }, mono: true);
        var tr = UiUtil.StyleInput(this, new EditText(this) { Text = "0", Hint = "Transpose (semitones, -48 to 48)" }, mono: true);
        rpb.InputType = Android.Text.InputTypes.ClassNumber;
        tr.InputType = Android.Text.InputTypes.ClassNumber | Android.Text.InputTypes.NumberFlagSigned;
        box.AddView(Text("Rows a beat (4: a row is a sixteenth)", 12));
        box.AddView(rpb);
        box.AddView(Text("Transpose (semitones added to every melodic note)", 12));
        box.AddView(tr);
        var scroll = new ScrollView(this);
        scroll.AddView(box);
        var dlg = new AlertDialog.Builder(this).SetTitle("Import MIDI")!.SetView(scroll)!
            .SetPositiveButton("Import", (_, _) =>
            {
                var o = new TranscodeOptions
                {
                    RowsPerBeat = int.TryParse(rpb.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) ? Math.Clamp(r, 1, 16) : 4,
                    Transpose = int.TryParse(tr.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) ? Math.Clamp(t, -48, 48) : 0,
                };
                for (int i = 0; i < maps.Count; i++)
                {
                    int sel = maps[i].SelectedItemPosition;
                    if (sel == 1) o.Tracks[parts[i].Index] = [];
                    else if (sel >= 2) o.Tracks[parts[i].Index] = [sel - 2];
                }
                var (song, rep) = MidiTranscoder.Transcode(midi, chips, o);
                if (song.Title.Length == 0) song.Title = name;
                Stop();
                _song = song;
                _orderSel = _instSel = 0;
                SongChanged(keepCursor: false);
                var report = $"MIDI: {rep.NotesPlaced} of {rep.NotesIn} notes placed, {rep.NotesDropped} left out, {rep.NotesTransposed} moved by octaves";
                _status.Text = report;
                var info = new AlertDialog.Builder(this).SetTitle("Imported")!.SetMessage(report + "\n\n" + string.Join("\n", rep.Lines))!.SetPositiveButton("OK", (_, _) => { })!.Create()!;
                info.Show();
                UiUtil.StyleDialog(this, info);
            })!
            .SetNegativeButton("Cancel", (_, _) => { })!.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(this, dlg);
    }
}
