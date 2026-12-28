using NesCore.ChipStudio;

namespace MusicCore.Studio;

/// <summary>
/// The chip debugger's listener on a chip in a running core (<see cref="LiveChip"/>): keeps the register file as written, the
/// last writes with their times for the write log, and, between <see cref="StartCapture"/> and <see cref="StopCapture"/>, every
/// write for a <see cref="RegisterLog"/>. <see cref="ChipWrite"/> runs on the emulation thread; everything else is called under
/// the emulation lock (the debug viewers' rule), so the monitor needs no lock of its own.
/// </summary>
public sealed class LiveChipMonitor : IChipWriteSink
{
    /// <summary>Writes the write log keeps.</summary>
    public const int RecentCount = 4096;
    /// <summary>The most writes a capture keeps (then it stops by itself).</summary>
    public const int MaxCapture = RegisterLog.MaxWrites;

    readonly RegisterWrite[] _recent = new RegisterWrite[RecentCount];
    int _recentHead, _recentCount;
    List<RegisterWrite>? _capture;
    List<RegisterWrite> _initial = [];
    long _captureStart;
    readonly SoundChip _shadow;

    /// <summary>A monitor for <paramref name="chip"/>, not yet attached.</summary>
    public LiveChipMonitor(LiveChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        Chip = chip;
        _shadow = SoundChips.Create(chip.Kind, chip.Variant, chip.ClockHz);
    }

    /// <summary>The chip listened to.</summary>
    public LiveChip Chip { get; }
    /// <summary>The registers as written since the monitor attached (or as read back, where the chip can be read).</summary>
    public RegisterFile Registers => _shadow.Registers;
    /// <summary>The chip's channels and register-to-channel map (a chip of the same kind that never plays).</summary>
    public SoundChip Model => _shadow;
    /// <summary>Writes seen since attaching.</summary>
    public long TotalWrites { get; private set; }
    /// <summary>True while attached.</summary>
    public bool Attached { get; private set; }
    /// <summary>True while capturing.</summary>
    public bool Capturing => _capture != null;
    /// <summary>Writes captured so far.</summary>
    public int Captured => _capture?.Count ?? 0;
    /// <summary>Ticks since the capture started.</summary>
    public long CaptureTicks => _capture != null ? Chip.Now() - _captureStart : 0;

    /// <summary>Starts listening; the register file starts from what the chip can tell.</summary>
    public void Attach()
    {
        if (Attached) return;
        Chip.Seed?.Invoke(Registers);
        Chip.Attach(this);
        Attached = true;
    }

    /// <summary>Stops listening (a capture in progress is dropped).</summary>
    public void Detach()
    {
        if (!Attached) return;
        Chip.Attach(null);
        Attached = false;
        _capture = null;
    }

    /// <summary>Emulation thread: one write from the chip.</summary>
    public void ChipWrite(int register, byte value)
    {
        int reg = Chip.Register is { } map ? map(register) : register;
        if (reg < 0) return;
        long now = Chip.Now();
        Registers.Record(reg, value);
        TotalWrites++;
        _recent[(_recentHead + _recentCount) % RecentCount] = new RegisterWrite(now, reg, value);
        if (_recentCount < RecentCount) _recentCount++;
        else _recentHead = (_recentHead + 1) % RecentCount;
        if (_capture != null)
        {
            _capture.Add(new RegisterWrite(Math.Max(0, now - _captureStart), reg, value));
            if (_capture.Count >= MaxCapture) _capture = null; // a capture this long is a mistake; the log so far is dropped with it
        }
    }

    /// <summary>The last writes, oldest first, into <paramref name="dest"/>; returns how many.</summary>
    public int Recent(Span<RegisterWrite> dest)
    {
        int n = Math.Min(dest.Length, _recentCount);
        for (int i = 0; i < n; i++) dest[i] = _recent[(_recentHead + _recentCount - n + i) % RecentCount];
        return n;
    }

    /// <summary>Starts a capture: the registers as they stand become the log's initial writes.</summary>
    public void StartCapture()
    {
        Chip.Seed?.Invoke(Registers);
        _initial = [.. Registers.Restore().Select(w => new RegisterWrite(0, w.Register, w.Value))];
        _capture = new List<RegisterWrite>(65536);
        _captureStart = Chip.Now();
    }

    /// <summary>Ends the capture and returns its log (null when none was running).</summary>
    public RegisterLog? StopCapture()
    {
        if (_capture == null) return null;
        var log = new RegisterLog { Chip = Chip.Kind, Variant = Chip.Variant, ClockHz = Chip.ClockHz, TickHz = Chip.TickHz, Length = Math.Max(0, Chip.Now() - _captureStart) };
        log.Initial.AddRange(_initial);
        log.Writes.AddRange(_capture);
        _capture = null;
        return log;
    }
}
