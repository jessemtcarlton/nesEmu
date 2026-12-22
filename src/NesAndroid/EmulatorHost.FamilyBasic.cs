using NesCore;

namespace NesAndroid;

// The Family BASIC Data Recorder (NesCore FamilyTape): loading a tape, the deck buttons and recording. The activity owns the
// files (Storage Access Framework); this side decodes and holds the deck under the emulation lock. The tape is host data:
// netplay doesn't send it, so the deck is refused during netplay.
public sealed partial class EmulatorHost
{
    /// <summary>The tape deck (behind the Family BASIC keyboard).</summary>
    public FamilyTape Tape => Nes.Tape;

    /// <summary>The running game has the Family BASIC keyboard plugged in.</summary>
    public bool FamilyKeyboardPlugged => IsLoaded && NesActive && Nes.InputConfig.Expansion == ExpansionDevice.FamilyBasicKeyboard;

    /// <summary>Why the deck can't be used now, or null.</summary>
    public string? TapeBlocked => NetplayActive ? "The tape can't be used during netplay (it is not sent to the other players)" : null;

    /// <summary>Decodes a .wav (or a .zip holding one) and inserts it, stopped at the start; returns the tape's name. Throws
    /// <see cref="InvalidDataException"/> for a file that can't be used.</summary>
    public string LoadTape(Stream file, string fileName)
    {
        if (TapeBlocked is { } why) throw new InvalidOperationException(why);
        var (bits, length, name) = FamilyTape.DecodeFile(file, fileName); // outside the lock: a long tape takes a moment
        lock (EmuLock) Nes.Tape.Insert(bits, length, name);
        return name;
    }

    public void PlayTape() { if (TapeBlocked == null) lock (EmuLock) Nes.Tape.Play(); }
    public void RewindTape() { if (TapeBlocked == null) lock (EmuLock) Nes.Tape.Rewind(); }

    /// <summary>Starts recording what the program writes to tape (<see cref="StopTape"/> returns it as a .wav).</summary>
    public void RecordTape()
    {
        if (TapeBlocked is { } why) throw new InvalidOperationException(why);
        lock (EmuLock) Nes.Tape.StartRecording();
    }

    /// <summary>Stops the deck; a running recording is finished and returned as a .wav file's bytes (else null).</summary>
    public byte[]? StopTape()
    {
        lock (EmuLock)
        {
            Nes.Tape.Stop();
            if (!Nes.Tape.Recording) return null;
            Nes.Tape.StopRecording();
            using var ms = new MemoryStream();
            Nes.Tape.SaveWav(ms);
            return ms.ToArray();
        }
    }

    /// <summary>Overlay text for the deck ("" when idle).</summary>
    public string TapeStatus()
    {
        lock (EmuLock)
        {
            var t = Nes.Tape;
            if (t.Recording) return "Tape REC " + Clock(t.RecordedSeconds);
            if (t.Playing && t.HasTape) return "Tape " + Clock(t.PositionSeconds) + " / " + Clock(t.LengthSeconds) + (t.Mismatch ? " (not this state's tape)" : "");
            return "";
        }

        static string Clock(double s) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{(int)s / 60}:{(int)s % 60:D2}");
    }
}
