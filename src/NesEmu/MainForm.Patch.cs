using NesCore;

namespace NesEmu;

// IPS / UPS / BPS patches: File > Patch (apply to the running game, remembered patches of this ROM, remove), drag and drop of patch
// files, and the "patched game" identity (settings.PatchedGames: own library / recent entry, own saves - see EmulatorHost.RomName).
public sealed partial class MainForm
{
    /// <summary>The patch files (<see cref="NesCore.RomPatcher.Extensions"/>) for an open dialog.</summary>
    internal static readonly string PatchFilter = $"Patches (*{string.Join(";*", NesCore.RomPatcher.Extensions)})|*{string.Join(";*", NesCore.RomPatcher.Extensions)}|All files (*.*)|*.*";
    const string RomFilter = "Games (*.nes;*.unf;*.unif;*.fds;*.qd;*.gb;*.gbc;*.sfc;*.smc;*.swc;*.fig;*.st;*.bs;*.gba;*.agb;*.sms;*.mk3;*.gg;*.sg;*.sc;*.md;*.gen;*.smd;*.bin;*.32x;*.vb;*.vboy;*.min;*.pce;*.sgx;*.crt;*.prg;*.p00;*.t64;*.tap;*.d64;*.g64;*.nib;*.d71;*.d81;*.a0;*.b0;*.20;*.40;*.60;*.70;*.cue;*.ccd;*.iso;*.d88;*.d77;*.hdm;*.xdf;*.rom;*.mx1;*.mx2;*.z64;*.v64;*.n64;*.zip;*.7z)|*.nes;*.unf;*.unif;*.fds;*.qd;*.gb;*.gbc;*.sfc;*.smc;*.swc;*.fig;*.st;*.bs;*.gba;*.agb;*.sms;*.mk3;*.gg;*.sg;*.sc;*.md;*.gen;*.smd;*.bin;*.32x;*.vb;*.vboy;*.min;*.pce;*.sgx;*.crt;*.prg;*.p00;*.t64;*.tap;*.d64;*.g64;*.nib;*.d71;*.d81;*.a0;*.b0;*.20;*.40;*.60;*.70;*.cue;*.ccd;*.iso;*.d88;*.d77;*.hdm;*.xdf;*.rom;*.mx1;*.mx2;*.z64;*.v64;*.n64;*.zip;*.7z|All files (*.*)|*.*";

    readonly ToolStripMenuItem _patchMenu = new("&Patch");
    readonly ToolStripStatusLabel _patchLabel = new() { Visible = false, ForeColor = Theme.Green };
    string _gameName = "";

    /// <summary>Selftest: answers Yes/No questions (null = ask the user).</summary>
    internal Func<string, bool>? TestAnswer;

    bool Ask(string text, string title, bool warning = false)
    {
        if (TestAnswer != null) return TestAnswer(text);
        return MessageBox.Show(this, text, title, MessageBoxButtons.YesNo, warning ? MessageBoxIcon.Warning : MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    void Warn(string text, string title)
    {
        if (TestAnswer != null) { Console.WriteLine("selftest: warning shown: " + text.Split('\n')[0]); return; }
        MessageBox.Show(this, text, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    /// <summary>Recomputes the shown game name (window title, status bar) after a load or a rename in the library.</summary>
    internal void RefreshGameName()
    {
        _gameName = Host.RomPath == null ? Host.EphemeralName ?? "" : _settings.DisplayName(Host.RomPath, Host.PatchPath);
        _patchLabel.Visible = Host.PatchPath != null;
        _patchLabel.Text = Host.PatchPath == null ? "" : "Patch: " + Path.GetFileName(Host.PatchPath);
        _patchLabel.ToolTipText = Host.PatchPath ?? "";
        UpdateTitle();
    }

    void RebuildPatchMenu()
    {
        var m = _patchMenu.DropDownItems;
        m.Clear();
        bool loaded = Host.IsLoaded && Host.RomPath != null;
        m.Add(new ToolStripMenuItem(loaded ? "&Apply patch…" : "Open a game with a &patch…", null, (_, _) => ApplyPatchDialog())
            { ToolTipText = loaded ? "Play this game with an IPS, UPS or BPS patch; it keeps its own saves." : "Choose the game, then the patch." });
        m.Add(new ToolStripMenuItem("&Remove patch" + (Host.PatchPath != null ? " (" + Path.GetFileName(Host.PatchPath).Replace("&", "&&") + ")" : ""), null, (_, _) => RemovePatch())
            { Enabled = loaded && Host.PatchPath != null });
        if (loaded)
        {
            var known = _settings.PatchesOf(Host.RomPath!);
            if (known.Count > 0)
            {
                m.Add(new ToolStripSeparator());
                m.Add(new ToolStripMenuItem("Remembered patches of this ROM:") { Enabled = false });
                foreach (var g in known)
                {
                    var pg = g;
                    bool cur = Host.PatchPath != null && _settings.FindPatched(Host.RomPath!, Host.PatchPath) == pg;
                    bool ok = File.Exists(pg.Patch);
                    m.Add(new ToolStripMenuItem(pg.Name.Replace("&", "&&") + (ok ? "" : " (patch missing)"), null, (_, _) => { if (!cur) ApplyPatch(pg.Patch); })
                        { Checked = cur, Enabled = ok, ToolTipText = pg.Patch });
                }
            }
        }
        m.Add(new ToolStripSeparator());
        m.Add(new ToolStripMenuItem("Tip: drop a patch file on the window to apply it") { Enabled = false });
    }

    /// <summary>File > Patch > Apply patch...: patch file for the running game, or (no game) the ROM and then the patch.</summary>
    void ApplyPatchDialog()
    {
        if (!Host.IsLoaded || Host.RomPath == null) { OpenWithPatchDialog(null); return; }
        using var dlg = new OpenFileDialog { Filter = PatchFilter, Title = "Apply patch to " + _gameName };
        string? dir = Path.GetDirectoryName(Host.PatchPath ?? Host.RomPath);
        if (dir != null && Directory.Exists(dir)) dlg.InitialDirectory = dir;
        if (dlg.ShowDialog(this) == DialogResult.OK) ApplyPatch(dlg.FileName);
    }

    /// <summary>Two-step fallback when no game is loaded: ROM, then the patch (unless already given, e.g. a dropped patch).</summary>
    void OpenWithPatchDialog(string? patch)
    {
        using var rom = new OpenFileDialog { Filter = WithPluginExtensions(RomFilter), Title = patch == null ? "Open a game with a patch (step 1 of 2: the game)" : "Choose the game to apply \"" + Path.GetFileName(patch) + "\" to" };
        if (rom.ShowDialog(this) != DialogResult.OK) return;
        if (patch == null)
        {
            using var p = new OpenFileDialog { Filter = PatchFilter, Title = "Open a game with a patch (step 2 of 2: the patch)", InitialDirectory = Path.GetDirectoryName(rom.FileName) ?? "" };
            if (p.ShowDialog(this) != DialogResult.OK) return;
            patch = p.FileName;
        }
        OpenRom(rom.FileName, patch);
    }

    /// <summary>Asks before a restart that would lose more than a minute of play.</summary>
    bool ConfirmRestart(string what)
    {
        if (!Host.IsLoaded || Interlocked.Read(ref Host.FramesRun) < 60 * 60) return true;
        return Ask(what + " restarts the game. Unsaved progress is lost (battery saves are kept).\n\nContinue?", "BeamRacer", true);
    }

    /// <summary>Restarts the running ROM with <paramref name="patch"/> (a remembered patched game). If the patch does not fit,
    /// the current game keeps running. With no game loaded, asks for the ROM first.</summary>
    public bool ApplyPatch(string patch, bool confirm = true)
    {
        if (!Host.IsLoaded || Host.RomPath == null) { OpenWithPatchDialog(patch); return Host.PatchPath != null; }
        if (!File.Exists(patch)) { Warn("Patch file not found:\n" + patch, "BeamRacer"); return false; }
        if (confirm && !ConfirmRestart("Applying a patch")) return false;
        string rom = Host.RomPath;
        // a battery game: remember the current save, so the patched game can start from it (translations usually keep the save format)
        byte[]? oldSave = Host.GetBatteryBytes();
        if (oldSave != null && oldSave.All(b => b == 0)) oldSave = null;
        bool hadPatchedSave = File.Exists(EmulatorHost.SavePathFor(EmulatorHost.RomNameFor(rom, patch)));
        if (!OpenRom(rom, patch)) return false;
        if (oldSave != null && !hadPatchedSave && Host.HasBattery
            && Ask($"Copy the current save to the patched game \"{_gameName}\"?\n\nThe patched game keeps its own save file; translations usually " +
                   "work with the original's save, ROM hacks often do not. The unpatched game's save is not changed.", "BeamRacer - battery save"))
        {
            try { Host.ImportBattery(oldSave); _statusLabel.Text = "Copied the save to " + _gameName; }
            catch (Exception ex) { MessageBox.Show(this, "The save was not copied: " + ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        return true;
    }

    /// <summary>Restarts the running game without its patch (the unpatched ROM, its own saves).</summary>
    public bool RemovePatch(bool confirm = true)
    {
        if (Host.RomPath == null || Host.PatchPath == null) return false;
        if (confirm && !ConfirmRestart("Removing the patch")) return false;
        return OpenRom(Host.RomPath);
    }

    /// <summary>Dropped files: ROM = open it; patch = apply it to the running game (or ask for the ROM); ROM + patch = open patched.</summary>
    void OpenDropped(string[] files)
    {
        string? patch = files.FirstOrDefault(f => RomPatcher.IsPatchName(f) && File.Exists(f));
        string? rom = files.FirstOrDefault(f => !RomPatcher.IsPatchName(f));
        if (rom != null && patch != null) OpenRom(rom, patch);
        else if (patch != null) ApplyPatch(patch);
        else if (rom != null) OpenRom(rom);
    }
}
