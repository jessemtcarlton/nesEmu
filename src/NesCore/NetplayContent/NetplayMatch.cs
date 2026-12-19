namespace NesCore.NetplayContent;

/// <summary>A joiner's copy of the host's game (<see cref="NetplayGameMatcher.Find"/>): the file and its unpacked bytes.</summary>
public sealed class NetplayMatch
{
    public required NetplayCandidate Candidate { get; init; }
    /// <summary>The ROM as stored (a zip's entry), header included.</summary>
    public required byte[] Raw { get; init; }
    /// <summary>The ROM's own file name (a zip's entry name).</summary>
    public required string EntryName { get; init; }
    /// <summary>The file is byte for byte the host's unpatched file (same header too), not only the same content.</summary>
    public bool Exact { get; init; }
    public bool Zipped { get; init; }
}
