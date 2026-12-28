using MusicCore.Studio;
using MusicCore.Studio.Midi;
using NesCore.ChipStudio;
using NesEmu.ChipStudio;

namespace NesEmu;

// Selftest: the chip debugger on the NES (and on a Game Boy when its test ROM is there): registers fill, a capture holds writes
// and loads as a loop; the chip studio plays a song (rendered here, no sound thread) and shows a MIDI import. Each window is
// shot and theme-audited.
static partial class Program
{
    static int ChipStudioSelfTest(MainForm form, EmulatorHost host, string? nesRom, string? gbRom, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: chip studio: FAIL " + what); } }
        gbRom ??= FindUp(Path.Combine("testroms", "gb", "acid2", "dmg-acid2.gb"));
        foreach (var (rom, system) in new[] { (nesRom, "nes"), (gbRom, "gb") })
        {
            if (rom == null || !File.Exists(rom)) continue;
            host.Paused = false;
            if (!form.OpenRom(rom)) { Console.Error.WriteLine("selftest: chip studio: could not open " + rom); return 40; }
            Pump(150);
            Check(form.SystemItemOffered("C&hip Debugger"), $"the {system} offers the chip debugger");
            var dbg = form.ShowChipDebugger();
            Pump(100);
            Check(dbg.Monitor is { Attached: true }, $"{system}: the chip debugger listens to the chip");
            dbg.ToggleCapture();
            Pump(400);
            dbg.ToggleCapture();
            dbg.SafeRefresh();
            Check(dbg.Captured != null && dbg.Player != null, $"{system}: a capture loads as a loop");
            dbg.Player?.Render(new float[2048]); // no sound thread runs here: the render is the selftest's own
            Check(dbg.RefreshFailures == 0, $"{system}: the chip debugger refreshes without an error ({dbg.RefreshFailures} failed)");
            Console.WriteLine($"selftest: chip debugger {system}: {dbg.Monitor?.TotalWrites ?? 0} writes seen, {dbg.Captured?.Writes.Count ?? 0} captured");
            shot(dbg, "chip-debugger-" + system);
            dbg.Close();
            Pump(30);
        }

        var studio = form.ShowChipStudio();
        Pump(100);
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
        studio.ShowSong(song);
        studio.Play(fromCursor: false, sound: false);
        var mix = new float[44100];
        studio.Player?.Render(mix);
        double rms = Math.Sqrt(mix.Sum(x => (double)x * x) / mix.Length);
        Check(rms > 0.01, $"the chip studio plays its song (rms {rms:0.0000})");
        Pump(100);
        shot(studio, "chip-studio");
        studio.Stop();
        // a MIDI import of a small file made here: three notes, then a chord
        byte[] trk = [0x00, 0x90, 60, 100, 0x60, 0x80, 60, 0, 0x00, 0x90, 64, 100, 0x60, 0x80, 64, 0, 0x00, 0x90, 67, 100, 0x00, 0x90, 72, 100,
            0x81, 0x40, 0x80, 67, 0, 0x00, 0x80, 72, 0, 0x00, 0xFF, 0x2F, 0x00];
        byte[] smf = [.. "MThd"u8.ToArray(), 0, 0, 0, 6, 0, 0, 0, 1, 0, 96, .. "MTrk"u8.ToArray(), 0, 0, 0, (byte)trk.Length, .. trk];
        using (var imp = new MidiImportForm(MidiFile.Parse(smf), [(ChipKind.Apu2A03, 0)], "selftest"))
        {
            imp.Show(form);
            Pump(100);
            imp.Make();
            var made = imp.Result;
            Check(made != null && Enumerable.Range(0, made.TrackCount).Any(t => made.Patterns[made.Order[0]][t, 0].Note == Cell.NoteOfKey(60)), "the MIDI import makes a song");
            shot(imp, "chip-studio-midi");
            imp.Close();
        }
        studio.Close();
        Pump(30);
        Console.WriteLine($"selftest: chip studio pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 41;
    }
}
