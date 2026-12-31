namespace NesCore.Systems;

/// <summary>A core that knows which devices its game needs (the header, or a public list of games and their devices): the apps
/// plug them in when Choose devices by the game is on.</summary>
public interface IDevicePlugCore
{
    /// <summary>The choice for each of the layout's <see cref="InputLayout.Plugs"/> the game needs (-1: no opinion), or null.</summary>
    IReadOnlyList<int>? SuggestedPlugs();
}
