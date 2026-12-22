using NesCore;

namespace CommodoreCore;

/// <summary>
/// The cassette unit (C2N / 1530 Datasette): plays a .tap image's pulses on the read line while the computer's motor line runs
/// the motor and PLAY is down, reports the PLAY key on the sense line. Each pulse ends with a falling edge on the read line
/// (the C64's CIA 1 FLAG pin, the VIC-20's VIA 2 CA1), which is what the KERNAL's and the turbo loaders' timing loops measure.
/// PLAY is pressed as soon as a tape is in (the user cannot reach the key); STOP / rewind are the media menu's.
/// </summary>
public sealed class Datasette
{
    [NonState] int[] _pulses = [];
    /// <summary>The next pulse and the cycles left until its edge.</summary>
    public int Position, Remaining;
    public bool Motor, Loaded;
    /// <summary>The read line (high between edges; low for a few cycles at each pulse's end).</summary>
    public bool ReadLine = true;
    int _low;

    /// <summary>The PLAY key is down (sense line low).</summary>
    public bool PlayPressed => Loaded;

    /// <summary>Puts a tape in (null takes it out), at its start or at <paramref name="position"/>.</summary>
    public void Insert(TapImage? tape, int position = 0)
    {
        _pulses = tape?.Pulses ?? [];
        Loaded = tape != null;
        Position = Math.Clamp(position, 0, _pulses.Length);
        Remaining = Position < _pulses.Length ? _pulses[Position] : 0;
        ReadLine = true;
        _low = 0;
    }

    /// <summary>The pulses (for the firmware's LOAD, which decodes them directly).</summary>
    public int[] Pulses => _pulses;

    /// <summary>Moves the tape to a pulse (after the firmware's LOAD read the blocks there).</summary>
    public void Seek(int pulse)
    {
        Position = Math.Clamp(pulse, 0, _pulses.Length);
        Remaining = Position < _pulses.Length ? _pulses[Position] : 0;
    }

    /// <summary>One machine cycle; true when the read line fell (an edge for the FLAG / CA1 input).</summary>
    public bool Tick()
    {
        if (_low > 0 && --_low == 0) ReadLine = true;
        if (!Motor || !Loaded || Position >= _pulses.Length) return false;
        if (--Remaining > 0) return false;
        Position++;
        Remaining = Position < _pulses.Length ? _pulses[Position] : 0;
        ReadLine = false;
        _low = 8;
        return true;
    }

    /// <summary>Runs many cycles at once when nothing listens closely (fast path); returns the number of edges.</summary>
    public int Advance(int cycles)
    {
        int edges = 0;
        for (int i = 0; i < cycles; i++) if (Tick()) edges++;
        return edges;
    }
}
