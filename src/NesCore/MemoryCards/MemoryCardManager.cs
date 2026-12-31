using NesCore.Systems;
using NesCore.Sync;

namespace NesCore.MemoryCards;

/// <summary>What the memory card manager needs from an app's host. Called on the UI thread.</summary>
public interface ICardManagerHost
{
    /// <summary>The saves folder (battery saves are "&lt;game&gt;&lt;extension&gt;" in it).</summary>
    string SaveDir { get; }
    /// <summary>The running game's system, or null.</summary>
    ConsoleSystem? RunningSystem { get; }
    /// <summary>The running game's name (its saves' base name), or null.</summary>
    string? RunningGame { get; }
    /// <summary>The battery save file the running game reads and writes (its own, or the shared cards), or null.</summary>
    string? RunningSaveFile { get; }
    /// <summary>The running game's battery save as it is now (written out first), or null.</summary>
    byte[]? RunningSave();
    /// <summary>Settings &gt; PlayStation: every game uses the shared cards unless it chose otherwise.</summary>
    bool Ps1SharedDefault { get; set; }
    /// <summary>A game's own choice (<see cref="Ps1CardChoice.Choices"/>; "" = the default).</summary>
    string Ps1Choice(string game);
    void SetPs1Choice(string game, string choice);
    /// <summary>The Saturn's memories are offered (false until the Saturn core is in the apps).</summary>
    bool SaturnInApps { get; }
}

/// <summary>The systems whose save memories the manager edits.</summary>
public enum CardSystem { PlayStation, SegaCd, PcEngine, Saturn }

/// <summary>Where a pane's card comes from: a slice of a file (a game's battery save, the shared cards, a card file), or bytes
/// read from a file the app cannot write back to (Android's document picker): those are changed in memory until exported.</summary>
public sealed record CardSource(string Label, BackupKind Kind, string? Path, int Offset, int Length)
{
    /// <summary>The game the card belongs to (its saves' base name), or null for the shared cards and other files.</summary>
    public string? Game { get; init; }
    /// <summary>The bytes when there is no path.</summary>
    public byte[]? Bytes { get; init; }
}

/// <summary>A result for the status line; <see cref="Error"/> when nothing was done.</summary>
public sealed record CardResult(string Text, bool Error)
{
    public static CardResult Ok(string text) => new(text, false);
    public static CardResult Fail(string text) => new(text, true);
}

/// <summary>One side of the manager: a card and where it came from.</summary>
public sealed class CardPane
{
    public CardSource? Source { get; internal set; }
    public BackupMedium? Medium { get; internal set; }
}

/// <summary>
/// The memory card manager's logic, shared by the three apps (they only draw it): two panes, each showing one save memory of the
/// chosen system (this game's, another game's, the shared PlayStation cards, or a file), and the edits between them. An edit is
/// written to its file at once (atomically). The running game's own memory is shown but never changed: an edit to it is refused
/// with <see cref="RunningRefusal"/>, because the game keeps its memory in the console and writes it back over the file (its save
/// states keep their own copy too). Close the game to change it.
/// </summary>
public sealed class MemoryCardManager(ICardManagerHost host)
{
    /// <summary>Why the running game's memory cannot be changed.</summary>
    public const string RunningRefusal = "This is the running game's memory: it is read-only while the game runs. Close the game to change it.";
    /// <summary>The menu item (desktop: File; "&amp;" before the access key, as BatterySyncModel's texts), and its description.</summary>
    public const string MenuText = "Memor&y cards…";
    public const string MenuTip = "List, copy, delete and back up the saves on memory cards and backup RAM.";

    public CardPane Left { get; } = new();
    public CardPane Right { get; } = new();
    public CardSystem System { get; private set; } = CardSystem.PlayStation;

    /// <summary>The systems the chooser offers.</summary>
    public IReadOnlyList<CardSystem> Systems => host.SaturnInApps ? [CardSystem.PlayStation, CardSystem.SegaCd, CardSystem.PcEngine, CardSystem.Saturn]
        : [CardSystem.PlayStation, CardSystem.SegaCd, CardSystem.PcEngine];

    public static string SystemName(CardSystem s) => s switch
    {
        CardSystem.PlayStation => "PlayStation memory cards",
        CardSystem.SegaCd => "Sega CD backup RAM",
        CardSystem.PcEngine => "PC Engine backup RAM",
        _ => "Saturn backup memory",
    };

    /// <summary>The system of a running console, if it has memories here.</summary>
    public static CardSystem? SystemOf(ConsoleSystem? s) => s switch
    {
        ConsoleSystem.PlayStation => CardSystem.PlayStation,
        ConsoleSystem.SegaCd => CardSystem.SegaCd,
        ConsoleSystem.PcEngine or ConsoleSystem.PcEngineCd or ConsoleSystem.SuperGrafx => CardSystem.PcEngine,
        ConsoleSystem.Saturn => CardSystem.Saturn,
        _ => null,
    };

    /// <summary>Starts on the running game's system with its memory on the left and the next source on the right.</summary>
    public void Start()
    {
        var s = SystemOf(host.RunningSystem);
        Choose(s is { } x && Systems.Contains(x) ? x : CardSystem.PlayStation);
    }

    /// <summary>Shows another system: the first two sources go into the panes.</summary>
    public void Choose(CardSystem system)
    {
        System = system;
        var src = Sources();
        Show(Left, src.Count > 0 ? src[0] : null);
        Show(Right, src.Count > 1 ? src[1] : null);
    }

    static string GameSystemExtension(CardSystem s) => s == CardSystem.PlayStation ? ".mcr" : ".sav";

    /// <summary>The sources the panes can show for the system: the running game's memory first, the shared cards, then every
    /// other game's battery save of the system in the saves folder (found by its size and layout).</summary>
    public IReadOnlyList<CardSource> Sources()
    {
        var list = new List<CardSource>();
        string? running = SystemOf(host.RunningSystem) == System ? host.RunningSaveFile : null;
        if (running != null) AddFile(list, running, "This game", host.RunningGame, true);
        if (System == CardSystem.PlayStation)
        {
            string shared = Path.Combine(host.SaveDir, Ps1CardChoice.SharedFile);
            if (!SamePath(shared, running)) AddSlots(list, shared, "Shared cards", null);
        }
        string[] files;
        try { files = Directory.Exists(host.SaveDir) ? Directory.GetFiles(host.SaveDir, "*" + GameSystemExtension(System)) : []; }
        catch (IOException) { files = []; }
        catch (UnauthorizedAccessException) { files = []; }
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            if (SamePath(f, running) || Path.GetFileName(f).Equals(Ps1CardChoice.SharedFile, StringComparison.OrdinalIgnoreCase)) continue;
            if (Path.GetFileName(f).EndsWith(".fds.sav", StringComparison.OrdinalIgnoreCase)) continue;
            string game = Path.GetFileNameWithoutExtension(f);
            AddFile(list, f, game, game, false);
        }
        return list;
    }

    void AddFile(List<CardSource> list, string file, string label, string? game, bool running)
    {
        long len;
        try { len = File.Exists(file) ? new FileInfo(file).Length : 0; }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        switch (System)
        {
            case CardSystem.PlayStation:
                AddSlots(list, file, label, game);
                break;
            case CardSystem.SegaCd:
                {
                    // the internal 8 KB, then the RAM cartridge's bytes when the save has them (MdCore's Md.McdSave)
                    if (!running && !SegaCdSave(file, len)) return;
                    list.Add(new CardSource(label + ": internal RAM", BackupKind.SegaCdInternal, file, 0, SegaCdBackupRam.InternalSize) { Game = game });
                    long cart = len - SegaCdBackupRam.InternalSize;
                    if (cart is >= 0x2000 and <= 0x80000 && (cart & (cart - 1)) == 0)
                        list.Add(new CardSource(label + $": RAM cartridge ({cart / 1024} KB)", BackupKind.SegaCdCartridge, file, SegaCdBackupRam.InternalSize, (int)cart) { Game = game });
                    break;
                }
            case CardSystem.PcEngine:
                if (!running && !PceSave(file, len)) return;
                list.Add(new CardSource(label, BackupKind.PceBackup, file, 0, PceBackupRam.Size) { Game = game });
                break;
            case CardSystem.Saturn:
                if (!running && !SaturnSave(file, len)) return;
                list.Add(new CardSource(label + ": internal memory", BackupKind.SaturnInternal, file, 0, SaturnBackupMemory.InternalSize) { Game = game });
                break;
        }
    }

    static void AddSlots(List<CardSource> list, string file, string label, string? game)
    {
        list.Add(new CardSource(label + ": slot 1", BackupKind.Ps1Card, file, 0, Ps1MemoryCard.Size) { Game = game });
        list.Add(new CardSource(label + ": slot 2", BackupKind.Ps1Card, file, Ps1MemoryCard.Size, Ps1MemoryCard.Size) { Game = game });
    }

    static byte[]? Head(string file, int n)
    {
        try
        {
            using var f = File.OpenRead(file);
            var b = new byte[Math.Min(n, (int)Math.Min(int.MaxValue, f.Length))];
            f.ReadExactly(b);
            return b;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>A Sega CD save: 8 KB of internal RAM in a known layout (an all-zero one cannot be told from a cartridge's RAM), and
    /// a RAM cartridge's size after it, or nothing.</summary>
    static bool SegaCdSave(string file, long len)
    {
        long cart = len - SegaCdBackupRam.InternalSize;
        if (!(cart == 0 || cart is >= 0x2000 and <= 0x80000 && (cart & (cart - 1)) == 0)) return false;
        return Head(file, SegaCdBackupRam.InternalSize) is { Length: SegaCdBackupRam.InternalSize } b && new SegaCdBackupRam(b, false).Formatted;
    }

    static bool PceSave(string file, long len) => len == PceBackupRam.Size && Head(file, 4) is { } b && b.AsSpan().SequenceEqual("HUBM"u8);

    static bool SaturnSave(string file, long len) => len == SaturnBackupMemory.InternalSize && Head(file, 16) is { } b && b.AsSpan().SequenceEqual("BackUpRam Format"u8);

    static bool SamePath(string? a, string? b) =>
        a != null && b != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>The source is the running game's own memory (its battery file, the shared cards included when it uses them).</summary>
    public bool IsRunning(CardSource? s) => s?.Path != null && SamePath(s.Path, host.RunningSaveFile);

    /// <summary>Why a pane's card cannot be changed, or null.</summary>
    public string? ReadOnlyReason(CardPane pane) =>
        pane.Source == null || pane.Medium == null ? "Choose a card first." : IsRunning(pane.Source) ? RunningRefusal : null;

    // ---------------------------------------------------------------- opening

    /// <summary>Reads a source into a pane (an unreadable file shows as an error and an empty pane).</summary>
    public CardResult Show(CardPane pane, CardSource? source)
    {
        pane.Source = source;
        pane.Medium = null;
        if (source == null) return CardResult.Ok("");
        try
        {
            var bytes = new byte[source.Length];
            byte[]? whole = source.Bytes ?? (IsRunning(source) ? host.RunningSave() : null) ?? ReadFile(source.Path);
            if (source.Kind == BackupKind.Ps1Card && (whole == null || whole.Length < source.Offset + source.Length))
                bytes = Ps1MemoryCard.Blank().Image; // a card not written yet (slot 2 of a file that holds slot 1 only): a new, formatted card
            else if (whole != null && whole.Length > source.Offset) whole.AsSpan(source.Offset, Math.Min(source.Length, whole.Length - source.Offset)).CopyTo(bytes);
            pane.Medium = BackupMedium.Open(source.Kind, bytes);
            return CardResult.Ok(source.Label + ": " + pane.Medium.Summary);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CardResult.Fail(source.Label + ": " + e.Message);
        }
    }

    static byte[]? ReadFile(string? path) => path != null && File.Exists(path) ? File.ReadAllBytes(path) : null;

    /// <summary>Reads the pane's source again (after the game closed, or another app changed the file).</summary>
    public CardResult Reload(CardPane pane) => Show(pane, pane.Source);

    /// <summary>A card file chosen by the user, as a pane's source: a raw or DexDrive PlayStation card, a Sega CD RAM (8 KB internal,
    /// else a cartridge), a PC Engine RAM, a Saturn memory. With <paramref name="bytes"/> (no path the app can write) the card is
    /// changed in memory until it is exported.</summary>
    public CardResult OpenFile(CardPane pane, string name, string? path, byte[]? bytes = null)
    {
        try
        {
            var data = bytes ?? File.ReadAllBytes(path!);
            CardSource src;
            string label = "File " + Path.GetFileName(name);
            switch (System)
            {
                case CardSystem.PlayStation:
                    {
                        var card = Ps1MemoryCard.ReadCardFile(data, name);
                        // a raw card file is edited in place; a .gme or .mem is read and kept in memory (export writes it again)
                        bool raw = data.Length is Ps1MemoryCard.Size or 2 * Ps1MemoryCard.Size && path != null;
                        src = raw ? new CardSource(label, BackupKind.Ps1Card, path, 0, Ps1MemoryCard.Size) : new CardSource(label, BackupKind.Ps1Card, null, 0, Ps1MemoryCard.Size) { Bytes = card };
                        break;
                    }
                case CardSystem.SegaCd:
                    {
                        var kind = data.Length == SegaCdBackupRam.InternalSize ? BackupKind.SegaCdInternal : BackupKind.SegaCdCartridge;
                        _ = BackupMedium.Open(kind, data); // checks the size
                        src = new CardSource(label, kind, path, 0, data.Length) { Bytes = path == null ? data : null };
                        break;
                    }
                case CardSystem.PcEngine:
                    _ = BackupMedium.Open(BackupKind.PceBackup, data);
                    src = new CardSource(label, BackupKind.PceBackup, path, 0, data.Length) { Bytes = path == null ? data : null };
                    break;
                default:
                    {
                        var kind = data.Length == SaturnBackupMemory.InternalSize ? BackupKind.SaturnInternal : BackupKind.SaturnCartridge;
                        _ = BackupMedium.Open(kind, data);
                        src = new CardSource(label, kind, path, 0, data.Length) { Bytes = path == null ? data : null };
                        break;
                    }
            }
            return Show(pane, src);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return CardResult.Fail(e.Message);
        }
    }

    // ---------------------------------------------------------------- edits

    /// <summary>Runs an edit on a pane's card and writes it back; refused for the running game's memory.</summary>
    CardResult Edit(CardPane pane, Func<BackupMedium, string> edit)
    {
        if (ReadOnlyReason(pane) is { } why) return CardResult.Fail(why);
        var m = pane.Medium!;
        var before = (byte[])m.Image.Clone();
        string text;
        try { text = edit(m); }
        catch (InvalidOperationException e)
        {
            before.CopyTo(m.Image, 0);
            pane.Medium = BackupMedium.Open(m.Kind, m.Image); // the parsed lists again
            return CardResult.Fail(e.Message);
        }
        try { Write(pane); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            before.CopyTo(m.Image, 0);
            pane.Medium = BackupMedium.Open(m.Kind, m.Image);
            return CardResult.Fail("The card could not be written: " + e.Message);
        }
        pane.Medium = BackupMedium.Open(m.Kind, m.Image); // parsed again: an import replaced the bytes under the medium's lists
        return CardResult.Ok(text);
    }

    /// <summary>Puts a pane's card back into its file (the other bytes of the file kept: slot 2 beside slot 1, a Sega CD cartridge
    /// beside the internal RAM). A source without a path keeps the change in memory.</summary>
    void Write(CardPane pane)
    {
        var s = pane.Source!;
        var image = pane.Medium!.Image;
        if (s.Path == null) { image.CopyTo(s.Bytes!, 0); return; }
        var old = ReadFile(s.Path) ?? [];
        var file = old.Length >= s.Offset + s.Length ? old : old.AsSpan().ToArray().Concat(new byte[s.Offset + s.Length - old.Length]).ToArray();
        image.CopyTo(file, s.Offset);
        if (Path.GetDirectoryName(s.Path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        SaveSync.WriteAtomic(s.Path, file);
    }

    public CardPane Other(CardPane p) => ReferenceEquals(p, Left) ? Right : Left;

    /// <summary>Copies (or moves) a save to the other pane's card.</summary>
    public CardResult Copy(CardPane from, int id, bool move)
    {
        var to = Other(from);
        if (from.Medium == null || to.Medium == null) return CardResult.Fail("Choose a card on both sides first.");
        if (from.Source == to.Source || from.Source?.Path != null && SamePath(from.Source.Path, to.Source?.Path) && from.Source.Offset == to.Source!.Offset)
            return CardResult.Fail("Both sides show the same card.");
        if (move && ReadOnlyReason(from) is { } why) return CardResult.Fail(why);
        BackupPayload save;
        try { save = from.Medium.Extract(id); }
        catch (InvalidOperationException e) { return CardResult.Fail(e.Message); }
        var done = Edit(to, m => { m.Add(save); return (move ? "Moved " : "Copied ") + save.Name + " to " + to.Source!.Label + "."; });
        if (done.Error || !move) return done;
        var del = Edit(from, m => { m.Delete(id); return ""; });
        return del.Error ? CardResult.Fail("Copied, but the original could not be deleted: " + del.Text) : done;
    }

    public CardResult Delete(CardPane pane, int id) => Edit(pane, m =>
    {
        string name = m.Entries.FirstOrDefault(e => e.Id == id)?.Title ?? "";
        m.Delete(id);
        return $"Deleted {name}." + (m.Kind == BackupKind.Ps1Card ? " Undelete brings it back while its blocks are not used again." : "");
    });

    public CardResult Undelete(CardPane pane, int id) => Edit(pane, m =>
    {
        m.Undelete(id);
        return "Brought back " + (m.Entries.FirstOrDefault(e => e.Id == id)?.Title ?? "the save") + ".";
    });

    /// <summary>Formats a pane's card (<paramref name="segaLayout"/>: a Sega CD internal RAM in Sega's empty layout instead of the
    /// built-in BIOS's).</summary>
    public CardResult Format(CardPane pane, bool segaLayout = false) => Edit(pane, m =>
    {
        if (segaLayout && m is SegaCdBackupRam s) s.FormatSega(); else m.Format();
        return "Formatted " + pane.Source!.Label + ".";
    });

    /// <summary>The pane's card checked: "No damage found." or what is wrong.</summary>
    public CardResult Check(CardPane pane)
    {
        if (pane.Medium == null) return CardResult.Fail("Choose a card first.");
        var p = pane.Medium.Check();
        return p.Count == 0 ? CardResult.Ok(pane.Source!.Label + ": no damage found.") : CardResult.Fail(pane.Source!.Label + ": " + string.Join(" ", p));
    }

    // ---------------------------------------------------------------- files

    /// <summary>The whole card as a file: a PlayStation card raw (.mcr, .mcd, .mc) or DexDrive (.gme) by the name; the other
    /// memories as they are (.brm, .sav, .bkr).</summary>
    public CardResult ExportCard(CardPane pane, string name, out byte[]? file)
    {
        file = null;
        if (pane.Medium == null) return CardResult.Fail("Choose a card first.");
        if (pane.Medium is Ps1MemoryCard && Path.GetExtension(name).Equals(".psv", StringComparison.OrdinalIgnoreCase)) return CardResult.Fail(Ps1MemoryCard.PsvRefusal);
        file = pane.Medium is Ps1MemoryCard card && Path.GetExtension(name).Equals(".gme", StringComparison.OrdinalIgnoreCase) ? card.ToGme() : (byte[])pane.Medium.Image.Clone();
        return CardResult.Ok($"Exported {pane.Source!.Label} to {Path.GetFileName(name)}.");
    }

    /// <summary>Replaces a pane's whole card with a file's (refused for the running game's).</summary>
    public CardResult ImportCard(CardPane pane, string name, byte[] file) => Edit(pane, m =>
    {
        byte[] image;
        try { image = m is Ps1MemoryCard ? Ps1MemoryCard.ReadCardFile(file, name) : file; }
        catch (InvalidDataException e) { throw new InvalidOperationException(e.Message, e); }
        if (image.Length != m.Image.Length) throw new InvalidOperationException($"The file is {file.Length} bytes; this memory is {m.Image.Length}.");
        image.CopyTo(m.Image, 0);
        return $"Imported {Path.GetFileName(name)}: {BackupMedium.Open(m.Kind, m.Image).Summary}";
    });

    /// <summary>One save as a file: a PlayStation save as .mcs (PSV is refused); the other systems have no single-save file format.</summary>
    public CardResult ExportSave(CardPane pane, int id, string name, out byte[]? file)
    {
        file = null;
        if (pane.Medium is not Ps1MemoryCard c) return CardResult.Fail("Single saves are exported for PlayStation cards only (.mcs); export the whole memory instead.");
        if (Path.GetExtension(name).Equals(".psv", StringComparison.OrdinalIgnoreCase)) return CardResult.Fail(Ps1MemoryCard.PsvRefusal);
        try { file = c.ExportMcs(id); }
        catch (InvalidOperationException e) { return CardResult.Fail(e.Message); }
        return CardResult.Ok($"Exported the save to {Path.GetFileName(name)}.");
    }

    /// <summary>Writes a single save file (.mcs) into a pane's PlayStation card.</summary>
    public CardResult ImportSave(CardPane pane, string name, byte[] file)
    {
        if (pane.Medium is not Ps1MemoryCard) return CardResult.Fail("Single saves are imported into PlayStation cards only (.mcs).");
        if (Path.GetExtension(name).Equals(".psv", StringComparison.OrdinalIgnoreCase)) return CardResult.Fail(Ps1MemoryCard.PsvRefusal);
        BackupPayload save;
        try { save = Ps1MemoryCard.ReadMcs(file); }
        catch (InvalidDataException e) { return CardResult.Fail(e.Message); }
        return Edit(pane, m => { m.Add(save); return $"Imported {save.Name}."; });
    }

    // ---------------------------------------------------------------- the PlayStation card choice

    /// <summary>The game whose card choice the manager shows: the running PlayStation game, else the left pane's game.</summary>
    public string? ChoiceGame => host.RunningSystem == ConsoleSystem.PlayStation && host.RunningGame != null ? host.RunningGame
        : System == CardSystem.PlayStation ? Left.Source?.Game : null;

    public bool SharedDefault
    {
        get => host.Ps1SharedDefault;
        set => host.Ps1SharedDefault = value;
    }

    /// <summary>The index in <see cref="Ps1CardChoice.ChoiceNames"/> of the game's choice.</summary>
    public int ChoiceIndex => ChoiceGame is { } g ? Math.Max(0, Array.IndexOf(Ps1CardChoice.Choices, host.Ps1Choice(g))) : 0;

    public CardResult SetChoice(int index)
    {
        if (ChoiceGame is not { } g) return CardResult.Fail("Open a PlayStation game, or show a game's card on the left, first.");
        if (index < 0 || index >= Ps1CardChoice.Choices.Length) return CardResult.Fail("No such choice.");
        host.SetPs1Choice(g, Ps1CardChoice.Choices[index]);
        bool shared = Ps1CardChoice.UsesShared(host.Ps1SharedDefault, Ps1CardChoice.Choices[index]);
        return CardResult.Ok($"{g} uses {(shared ? "the shared cards" : "its own cards")}" + (host.RunningGame == g ? " from its next start." : "."));
    }
}
