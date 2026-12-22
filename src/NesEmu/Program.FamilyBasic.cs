namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Family BASIC pass on the selftest ROM: plug in the keyboard, turn keyboard mode on (a hotkey key is then
    /// typed, not run, and the toggle turns it off again), held PC keys reach the frame as key codes, and the tape deck records
    /// the program's $4016 output to a .wav that loads back as a tape and plays.
    /// </summary>
    static int FamilyBasicSelfTest(MainForm form, EmulatorHost host, string rom, string outDir)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: Family BASIC: FAIL " + what); } }
        if (!OpenAndRun(form, host, rom, 10)) { Check(false, "open " + rom); return 70; }
        foreach (var problem in form.FamilyBasicSelfTest(Path.Combine(outDir, "familybasic-tape.wav"))) Check(false, problem);
        RunFrames(host, 30);
        host.StopTape(); // finishes the recording file
        string wav = Path.Combine(outDir, "familybasic-tape.wav");
        Check(File.Exists(wav) && new FileInfo(wav).Length >= 44, "the recording was written");
        try
        {
            host.LoadTape(wav);
            host.PlayTape();
            RunFrames(host, 30);
            Check(host.Tape.HasTape && host.Tape.Playing && host.Tape.PositionSeconds > 0.3, $"the recording loads back and plays ({host.Tape.PositionSeconds:0.00} s)");
            host.StopTape();
            host.RewindTape();
            Check(host.Tape.PositionSeconds == 0, "rewind");
        }
        catch (InvalidDataException e) { Check(false, "load the recording: " + e.Message); }
        form.FamilyBasicSelfTestDone();
        Console.WriteLine($"selftest: Family BASIC pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 71;
    }
}
