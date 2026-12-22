using NesCore;
using NesCore.Sync;

namespace NesEmu;

// The Family BASIC Data Recorder (NesCore FamilyTape): loading a tape, the deck buttons and recording to a .wav file.
// The tape is host data: netplay doesn't send it, so the deck is refused during netplay.
public sealed partial class EmulatorHost
{
    string? _tapeRecordPath;

    /// <summary>The tape deck (behind the Family BASIC keyboard).</summary>
    public FamilyTape Tape => Nes.Tape;

    /// <summary>Why the deck can't be used now, or null.</summary>
    public string? TapeBlocked => NetplayActive ? "The tape can't be used during netplay (it is not sent to the other players)" : null;

    /// <summary>Decodes a .wav (or a .zip holding one) and inserts it, stopped at the start. Throws
    /// <see cref="InvalidDataException"/> / <see cref="IOException"/> for a file that can't be used.</summary>
    public string LoadTape(string path)
    {
        if (TapeBlocked is { } why) throw new InvalidOperationException(why);
        using var f = File.OpenRead(path);
        var (bits, length, name) = FamilyTape.DecodeFile(f, Path.GetFileName(path)); // outside the lock: a long tape takes a moment
        lock (EmuLock) Nes.Tape.Insert(bits, length, name);
        return name;
    }

    public void PlayTape() { if (TapeBlocked == null) lock (EmuLock) Nes.Tape.Play(); }
    public void RewindTape() { if (TapeBlocked == null) lock (EmuLock) Nes.Tape.Rewind(); }

    /// <summary>Stops the deck; a running recording is finished and written to its file (returned, else null).</summary>
    public string? StopTape()
    {
        byte[]? wav = null;
        lock (EmuLock)
        {
            Nes.Tape.Stop();
            if (Nes.Tape.Recording)
            {
                Nes.Tape.StopRecording();
                using var ms = new MemoryStream();
                Nes.Tape.SaveWav(ms);
                wav = ms.ToArray();
            }
        }
        if (wav == null || _tapeRecordPath == null) return null;
        string path = _tapeRecordPath;
        _tapeRecordPath = null;
        SaveSync.WriteAtomic(path, wav);
        return path;
    }

    /// <summary>Starts recording what the program writes to tape; <see cref="StopTape"/> writes it to <paramref name="path"/>.</summary>
    public void RecordTape(string path)
    {
        if (TapeBlocked is { } why) throw new InvalidOperationException(why);
        _tapeRecordPath = path;
        lock (EmuLock) Nes.Tape.StartRecording();
    }

    /// <summary>Status bar text for the deck ("" when idle).</summary>
    public string TapeStatus()
    {
        lock (EmuLock) return TapeStatusLocked(Nes.Tape);
    }

    static string TapeStatusLocked(FamilyTape t)
    {
        if (t.Recording) return $"Tape REC {FamilyTapeClock(t.RecordedSeconds)}";
        if (t.Playing && t.HasTape) return $"Tape {FamilyTapeClock(t.PositionSeconds)} / {FamilyTapeClock(t.LengthSeconds)}" + (t.Mismatch ? " (not this state's tape)" : "");
        return "";
    }

    static string FamilyTapeClock(double s) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{(int)s / 60}:{(int)s % 60:D2}");
}
