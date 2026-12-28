using Avalonia.Input;
using MusicCore.Studio;
using MusicCore.Studio.Midi;
using NesCore.ChipStudio;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Debug > Chip Debugger and Tools > Chip Studio (MusicCore's studio, ChipToolsModel shared with the Windows app). The chip
// debugger on the NES and the Game Boy: it listens to the chip, its registers fill, a capture holds writes and loads as a
// loop whose Solo mutes the other channels and whose scopes fill when rendered (no sound thread in a test run), and a saved
// chip log opens again. The chip studio: a two-chip song plays (rendered here), a piano key enters a note and moves the
// cursor, Delete clears it, the order and the chips grow, an instrument setting is typed, the song saves and opens again with
// its title, the WAV export is a RIFF file; the MIDI import makes a song from a small file made here. Every window: a shot,
// the dark theme, tooltips by the house rules.
static partial class SelfTest
{
    static void ChipDebuggerChecks(EmulatorHost h, TestUi ui, string tag, string outDir)
    {
        var w = new ChipDebuggerWindow(h, ui, openAudio: null);
        w.Show();
        Pump();
        try
        {
            Check(w.Monitor is { Attached: true }, $"{tag} chip debugger: it listens to the chip ({w.Monitor?.Chip.Name})");
            bool paused = h.Paused;
            h.Paused = false;
            w.ToggleCapture();
            long start = Interlocked.Read(ref h.FramesRun), end = start + 40;
            PumpUntil(() => Interlocked.Read(ref h.FramesRun) >= end, 8000);
            w.ToggleCapture();
            h.Paused = paused;
            // the test games write their sound registers at reset, before the window listens: one write made here, as the core's
            // write tap makes it (the chip's own register number for the first register listed)
            if (w.Monitor is { } mon && mon.Registers.Count > 0)
                lock (h.EmuLock)
                {
                    int id = mon.Registers.Info(0).Id;
                    var map = mon.Chip.Register;
                    int raw = Enumerable.Range(0, 0x10000).FirstOrDefault(r => (map?.Invoke(r) ?? r) == id, -1);
                    if (raw >= 0) mon.ChipWrite(raw, 0x0F);
                }
            w.SafeRefresh();
            int known = Enumerable.Range(0, w.Registers.RowCount()).Count(r => w.Registers.Cell(r, 2) != "--");
            Check(w.Registers.RowCount() > 0 && known > 0 && w.LogText.Length > 0, $"{tag} chip debugger: {w.Registers.RowCount()} registers listed, {known} written, {w.Monitor?.TotalWrites} writes seen ({Interlocked.Read(ref h.FramesRun) - start} frames run)");
            Check(w.Captured != null && w.Player != null && w.Loop != null, $"{tag} chip debugger: a capture loads as a loop ({w.StatusText})");
            if (w.Loop is { Channels: > 1 } loop && w.Player is { } player)
            {
                loop.SetSolo(0, true);
                Check(!loop.Muted(0) && Enumerable.Range(1, loop.Channels - 1).All(loop.Muted), $"{tag} chip debugger: Solo on the loop's first channel mutes the other {loop.Channels - 1}");
                lock (loop.Lock) player.Render(new float[2048]); // no sound thread in a test run: the render is the selftest's own
                loop.RefreshScopes();
                Check(loop.ScopeCount(0) > 0, $"{tag} chip debugger: the loop's scopes fill when it plays");
                loop.SetSolo(0, false);
            }
            if (w.Captured is { } cap)
            {
                string file = Path.Combine(Path.GetFullPath(outDir), $"avalonia-{tag.ToLowerInvariant().Replace(' ', '-')}.chiplog");
                File.WriteAllBytes(file, cap.ToBytes());
                w.OpenFile(file);
                Check(w.Captured != null && w.Captured.Writes.Count == cap.Writes.Count, $"{tag} chip debugger: a saved chip log opens as the loop ({w.StatusText})");
            }
            using (var shot = Shot(w, "avalonia-chip-debugger-" + tag.ToLowerInvariant().Replace(' ', '-'))) Check(shot != null && DarkCorner(shot), $"{tag} chip debugger: drawn in the dark theme");
            TipsAudit(w, tag + " chip debugger");
            Check(w.RefreshFailures == 0, $"{tag} chip debugger: {w.RefreshFailures} failed refreshes");
        }
        finally { w.Close(); Pump(); }
        Check(w.Monitor is not { Attached: true }, $"{tag} chip debugger: closing it stops listening");
    }

    static void ChipStudioChecks(TestUi ui, string outDir)
    {
        var w = new ChipStudioWindow(ui, openAudio: null, testRun: true);
        w.Show();
        Pump();
        try
        {
            var song = Song.New(ChipKind.Apu2A03);
            song.AddChip(ChipKind.Ym2612);
            song.Instruments.Add(Instrument.Default(ChipKind.Ym2612));
            for (int r = 0; r < 64; r += 4)
            {
                song.Patterns[0][0, r] = new Cell((byte)(37 + r / 4 % 12), 0);
                song.Patterns[0][2, r] = new Cell((byte)(25 + r / 8 % 5), 0);
                song.Patterns[0][5, r] = new Cell((byte)(49 + r / 4 % 7), 1);
            }
            song.Title = "Selftest";
            w.ShowSong(song);
            w.Play(fromCursor: false, sound: false);
            var mix = new float[44100];
            w.Player?.Render(mix);
            double rms = Math.Sqrt(mix.Sum(x => (double)x * x) / mix.Length);
            w.TestFollow();
            Check(rms > 0.01 && w.StatusText.StartsWith("Playing order 00", StringComparison.Ordinal), $"chip studio: the song plays (rms {rms:0.0000}; {w.StatusText})");
            using (Shot(w, "avalonia-chip-studio")) { }
            w.Stop();

            var g = w.Pattern;
            g.Focus();
            g.MoveTo(1, 0, 0);
            bool key = g.Key(Key.Z, KeyModifiers.None);
            var cell = w.Song.Patterns[0][0, 1];
            Check(key && cell.Note == StudioEdit.Note(3, 0) && g.Caret.Row == 2 && w.Dirty, $"chip studio: the Z key enters C-3 and the cursor moves on ({cell})");
            g.MoveTo(1, 0, 0);
            g.Key(Key.Delete, KeyModifiers.None);
            Check(w.Song.Patterns[0][0, 1].IsEmpty, "chip studio: Delete clears the note");
            int orders = w.Song.Order.Count, chips = w.Song.Chips.Count;
            w.TestOrder(OrderEdit.New);
            w.TestAddChip(ChipKind.GbApu);
            Check(w.Song.Order.Count == orders + 1 && w.Song.Chips.Count == chips + 1, $"chip studio: New adds an order entry and Add chip a chip ({w.Song.Order.Count} entries, {w.Song.Chips.Count} chips)");
            if (w.ParamBoxes is [var first, ..])
            {
                first.Text = "3";
                w.ParamEdited(Instrument.ParamNames(w.Song.Instruments[0].Kind)[0].Name, first);
                Check(w.Song.Instruments[0].Get(Instrument.ParamNames(w.Song.Instruments[0].Kind)[0].Name, -1) == 3, "chip studio: an instrument setting typed is kept");
            }
            string dir = Path.GetFullPath(outDir);
            string file = Path.Combine(dir, "avalonia-selftest.brsong");
            bool saved = w.SaveSongTo(file);
            w.ShowSong(Song.New(ChipKind.Apu2A03));
            w.OpenSongFile(file);
            Check(saved && w.Song.Title == "Selftest" && w.Song.Chips.Count == chips + 1 && !w.Dirty, "chip studio: the song saves and opens again");
            string wav = Path.Combine(dir, "avalonia-selftest.wav");
            w.ExportTo(0, wav);
            Check(File.Exists(wav) && File.ReadAllBytes(wav).AsSpan(0, 4).SequenceEqual("RIFF"u8), $"chip studio: the WAV export is a RIFF file ({w.StatusText})");
            using (var shot = Shot(w, "avalonia-chip-studio")) Check(shot != null && DarkCorner(shot), "chip studio: drawn in the dark theme");
            TipsAudit(w, "Chip studio");
        }
        finally { w.Close(); Pump(); }

        // a MIDI import of a small file made here: three notes, then a chord
        byte[] trk = [0x00, 0x90, 60, 100, 0x60, 0x80, 60, 0, 0x00, 0x90, 64, 100, 0x60, 0x80, 64, 0, 0x00, 0x90, 67, 100, 0x00, 0x90, 72, 100,
            0x81, 0x40, 0x80, 67, 0, 0x00, 0x80, 72, 0, 0x00, 0xFF, 0x2F, 0x00];
        byte[] smf = [.. "MThd"u8.ToArray(), 0, 0, 0, 6, 0, 0, 0, 1, 0, 96, .. "MTrk"u8.ToArray(), 0, 0, 0, (byte)trk.Length, .. trk];
        var imp = new MidiImportWindow(MidiFile.Parse(smf), [(ChipKind.Apu2A03, 0)], "selftest");
        imp.Show();
        Pump();
        try
        {
            imp.Make();
            var made = imp.Result;
            Check(made != null && Enumerable.Range(0, made.TrackCount).Any(t => made.Patterns[made.Order[0]][t, 0].Note == Cell.NoteOfKey(60))
                && imp.ReportText.StartsWith("MIDI: ", StringComparison.Ordinal), $"chip studio: the MIDI import makes a song ({imp.Summary})");
            imp.SetPart(0, 1);
            imp.Make();
            Check(imp.Result != null && imp.Summary.Contains("0 of", StringComparison.Ordinal), $"chip studio: Leave out leaves the part out ({imp.Summary})");
            using (var shot = Shot(imp, "avalonia-chip-studio-midi")) Check(shot != null && DarkCorner(shot), "MIDI import: drawn in the dark theme");
            TipsAudit(imp, "MIDI import");
        }
        finally { imp.Close(); Pump(); }
    }
}
