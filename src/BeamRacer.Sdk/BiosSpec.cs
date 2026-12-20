namespace BeamRacer.Sdk;

/// <summary>
/// A BIOS or firmware file a platform can use. The app adds "BIOS" settings for it (Auto: the user's file when found, else the
/// built-in replacement; Built-in; Original only; and the file itself), finds the file (the chosen path, next to the game, the
/// app's BIOS folder), checks its size, and passes the image in <see cref="LoadRequest.Bios"/>.
/// <para>The BIOS's identity (its CRC32, or 0 for the built-in one) travels with full save states, movies and netplay, as the
/// built-in systems' BIOSes do: a state made with another BIOS switches to it when it is available here, and is refused with a
/// message naming the file otherwise.</para>
/// </summary>
/// <param name="FileName">The usual file name ("glimmer.bin"), searched for next to the game and in the BIOS folder.</param>
/// <param name="Description">What it is, for settings and messages ("Glimmer boot ROM").</param>
public sealed record BiosSpec(string FileName, string Description)
{
    /// <summary>The size in bytes the file must have (0: any size up to 16 MiB).</summary>
    public int Size { get; init; }
    /// <summary>CRC32s of good dumps, for the settings screen's "recognised" note; empty: not checked.</summary>
    public IReadOnlyList<uint> KnownCrcs { get; init; } = [];
    /// <summary>The core has a replacement of its own (used when no file is found, and when the user chooses it).</summary>
    public bool HasBuiltIn { get; init; } = true;
}
