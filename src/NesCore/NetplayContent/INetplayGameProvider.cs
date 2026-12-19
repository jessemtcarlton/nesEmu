using NesCore.Systems;

namespace NesCore.NetplayContent;

/// <summary>
/// A netplay joiner's front end, as the session needs it to find, fetch and load the host's game (protocol 8). The session calls
/// these on a worker thread of its own while it keeps the connection alive, so they may take their time (a library search, a
/// question to the user); none is called under the session's or the emulation lock.
/// </summary>
public interface INetplayGameProvider
{
    /// <summary>The image of the game running now (header included, patch applied) and its system, or null. When it is already the
    /// host's game on the host's system nothing is loaded.</summary>
    (byte[] Image, ConsoleSystem System)? Loaded { get; }

    /// <summary>Files that might hold the game: recently opened ones (Tier 0) and the library's (Tier 1).</summary>
    IEnumerable<NetplayCandidate> Candidates(NetplayGameOffer offer, CancellationToken ct);

    /// <summary>No-Intro names for messages (null = none configured).</summary>
    NoIntroDat? Dat { get; }

    /// <summary>This build can take a game from the host (false: the Android store build, compiled without it).</summary>
    bool CanReceiveRom { get; }

    /// <summary>Asks the user whether to take the game the host offers (name, size, system and hash are in the offer). It is held
    /// in memory for the session only. False = decline.</summary>
    Task<bool> AcceptRomAsync(NetplayGameOffer offer, CancellationToken ct);

    /// <summary>Asks the user whether to keep the host's patch (stored in the app's own data folder) or use it for this session only.</summary>
    Task<bool> KeepPatchAsync(NetplayGameOffer offer, CancellationToken ct);

    /// <summary>Loads the game and returns the core that runs it now. Throws (with a message for the user) when it cannot.</summary>
    IConsoleCore Load(NetplayGameLoad load);
}
