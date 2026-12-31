namespace NesCore.MemoryCards;

/// <summary>The memory card manager's labels and tips, shown by the three apps (STYLE.md "Shared text").</summary>
public static class MemoryCardTexts
{
    public const string Title = "Memory cards";
    public const string SystemTip = "Which console's save memory to show.";
    public const string SourceTip = "The card shown on this side: this game's, another game's, the shared cards or a file.";
    public const string OpenFileTip = "Show a card file on this side: a raw or DexDrive PlayStation card, or a backup RAM saved as a file.";
    public const string ListTip = "The saves on this card. Pick one to copy, move, delete or export it.";
    public const string CopyTip = "Copy the save picked on this side to the card on the other side.";
    public const string MoveTip = "Move the save picked on this side to the other card (copy, then delete here).";
    public const string DeleteTip = "Delete the save picked. On a PlayStation card it can be brought back until its blocks are reused.";
    public const string UndeleteTip = "Bring back a deleted PlayStation save, while its blocks are still free.";
    public const string FormatTip = "Erase this card and write an empty one. Asks first.";
    public const string FormatSegaTip = "Erase this Sega CD RAM and write Sega's empty layout, for an original BIOS. Asks first.";
    public const string CheckTip = "Check the card's checksums and links, and say what is damaged.";
    public const string ImportCardTip = "Replace this whole card with a card file. Asks first.";
    public const string ExportCardTip = "Save this whole card to a file (.mcr raw or .gme for PlayStation cards).";
    public const string ImportSaveTip = "Add a single PlayStation save from a .mcs file to this card.";
    public const string ExportSaveTip = "Save the picked PlayStation save to a .mcs file.";
    public const string SharedTip = Ps1CardChoice.SharedSettingTip;
    public const string ChoiceTip = Ps1CardChoice.ChoiceTip;
    public const string CloseTip = "Close this window.";

    /// <summary>The question before a format.</summary>
    public static string FormatQuestion(string card) => $"Erase every save on {card}?";
    /// <summary>The question before a whole card is replaced.</summary>
    public static string ImportQuestion(string card) => $"Replace every save on {card} with the file's?";
    /// <summary>The question before a delete.</summary>
    public static string DeleteQuestion(string save) => $"Delete {save}?";

    /// <summary>The PlayStation choice's caption: which cards the game uses.</summary>
    public static string ChoiceCaption(MemoryCardManager m) => m.ChoiceGame is { } g
        ? $"Cards for {g}:"
        : "Cards for a game: open a PlayStation game, or show a game's card on the left.";

    /// <summary>The names the source list shows.</summary>
    public static string[] SourceNames(IReadOnlyList<CardSource> s) => [.. s.Select(x => x.Label)];

    /// <summary>One row of a pane's list: the title, the product code, the blocks and the rest.</summary>
    public static string[] Row(BackupEntry e) => [e.Title, e.Product.Length > 0 ? e.Product : e.Name, e.Blocks.ToString(System.Globalization.CultureInfo.InvariantCulture), e.Detail];

    /// <summary>The list's column headings and tips.</summary>
    public static readonly string[] Columns = ["Save", "Code / name", "Size", "Details"];
    public static readonly string[] ColumnTips =
    [
        "The save's title, as the console shows it.", "The product code (PlayStation) or the file's name.",
        "The space it takes: blocks, or bytes on the PC Engine.", "Region, mode, date, and whether it is deleted.",
    ];

    /// <summary>The file types offered for whole cards, by system.</summary>
    public static (string Name, string[] Patterns) CardFiles(CardSystem s) => s switch
    {
        CardSystem.PlayStation => ("PlayStation memory card", ["*.mcr", "*.mcd", "*.mc", "*.gme", "*.mem", "*.ddf", "*.psm", "*.ps"]),
        CardSystem.SegaCd => ("Sega CD backup RAM", ["*.brm", "*.sav", "*.bin"]),
        CardSystem.PcEngine => ("PC Engine backup RAM", ["*.brm", "*.sav", "*.bin"]),
        _ => ("Saturn backup memory", ["*.bkr", "*.bcr", "*.sav", "*.bin"]),
    };

    /// <summary>The name an exported card is offered under.</summary>
    public static string ExportName(CardPane p, CardSystem s)
    {
        string label = (p.Source?.Label ?? "card").Replace(":", " -", StringComparison.Ordinal);
        foreach (char c in Path.GetInvalidFileNameChars()) label = label.Replace(c, '_');
        return label + (s switch { CardSystem.PlayStation => ".mcr", CardSystem.Saturn => ".bkr", _ => ".brm" });
    }
}
