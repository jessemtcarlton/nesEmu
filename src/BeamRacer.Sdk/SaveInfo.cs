namespace BeamRacer.Sdk;

/// <summary>Battery saves of a platform (<see cref="IPlatformCore.SaveRam"/>): written by the app to the save folder, named after
/// the game.</summary>
public sealed record SaveInfo
{
    /// <summary>The save file's extension (".sav").</summary>
    public string Extension { get; init; } = ".sav";
    /// <summary>The sizes a save file may have when the user imports one; empty: any size up to 1 MiB.</summary>
    public IReadOnlyList<int> ValidSizes { get; init; } = [];
}
