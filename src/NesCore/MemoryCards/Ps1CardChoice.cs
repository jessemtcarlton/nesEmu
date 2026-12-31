namespace NesCore.MemoryCards;

/// <summary>
/// Which memory cards a PlayStation game gets: its own (the battery save beside its other saves, as before) or the shared set
/// every game can use, by the Settings &gt; PlayStation default and a per-game choice that overrides it. Both apps open the file
/// this names as the game's battery save, so the core sees the chosen cards from the game's start.
/// </summary>
public static class Ps1CardChoice
{
    /// <summary>The shared cards' file in the saves folder: slot 1's card, then slot 2's once it holds anything, as a game's own.</summary>
    public const string SharedFile = "PlayStation shared memory cards.mcr";
    /// <summary>The per-game choices: "" follows the default.</summary>
    public const string Default = "", Own = "own", Shared = "shared";

    /// <summary>The game uses the shared cards.</summary>
    public static bool UsesShared(bool sharedDefault, string? choice) => choice == Shared || (choice != Own && sharedDefault);

    /// <summary>The cards' file for a game whose own battery save is <paramref name="gameSaveFile"/>.</summary>
    public static string FileFor(string gameSaveFile, bool sharedDefault, string? choice) =>
        UsesShared(sharedDefault, choice) ? Path.Combine(Path.GetDirectoryName(gameSaveFile) ?? "", SharedFile) : gameSaveFile;

    /// <summary>The choices' labels in the manager and Settings, in the order of <see cref="Choices"/>.</summary>
    public static readonly string[] ChoiceNames = ["As in Settings", "Its own cards", "The shared cards"];
    public static readonly string[] Choices = [Default, Own, Shared];

    /// <summary>The text for the Settings row and the manager's caption.</summary>
    public const string SharedSettingText = "Every game uses the shared memory cards";
    public const string SharedSettingTip = "One pair of cards for every game, as on a console; a game can still choose its own. Applies at the next start of the game.";
    public const string ChoiceTip = "Which cards this game uses. Applies at the next start of the game.";
}
