namespace NesCore;

/// <summary>A core with emulation choices that change what a recording does (the Super NES's Super FX timing and its pad latch):
/// a movie stores them in its "options" block (<see cref="Movie.Options"/>) and gives them back before it plays.</summary>
public interface IMovieOptionsCore
{
    /// <summary>The choices to record now (a few bytes in the core's own layout).</summary>
    byte[] MovieOptions { get; }

    /// <summary>Before a playback: the recorded choices, or null for a movie without the block (made by an earlier build), for
    /// which the core takes the behaviour of the builds before the block existed.</summary>
    void PlayMovieOptions(byte[]? options);

    /// <summary>After a recording or playback ends: back to the core's own behaviour where the movie had changed it.</summary>
    void EndMovieOptions();
}
