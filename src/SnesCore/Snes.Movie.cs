using NesCore;

namespace SnesCore;

// The emulation choices a movie records (IMovieOptionsCore): the pad latch and the Super FX timing.
public sealed partial class Snes : IMovieOptionsCore
{
    /// <summary>The pads are latched at the vblank's start, as builds before the "options" block did (a button reached the game a
    /// frame later): only while a movie of such a build plays, so it stays in sync. Not saved: the playback sets it.</summary>
    [NonState] bool _latchAtVblank;

    /// <summary>Byte 0: the pad latch, 1 = at the next frame's start (<see cref="AutoJoypad"/>); byte 1: the Super FX timing
    /// (<see cref="SuperFxTiming"/>), FFh without the chip.</summary>
    public byte[] MovieOptions => [1, _superFx != null ? (byte)_superFx.Timing : (byte)0xFF];

    /// <inheritdoc/>
    public void PlayMovieOptions(byte[]? options)
    {
        _latchAtVblank = options is not { Length: > 0 } || options[0] == 0;
        if (_superFx != null && options is { Length: > 1 } && options[1] <= (byte)SuperFxTiming.Documentation)
            _superFx.Timing = (SuperFxTiming)options[1];
    }

    /// <inheritdoc/>
    public void EndMovieOptions() => _latchAtVblank = false;
}
