using NesCore.Library;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// File > Patch: IPS / UPS / BPS patches, as the Windows app's MainForm.Patch.cs. A patched game is a game of its own (its own saves,
// library entry and recent entry: Settings.PatchedGames); applying a patch restarts the game, and a battery save can be copied over.
sealed partial class AppCommands
{
    /// <summary>The patch file types.</summary>
    public static readonly IReadOnlyList<(string Name, string[] Patterns)> PatchTypes = [($"Patches (*{string.Join(", *", NesCore.RomPatcher.Extensions)})", [.. NesCore.RomPatcher.Extensions.Select(e => "*" + e)]), ("All files", ["*.*"])];

    /// <summary>A game with its own file is running (a patch can be applied to it).</summary>
    public bool CanPatch => Host.IsLoaded && Host.RomPath != null;

    /// <summary>File &gt; Patch &gt; Apply a patch (the running game) or Open a game with a patch (no game: the game, then the patch).</summary>
    public async Task ApplyPatchDialog()
    {
        if (!CanPatch) { await OpenWithPatchDialog(null).ConfigureAwait(true); return; }
        string? patch = await Ui.PickFile("Apply a patch to " + GameName, PatchTypes, Path.GetDirectoryName(Host.PatchPath ?? Host.RomPath)).ConfigureAwait(true);
        if (patch != null) await ApplyPatch(patch).ConfigureAwait(true);
    }

    /// <summary>Asks for the game (and the patch, unless given), then opens both.</summary>
    public async Task OpenWithPatchDialog(string? patch)
    {
        string? rom = await Ui.PickFile(patch == null ? "Open a game with a patch (step 1 of 2: the game)" : "Choose the game to apply \"" + Path.GetFileName(patch) + "\" to",
            GameFileTypes.All(), null).ConfigureAwait(true);
        if (rom == null) return;
        patch ??= await Ui.PickFile("Open a game with a patch (step 2 of 2: the patch)", PatchTypes, Path.GetDirectoryName(rom)).ConfigureAwait(true);
        if (patch != null) OpenGame(rom, null, patch);
    }

    /// <summary>The running game's name as the title shows it (a patched game's remembered name).</summary>
    public string GameName => Host.RomPath == null ? Host.EphemeralName ?? "" : Session.Settings.DisplayName(Host.RomPath, Host.PatchPath);

    /// <summary>Restarts the running game with <paramref name="patch"/>; the game keeps running when the patch does not fit. With
    /// no game, asks for the game first. A battery save can be copied to the patched game (translations keep the save format).</summary>
    public async Task<bool> ApplyPatch(string patch, bool confirm = true)
    {
        if (!CanPatch) { await OpenWithPatchDialog(patch).ConfigureAwait(true); return Host.PatchPath != null; }
        if (!File.Exists(patch)) { Ui.Warn("BeamRacer", "Patch file not found:\n" + patch); return false; }
        if (confirm && !await ConfirmRestart("Applying a patch").ConfigureAwait(true)) return false;
        string rom = Host.RomPath!;
        byte[]? oldSave = Host.GetBatteryBytes();
        if (oldSave != null && oldSave.All(b => b == 0)) oldSave = null;
        bool hadPatchedSave = File.Exists(EmulatorHost.SavePathFor(EmulatorHost.RomNameFor(rom, patch)));
        if (!OpenGame(rom, null, patch)) return false;
        if (oldSave != null && !hadPatchedSave && Host.HasBattery
            && await Ui.Ask("BeamRacer - battery save", $"Copy the current save to the patched game \"{GameName}\"?\n\nThe patched game keeps its own save file; translations usually " +
                   "work with the original's save, ROM hacks often do not. The unpatched game's save is not changed.").ConfigureAwait(true))
        {
            try { Host.ImportBattery(oldSave); Ui.Status("Copied the save to " + GameName); }
            catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) { Ui.Warn("BeamRacer", "The save was not copied: " + e.Message); }
        }
        return true;
    }

    /// <summary>File &gt; Patch &gt; Remove the patch: the unpatched game, with its own saves.</summary>
    public async Task<bool> RemovePatch(bool confirm = true)
    {
        if (Host.RomPath == null || Host.PatchPath == null) return false;
        if (confirm && !await ConfirmRestart("Removing the patch").ConfigureAwait(true)) return false;
        return OpenGame(Host.RomPath);
    }

    /// <summary>The patches remembered for the running game, with whether each is the one applied and still on disk.</summary>
    public List<(PatchedGame Game, bool Current, bool Exists)> RememberedPatches()
    {
        if (!CanPatch) return [];
        var s = Session.Settings;
        return s.PatchesOf(Host.RomPath!).Select(g => (g, Host.PatchPath != null && s.FindPatched(Host.RomPath!, Host.PatchPath) == g, File.Exists(g.Patch))).ToList();
    }

    /// <summary>Asks before a restart that would lose more than a minute of play.</summary>
    async Task<bool> ConfirmRestart(string what)
    {
        if (!Host.IsLoaded || Interlocked.Read(ref Host.FramesRun) < 60 * 60) return true;
        return await Ui.Ask("BeamRacer", what + " restarts the game. Unsaved progress is lost (battery saves are kept).\n\nContinue?").ConfigureAwait(true);
    }

    /// <summary>Files dropped on the window: a game opens, a patch applies to the running game (or asks for the game), both together
    /// open the patched game.</summary>
    public async Task OpenDropped(IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        string? patch = files.FirstOrDefault(f => NesCore.RomPatcher.IsPatchName(f) && File.Exists(f));
        string? rom = files.FirstOrDefault(f => !NesCore.RomPatcher.IsPatchName(f));
        if (rom != null && patch != null) OpenGame(rom, null, patch);
        else if (patch != null) await ApplyPatch(patch).ConfigureAwait(true);
        else if (rom != null) OpenGame(rom);
    }
}
