using NesCore;

namespace NesEmu;

/// <summary>
/// Tools > Cheats of both desktop apps without its controls: the edits of the running game's cheat list on any system (saved as
/// &lt;rom&gt;.cht and read with the system's codes, <see cref="CheatCodes"/>), the import summary, the cheat database's matching
/// and status line, and every text the windows show.
/// </summary>
public static class CheatEditing
{
    /// <summary>The NES code box's hint (<see cref="CodeHintFor"/> for the running system).</summary>
    public const string CodeHint = "SXIOPO / 8123:AD / 0075=09";
    /// <summary>The NES code box's tip (<see cref="CodeTipFor"/> for the running system).</summary>
    public const string CodeTip = "Game Genie (6 or 8 letters); ROM AAAA:VV or AAAA?CC:VV at $8000-$FFFF; RAM AAAA=VV at $0000-$1FFF or $6000-$7FFF.";

    /// <summary>The system whose codes the window edits: the running game's.</summary>
    public static NesCore.Systems.ConsoleSystem System(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        lock (host.EmuLock) return host.Nes.Cheats.System;
    }

    /// <summary>Why the window cannot edit codes now ("Open a game first.", the music player), or null.</summary>
    public static string? Unavailable(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!host.IsLoaded) return NoGame;
        return CheatCodes.Supported(System(host)) ? null : NotSupported;
    }

    /// <summary>The code box's hint for the running system.</summary>
    public static string CodeHintFor(EmulatorHost host) => CheatCodes.Hint(System(host));

    /// <summary>The code box's tooltip for the running system.</summary>
    public static string CodeTipFor(EmulatorHost host) => CheatCodes.Tip(System(host));

    /// <summary>The paste box's first line for the running system.</summary>
    public static string PasteIntroFor(EmulatorHost host)
    {
        var sys = System(host);
        return sys == NesCore.Systems.ConsoleSystem.Nes ? PasteIntro
            : $"Paste codes: one per line, description before or after ({CheatCodes.Formats(sys)}).";
    }

    /// <summary>The database credit line, or the reason there is no database for the running system.</summary>
    public static string DbCreditFor(EmulatorHost host)
        => CheatDatabase.HasDatabase(System(host)) ? DbCredit : "The cheat database has no " + NesCore.Systems.ConsoleSystems.Name(System(host)) + " games.";
    /// <summary>Tools > Cheats in both desktop apps.</summary>
    public const string MenuTip = "Cheat codes for this game: Game Genie, GameShark, Action Replay, RAM codes.";
    /// <summary>The window's line when the running game takes no codes (the music player).</summary>
    public const string NotSupported = "Cheat codes are not available for this game.";
    public const string DescriptionHint = "Description (optional)";
    public const string DescriptionTip = "An optional name for the code.";
    public const string AddTip = "Add the code to the list for this game.";
    public const string RemoveTip = "Remove the selected code from the list.";
    public const string ImportTip = "Add the codes from a RetroArch .cht file.";
    public const string PasteTip = "Paste a list of codes, one per line.";
    public const string BrowseTip = "Open the cheat database to add codes.";
    public const string CloseTip = "Close the window; the codes and their ticks are kept.";
    public static readonly string[] ColumnTips =
        ["The code as typed. Tick it to turn it on.", "What the code changes: the address, the value and the compare value.", "Your name for the code."];
    public const string NoGame = "Open a game first.";
    public const string ImportTitle = "Import cheats (RetroArch .cht or a code list)";

    // the paste box
    public const string PasteTitle = "Paste cheat list";
    public const string PasteIntro = "Paste codes: one per line, description before or after (Game Genie, AAAA:VV, AAAA?CC:VV, AAAA=VV, PAR 00AAAAVV).";
    public const string PasteImportTip = "Add the codes read from the text to the game's cheat list.";
    public const string CancelTip = "Close without adding anything.";

    // the cheat database
    public const string DbTitle = "Cheat database";
    public const string DbSearchHint = "Search all games…";
    public const string DbSearchTip = "Find a game in the database by words of its name.";
    public const string DbAddTip = "Add the ticked cheats to this game's cheat list, turned off.";
    public const string DbAllTip = "Tick every cheat of the game.";
    public const string DbNoneTip = "Untick every cheat.";
    public static readonly string[] DbColumnTips = ["What the cheat does. Tick the ones to add.", "The code as the database has it."];
    public const string DbCredit = "Cheats from libretro-database (CC-BY-SA 4.0). Nothing is enabled until you tick it in the Cheats window.";

    /// <summary>The window's title: the game it edits.</summary>
    public static string Title(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return "Cheats - " + (host.IsLoaded ? host.RomName : "(no ROM)");
    }

    /// <summary>The running game's cheats, a copy to list.</summary>
    public static Cheat[] List(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        lock (host.EmuLock) return [.. host.Nes.Cheats.Items];
    }

    /// <summary>Adds the code typed. False with <paramref name="error"/> when it is not a code.</summary>
    public static bool TryAdd(EmulatorHost host, string code, string description, out string error)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!CheatImport.TryParseCode(System(host), code ?? "", out var c, out var err)) { error = err ?? "Not a code."; return false; }
        error = "";
        c!.Description = (description ?? "").Trim();
        lock (host.EmuLock) host.Nes.Cheats.Items.Add(c);
        host.CheatsChanged();
        return true;
    }

    /// <summary>Ticks or unticks a code.</summary>
    public static void SetEnabled(EmulatorHost host, Cheat cheat, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(cheat);
        lock (host.EmuLock) cheat.Enabled = enabled;
        host.CheatsChanged();
    }

    /// <summary>Removes a code.</summary>
    public static void Remove(EmulatorHost host, Cheat cheat)
    {
        ArgumentNullException.ThrowIfNull(host);
        lock (host.EmuLock) host.Nes.Cheats.Items.Remove(cheat);
        host.CheatsChanged();
    }

    /// <summary>Adds imported cheats (off unless the source turned them on; duplicates skipped) and says what happened.
    /// <paramref name="nothing"/> is true when the source held no code (the message is then a warning).</summary>
    public static string AddImported(EmulatorHost host, CheatImportResult result, string source, out bool nothing)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(result);
        int added;
        lock (host.EmuLock) added = host.Nes.Cheats.AddNew(result.Cheats);
        host.CheatsChanged();
        int dup = result.Cheats.Count - added;
        nothing = result.Cheats.Count == 0;
        return $"{source}: {added} cheat(s) imported" + (dup > 0 ? $", {dup} already in the list" : "") + $", {result.Skipped} skipped.";
    }

    /// <summary>Reads a cheat file to import, with the NES's codes. Null with <paramref name="error"/> when it cannot be read.</summary>
    public static CheatImportResult? ReadFile(string path, out string error) => ReadFile(path, NesCore.Systems.ConsoleSystem.Nes, out error);

    /// <summary>Reads a cheat file to import, with <paramref name="system"/>'s codes. Null with <paramref name="error"/> when it
    /// cannot be read.</summary>
    public static CheatImportResult? ReadFile(string path, NesCore.Systems.ConsoleSystem system, out string error)
    {
        error = "";
        try { return CheatImport.Parse(File.ReadAllText(path), system); }
        catch (IOException ex) { error = "Cannot read file: " + ex.Message; }
        catch (UnauthorizedAccessException ex) { error = "Cannot read file: " + ex.Message; }
        return null;
    }

    /// <summary>The paste box's line under the text: how many codes it reads.</summary>
    public static string PastePreview(string text, NesCore.Systems.ConsoleSystem system = NesCore.Systems.ConsoleSystem.Nes)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var r = CheatImport.Parse(text, system);
        return r.Summary + (r.Notes.Count > 0 ? " (first: " + r.Notes[0] + ")" : "");
    }

    /// <summary>The names the database matcher gets for the running game: its name (or the patched game's), the file name and
    /// the ROM inside a zip.</summary>
    public static string?[] RomNames(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return [host.RomName, host.RomPath != null ? Path.GetFileName(host.RomPath) : null, host.NesActive ? host.Nes.Cart?.Path : null];
    }

    /// <summary>The database's games to list: those found by <paramref name="query"/>, else the best matches for the ROM, else all.</summary>
    public static IReadOnlyList<CheatDbGame> DbGames(IReadOnlyList<CheatDatabase.MatchResult> matches, string query)
        => DbGames(matches, query, NesCore.Systems.ConsoleSystem.Nes);

    /// <summary>The same in <paramref name="system"/>'s database.</summary>
    public static IReadOnlyList<CheatDbGame> DbGames(IReadOnlyList<CheatDatabase.MatchResult> matches, string query, NesCore.Systems.ConsoleSystem system)
    {
        ArgumentNullException.ThrowIfNull(matches);
        string q = (query ?? "").Trim();
        if (q.Length > 0) return CheatDatabase.Search(system, q, 500);
        var best = matches.Take(30).Select(m => m.Game).ToList();
        return best.Count > 0 ? best : CheatDatabase.GamesOf(system);
    }

    /// <summary>The database window's status line.</summary>
    public static string DbStatus(IReadOnlyList<CheatDatabase.MatchResult> matches, string query, CheatDbGame? game, int cheats, int ticked)
    {
        ArgumentNullException.ThrowIfNull(matches);
        bool searching = !string.IsNullOrEmpty(query);
        if (game == null) return searching ? "No game matches the search." : "No matching game found - search for it above.";
        string how = !searching && matches.Count > 0 && matches[0].Game == game ? " (best match for this ROM)" : "";
        return $"{game.Name}{how}: {cheats} cheats, {ticked} checked";
    }

    /// <summary>A database cheat's first column.</summary>
    public static string DbName(Cheat cheat)
    {
        ArgumentNullException.ThrowIfNull(cheat);
        return cheat.Description.Length > 0 ? cheat.Description : "(no description)";
    }
}
