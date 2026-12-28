using MusicCore.Studio;
using MusicCore.Studio.Export;
using MusicCore.Studio.Midi;
using NesCore.ChipStudio;
using NesCore.Nsf;

namespace NesEmu.ChipStudio;

// The chip studio's menus: songs in and out, the exports, MIDI import, and adding and removing chips.
sealed partial class ChipStudioForm
{
    /// <summary>The chips the studio offers, with the variants worth naming.</summary>
    internal static readonly (ChipKind Kind, int Variant)[] Offered =
    [
        (ChipKind.Apu2A03, 0), (ChipKind.Apu2A03, (int)NsfChips.Vrc6), (ChipKind.Apu2A03, (int)NsfChips.Mmc5), (ChipKind.Apu2A03, (int)NsfChips.N163),
        (ChipKind.Apu2A03, (int)NsfChips.Sunsoft5B), (ChipKind.Apu2A03, (int)NsfChips.Fds), (ChipKind.GbApu, 0), (ChipKind.Sn76489, 0),
        (ChipKind.Ym2612, 0), (ChipKind.HuC6280, 0), (ChipKind.SDsp, 0), (ChipKind.Ay8910, 0), (ChipKind.Sid, 0), (ChipKind.Sid, 1),
        (ChipKind.Pokey, 0), (ChipKind.Pokey, 2),
    ];

    MenuStrip BuildMenu()
    {
        var menu = new MenuStrip { Dock = DockStyle.Top };
        var file = new ToolStripMenuItem("&File");
        var newSong = new ToolStripMenuItem("&New song");
        foreach (var (k, v) in Offered) newSong.DropDownItems.Add(new ToolStripMenuItem(SoundChips.Name(k, v), null, (_, _) => { if (AskSave()) LoadSong(Song.New(k, v), null); }));
        file.DropDownItems.Add(newSong);
        file.DropDownItems.Add(new ToolStripMenuItem("&Open…", null, (_, _) => OpenSong()) { ShortcutKeys = Keys.Control | Keys.O });
        file.DropDownItems.Add(new ToolStripMenuItem("&Save", null, (_, _) => SaveSong(false)) { ShortcutKeys = Keys.Control | Keys.S });
        file.DropDownItems.Add(new ToolStripMenuItem("Save &as…", null, (_, _) => SaveSong(true)));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("&Import MIDI…", null, (_, _) => ImportMidi()) { ToolTipText = "A MIDI file made into a song for the chips of this song." });
        var export = new ToolStripMenuItem("&Export");
        export.DropDownItems.Add(new ToolStripMenuItem("&WAV…", null, (_, _) => Export("WAV files (*.wav)|*.wav", ".wav", SongExport.Wav)) { ToolTipText = "The song once through, as 16-bit stereo." });
        export.DropDownItems.Add(new ToolStripMenuItem("&VGM…", null, (_, _) => ExportVgm()) { ToolTipText = "The chips VGM has commands for, with the song's loop." });
        export.DropDownItems.Add(new ToolStripMenuItem("&NSF…", null, (_, _) => Export("NSF files (*.nsf)|*.nsf", ".nsf", SongExport.Nsf)) { ToolTipText = "The song's 2A03 (and its expansion chip) as an NSF." });
        export.DropDownItems.Add(new ToolStripMenuItem("&Chip logs…", null, (_, _) => ExportLogs()) { ToolTipText = "Each chip's register writes, for the chip debugger's loop." });
        file.DropDownItems.Add(export);
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("&Close", null, (_, _) => Close()));
        var chips = new ToolStripMenuItem("&Chips");
        var add = new ToolStripMenuItem("&Add chip");
        foreach (var (k, v) in Offered) add.DropDownItems.Add(new ToolStripMenuItem(SoundChips.Name(k, v), null, (_, _) => AddChip(k, v)));
        var remove = new ToolStripMenuItem("&Remove chip");
        remove.DropDownOpening += (_, _) =>
        {
            remove.DropDownItems.Clear();
            for (int i = 0; i < _song.Chips.Count; i++)
            {
                int chip = i;
                remove.DropDownItems.Add(new ToolStripMenuItem($"{i + 1}: {_song.Chips[i].Name}", null, (_, _) => RemoveChip(chip)) { Enabled = _song.Chips.Count > 1 });
            }
        };
        remove.DropDownItems.Add(new ToolStripMenuItem("(none)") { Enabled = false });
        chips.DropDownItems.AddRange([add, remove]);
        menu.Items.AddRange([file, chips]);
        MainMenuStrip = menu;
        return menu;
    }

    void AddChip(ChipKind kind, int variant)
    {
        if (_song.Chips.Count >= Song.MaxChips) { _status.Text = $"A song holds {Song.MaxChips} chips at most."; return; }
        Stop();
        _song.AddChip(kind, variant);
        if (!_song.Instruments.Any(i => i.Kind == kind) && _song.Instruments.Count < Song.MaxInstruments) _song.Instruments.Add(Instrument.Default(kind));
        Changed();
        _grid.Song = _song;
        ShowMixer();
        ShowInstruments(_instruments.SelectedIndex);
        ShowOrder(0);
    }

    void RemoveChip(int chip)
    {
        if (_song.Chips.Count <= 1) return;
        Stop();
        _song.RemoveChip(chip);
        Changed();
        _grid.Song = _song;
        ShowMixer();
        ShowOrder(0);
    }

    /// <summary>Asks to save unsaved changes; false when the user cancels.</summary>
    bool AskSave()
    {
        if (!_dirty || Program.SelfTestMode) return true;
        var r = MessageBox.Show(this, "Save the changes to the song?", "Chip Studio", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return r == DialogResult.No || r == DialogResult.Yes && SaveSong(false);
    }

    void OpenSong()
    {
        if (!AskSave()) return;
        using var d = new OpenFileDialog { Filter = "BeamRacer songs (*.brsong)|*.brsong|All files (*.*)|*.*" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            if (new FileInfo(d.FileName).Length > SongFile.MaxBytes) throw new InvalidDataException("The file is larger than a song can be.");
            LoadSong(SongFile.Read(File.ReadAllText(d.FileName)), d.FileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, e.Message, "Open song", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    bool SaveSong(bool ask)
    {
        string? path = _path;
        if (ask || path == null)
        {
            using var d = new SaveFileDialog { Filter = "BeamRacer songs (*.brsong)|*.brsong", FileName = Safe(_song.Title, "song") + ".brsong" };
            if (d.ShowDialog(this) != DialogResult.OK) return false;
            path = d.FileName;
        }
        try { File.WriteAllText(path, SongFile.Write(_song)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, e.Message, "Save song", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        _path = path;
        _dirty = false;
        UpdateTitle();
        return true;
    }

    static string Safe(string name, string fallback)
    {
        var s = new string([.. name.Where(c => !Path.GetInvalidFileNameChars().Contains(c))]).Trim();
        return s.Length > 0 ? s : fallback;
    }

    void Export(string filter, string ext, Func<Song, byte[]> make)
    {
        using var d = new SaveFileDialog { Filter = filter, FileName = Safe(_song.Title, "song") + ext };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            File.WriteAllBytes(d.FileName, make(_song));
            _status.Text = "Saved " + Path.GetFileName(d.FileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            MessageBox.Show(this, e.Message, "Export", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { Cursor = Cursors.Default; }
    }

    void ExportVgm()
    {
        var skipped = new List<string>();
        Export("VGM files (*.vgm)|*.vgm", ".vgm", s => SongExport.Vgm(s, skipped));
        if (skipped.Count > 0) MessageBox.Show(this, "Left out of the VGM:\n" + string.Join("\n", skipped), "Export VGM", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    void ExportLogs()
    {
        using var d = new FolderBrowserDialog { Description = "A folder for the chip logs (one file per chip)" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var logs = SongExport.Logs(_song, out _);
            for (int i = 0; i < logs.Count; i++)
                File.WriteAllBytes(Path.Combine(d.SelectedPath, $"{Safe(_song.Title, "song")}-{i + 1}-{SoundChips.Code(logs[i].Chip)}.chiplog"), logs[i].ToBytes());
            _status.Text = $"Saved {logs.Count} chip logs";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, e.Message, "Export chip logs", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void ImportMidi()
    {
        using var d = new OpenFileDialog { Filter = "MIDI files (*.mid;*.midi;*.rmi)|*.mid;*.midi;*.rmi|All files (*.*)|*.*" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        MidiFile midi;
        try
        {
            if (new FileInfo(d.FileName).Length > MidiFile.MaxBytes) throw new InvalidDataException("The file is larger than a MIDI file can be.");
            midi = MidiFile.Parse(File.ReadAllBytes(d.FileName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, e.Message, "Import MIDI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!AskSave()) return;
        var chips = _song.Chips.Select(c => (c.Kind, c.Variant)).ToList();
        using var f = new MidiImportForm(midi, chips, Path.GetFileNameWithoutExtension(d.FileName));
        if (f.ShowDialog(this) != DialogResult.OK || f.Result == null) return;
        LoadSong(f.Result, null);
        _dirty = true;
        UpdateTitle();
        _status.Text = f.Summary;
    }

    /// <summary>Loads a song (the selftest uses it to show the MIDI import's result).</summary>
    internal void ShowSong(Song song) => LoadSong(song, null);
}
