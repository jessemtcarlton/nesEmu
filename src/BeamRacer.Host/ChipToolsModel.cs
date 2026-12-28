using System.Globalization;
using System.Text;
using MusicCore.Studio;
using MusicCore.Studio.Export;
using MusicCore.Studio.Midi;
using NesCore.ChipStudio;

namespace NesEmu;

/// <summary>
/// What Tools > Chip Studio, its MIDI import and Debug > Chip Debugger say and do outside the controls, the same in the
/// Windows app (NesEmu/ChipStudio) and the cross-platform app (BeamRacer.Avalonia): the texts and tips, the file types, the
/// recent-writes text, opening a chip log or a VGM, and the MIDI import's part lines and transcode.
/// </summary>
public static class ChipToolsModel
{
    // ---- menus
    public const string StudioMenuTip = "Write music for any emulated sound chip; import MIDI; export WAV, VGM, NSF.";
    public const string DebuggerMenuTip = "The sound chip's registers and writes; capture and loop them.";

    // ---- the chip debugger
    public const string CaptureTip = "Record every write to the chip from now until Stop.";
    public const string LoopTip = "Play the captured writes in a loop on the chip alone; the game pauses.";
    public const string SaveLogTip = "Save the capture as a BeamRacer chip log (.chiplog).";
    public const string VgmTip = "Save the capture as a VGM file (chips that VGM has a command for).";
    public const string OpenLogTip = "Open a chip log or a VGM file and play it in a loop.";
    public const string PickTip = "The sound chip to watch (the Mega Drive has two).";
    public const string UnknownChip = "This system's sound chip is not one the chip debugger knows.";
    public const string NoChipInFile = "The file has no chip the chip debugger plays.";
    public const string MuteTip = "Stop hearing this channel (the registers are not changed).";
    public const string SoloTip = "Hear this channel alone.";
    public const string WritesTip = "The last writes to the chip: the time, the register and the value.";
    public static readonly (string Header, string Tip)[] RegisterColumns =
    [
        ("Register", "The register's address or number."),
        ("Name", "What the register does."),
        ("Value", "The last value written (-- until one is seen)."),
    ];
    public static readonly (string Name, string[] Patterns) ChipLogType = ("Chip logs (*.chiplog)", ["*.chiplog"]);
    public static readonly (string Name, string[] Patterns) VgmType = ("VGM files (*.vgm)", ["*.vgm"]);
    public static readonly (string Name, string[] Patterns) LogOrVgmType = ("Chip logs and VGM files", ["*.chiplog", "*.vgm", "*.vgz"]);

    /// <summary>The status after a capture or a file loads: the chip, the writes and the length.</summary>
    public static string LoopText(RegisterLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        return string.Create(CultureInfo.InvariantCulture, $"{SoundChips.Name(log.Chip, log.Variant)}: {log.Writes.Count} writes, {log.Seconds:0.00} s");
    }

    /// <summary>The status while capturing.</summary>
    public static string CapturingText(LiveChipMonitor mon)
    {
        ArgumentNullException.ThrowIfNull(mon);
        return string.Create(CultureInfo.InvariantCulture, $"Capturing: {mon.Captured} writes, {mon.CaptureTicks / mon.Chip.TickHz:0.0} s");
    }

    /// <summary>The recent writes, newest first: "  0.123456 s  NR10       80" lines ending in <paramref name="newLine"/>.</summary>
    public static string RecentText(LiveChipMonitor mon, RegisterWrite[] buffer, string newLine = "\n")
    {
        ArgumentNullException.ThrowIfNull(mon);
        ArgumentNullException.ThrowIfNull(buffer);
        int n = mon.Recent(buffer);
        var regs = mon.Registers;
        var sb = new StringBuilder();
        double tick = mon.Chip.TickHz;
        for (int i = n - 1; i >= 0; i--)
        {
            var w = buffer[i];
            int slot = regs.Slot(w.Register);
            string name = slot >= 0 ? regs.Info(slot).Label : w.Register.ToString("X", CultureInfo.InvariantCulture);
            sb.Append(CultureInfo.InvariantCulture, $"{w.Time / tick,12:0.000000} s  {name,-10} {w.Value:X2}").Append(newLine);
        }
        return sb.ToString();
    }

    /// <summary>A chip log or a VGM read for the loop: the first chip's log, and how many chips the file had (0: none to play).</summary>
    public static RegisterLog? ReadLog(byte[] bytes, out int chips)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.AsSpan().StartsWith("BRCHIPLOG"u8)) { chips = 1; return RegisterLog.Load(bytes); }
        var logs = VgmFile.Read(bytes);
        chips = logs.Count;
        return logs.Count > 0 ? logs[0] : null;
    }

    /// <summary>The capture as a VGM; <paramref name="skipped"/> names what VGM has no command for.</summary>
    public static byte[] Vgm(RegisterLog log, List<string> skipped) => VgmFile.Write([log], loopSample: 0, skipped: skipped);

    /// <summary>The file name a capture is saved under.</summary>
    public static string LogName(RegisterLog log, string ext) => SoundChips.Code(log.Chip) + ext;

    // ---- the chip studio
    public const string Title = "Chip Studio";
    public const string PlayTip = "Plays the song from the start (F5); again to stop (F8).";
    public const string PlayHereTip = "Plays from the cursor's row (F6).";
    public const string TickTip = "Ticks a second: the drivers update the chips once a tick.";
    public const string SpeedTip = "Ticks a row.";
    public const string RowsTip = "Rows of the pattern shown.";
    public const string OctaveTip = "The octave the piano keys enter notes in.";
    public const string StepTip = "Rows the cursor moves after an entry.";
    public const string TitleTip = "The song's title, saved with it and written into the exports.";
    public const string AuthorTip = "The song's author.";
    public const string ChipMuteTip = "Silence this chip.";
    public const string VolumeTip = "The chip's volume (the middle is as it plays).";
    public const string PanTip = "The chip's place between left and right.";
    public const string SettingTip = "The chip's setting (hover a row for its meaning).";
    public const string ValueTip = "Its value; type a number.";
    public const string EnvelopeHint = "Volume envelope: 15 12 9 6 …";
    public const string ArpeggioHint = "Arpeggio (semitones): 0 4 7 …";
    public const string WaveHint = "Wave: 32 values 0-63";
    public const string EnvelopeTip = "The volume at each tick of a note, 0 to 15; the last value holds.";
    public const string ArpeggioTip = "Semitones added at each tick of a note; the list repeats.";
    public const string WaveTip = "The wave the chip plays, 32 values of 0 to 63.";
    public const string GridTip = "Piano keys enter notes, minus a note off, hex digits the other columns; Delete clears. Click a track's name to mute it.";
    public const string OrderTip = "The patterns in the order the song plays them.";
    public const string InstrumentsTip = "The song's instruments; the selected one is entered with each note.";
    public const string SaveChanges = "Save the changes to the song?";
    public const string ImportMidiTip = "A MIDI file made into a song for the chips of this song.";
    public static readonly (string Name, string[] Patterns) SongType = ("BeamRacer songs (*.brsong)", ["*.brsong"]);
    public static readonly (string Name, string[] Patterns) MidiType = ("MIDI files (*.mid;*.midi;*.rmi)", ["*.mid", "*.midi", "*.rmi"]);

    /// <summary>The order list's buttons: text, tip, edit.</summary>
    public static readonly (string Text, string Tip, OrderEdit Edit)[] OrderButtons =
    [
        ("New", "A new empty pattern at the end of the order.", OrderEdit.New),
        ("Repeat", "The selected pattern again, after it.", OrderEdit.Repeat),
        ("Copy", "A copy of the selected pattern, after it.", OrderEdit.Copy),
        ("Remove", "Takes the entry out of the order (the pattern is kept).", OrderEdit.Remove),
        ("Up", "Moves the entry earlier.", OrderEdit.Up),
        ("Down", "Moves the entry later.", OrderEdit.Down),
        ("Loop here", "The song loops back to this entry.", OrderEdit.LoopHere),
        ("+1", "The entry plays the next pattern.", OrderEdit.NextPattern),
        ("-1", "The entry plays the previous pattern.", OrderEdit.PreviousPattern),
    ];
    public const string AddInstrumentTip = "A new instrument for the chip of the track the cursor is on.";
    public const string CopyInstrumentTip = "A copy of the selected instrument.";
    public const string RenameInstrumentTip = "Renames the selected instrument.";

    /// <summary>The exports: menu text, tip, file type, extension.</summary>
    public static readonly (string Text, string Tip, (string Name, string[] Patterns) Type, string Ext)[] Exports =
    [
        ("&WAV…", "The song once through, as 16-bit stereo.", ("WAV files (*.wav)", ["*.wav"]), ".wav"),
        ("&VGM…", "The chips VGM has commands for, with the song's loop.", ("VGM files (*.vgm)", ["*.vgm"]), ".vgm"),
        ("&NSF…", "The song's 2A03 (and its expansion chip) as an NSF.", ("NSF files (*.nsf)", ["*.nsf"]), ".nsf"),
        ("&Chip logs…", "Each chip's register writes, for the chip debugger's loop.", ("Chip logs (*.chiplog)", ["*.chiplog"]), ".chiplog"),
    ];

    /// <summary>The bytes of export <paramref name="index"/> (WAV, VGM or NSF) of <paramref name="song"/>.</summary>
    public static byte[] Export(int index, Song song, List<string> skipped) => index switch
    {
        0 => SongExport.Wav(song),
        1 => SongExport.Vgm(song, skipped),
        _ => SongExport.Nsf(song),
    };

    /// <summary>Writes each chip's log beside <paramref name="folder"/>; the number written.</summary>
    public static int ExportLogs(Song song, string folder)
    {
        ArgumentNullException.ThrowIfNull(song);
        var logs = SongExport.Logs(song, out _);
        for (int i = 0; i < logs.Count; i++)
            File.WriteAllBytes(Path.Combine(folder, $"{StudioEdit.SafeName(song.Title, "song")}-{i + 1}-{SoundChips.Code(logs[i].Chip)}.chiplog"), logs[i].ToBytes());
        return logs.Count;
    }

    /// <summary>A song read from a .brsong file.</summary>
    public static Song ReadSong(string path)
    {
        if (new FileInfo(path).Length > SongFile.MaxBytes) throw new InvalidDataException("The file is larger than a song can be.");
        return SongFile.Read(File.ReadAllText(path));
    }

    /// <summary>The instrument list's line.</summary>
    public static string InstrumentText(Song song, int i)
    {
        ArgumentNullException.ThrowIfNull(song);
        return string.Create(CultureInfo.InvariantCulture, $"{i:X2} {song.Instruments[i].Name} ({SoundChips.Name(song.Instruments[i].Kind)})");
    }

    /// <summary>The window's title: the file and a star when changed.</summary>
    public static string WindowTitle(string? path, bool dirty) => Title + " - " + (path != null ? Path.GetFileName(path) : "untitled") + (dirty ? " *" : "");

    /// <summary>The status while playing.</summary>
    public static string PlayingText(int order, int row) => string.Create(CultureInfo.InvariantCulture, $"Playing order {order:X2}, row {row:X2}");

    // ---- the MIDI import
    public const int MidiMaxRows = 48;
    public const string MidiMapTip = "Where the part plays: Auto (by range), Leave out, or a track.";
    public const string MidiPreviewTip = "Transcode with these choices and show the report.";
    public const string MidiImportTip = "Make the song and open it in the studio.";
    public const string MidiCancelTip = "Close without importing.";
    public const string MidiRowsTip = "Rows a quarter note (4: a row is a sixteenth).";
    public const string MidiTransposeTip = "Semitones added to every melodic note.";
    public const string MidiReportTip = "What the transcoder did with each part.";

    /// <summary>A part's line: its name, channel, notes, range and polyphony.</summary>
    public static string PartText(MidiPart p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return string.Create(CultureInfo.InvariantCulture,
            $"{(p.Name.Length > 0 ? p.Name : "Track " + p.Track)}, channel {p.Channel + 1}{(p.Drums ? " (drums)" : "")}: {p.Notes.Count} notes, {Cell.NoteText(Cell.NoteOfKey(p.LowKey))} to {Cell.NoteText(Cell.NoteOfKey(p.HighKey))}, {p.Polyphony} at once");
    }

    /// <summary>The file's line: notes, length and tempo.</summary>
    public static string MidiText(MidiFile midi)
    {
        ArgumentNullException.ThrowIfNull(midi);
        return string.Create(CultureInfo.InvariantCulture, $"{midi.Notes.Count} notes, {(midi.Notes.Count > 0 ? midi.Notes.Max(n => n.End) : 0):0.0} s, {midi.Bpm:0} BPM");
    }

    /// <summary>The track choices of a part: Auto, Leave out, then each track of <paramref name="chips"/>.</summary>
    public static List<string> TrackChoices(List<(ChipKind Kind, int Variant)> chips)
    {
        ArgumentNullException.ThrowIfNull(chips);
        var list = new List<string> { "Auto", "Leave out" };
        foreach (var (k, v) in chips)
            foreach (var t in ChipDriver.Layout(k, v)) list.Add($"{SoundChips.Name(k, v)}: {t.Name}");
        return list;
    }

    /// <summary>The song the import makes with the dialog's choices (one per part shown: 0 Auto, 1 Leave out, 2+ a track), and
    /// the report: its summary line, then the transcoder's lines.</summary>
    public static (Song Song, string Summary, string Report) Transcode(MidiFile midi, List<(ChipKind Kind, int Variant)> chips, List<MidiPart> parts,
        IReadOnlyList<int> choices, int rowsPerBeat, int transpose, string name, string newLine = "\n")
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(choices);
        var o = new TranscodeOptions { RowsPerBeat = rowsPerBeat, Transpose = transpose };
        for (int i = 0; i < choices.Count && i < parts.Count; i++)
        {
            if (choices[i] == 1) o.Tracks[parts[i].Index] = [];
            else if (choices[i] >= 2) o.Tracks[parts[i].Index] = [choices[i] - 2];
        }
        var (song, rep) = MidiTranscoder.Transcode(midi, chips, o);
        if (song.Title.Length == 0) song.Title = name;
        string summary = $"MIDI: {rep.NotesPlaced} of {rep.NotesIn} notes placed, {rep.NotesDropped} left out, {rep.NotesTransposed} moved by octaves";
        return (song, summary, summary + newLine + string.Join(newLine, rep.Lines));
    }
}
