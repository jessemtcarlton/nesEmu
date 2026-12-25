namespace NesEmu;

// Emulation > Game & Watch: the folder of the user's .mgw packages, which give mapped games the unit's artwork
// (EmulatorHost.GameAndWatch.cs; the game's own folder and the library folder are searched too).
public sealed partial class MainForm
{
    /// <summary>Emulation &gt; Game &amp; Watch: the artwork folder (choose, clear) and what the running game shows.</summary>
    ToolStripMenuItem BuildGwMenu()
    {
        Host.GwArtworkFolderSetting = _settings.GwArtworkFolder;
        Host.GwLibraryFolder = () => _settings.Library.EffectiveFolder;
        var menu = new ToolStripMenuItem("Game && &Watch");
        var folder = new ToolStripMenuItem("&Artwork folder…", null, (_, _) => ChooseGwArtworkFolder())
        {
            ToolTipText = "Where to look first for .mgw files, the unit's pictures for mapped games.",
        };
        var clear = new ToolStripMenuItem("&Clear the artwork folder", null, (_, _) => SetGwArtworkFolder(""))
        {
            ToolTipText = "Look for .mgw files only beside the game and in the library folder.",
        };
        var status = new ToolStripMenuItem("") { Enabled = false };
        menu.DropDownItems.AddRange([folder, clear, status]);
        menu.DropDownOpening += (_, _) =>
        {
            clear.Enabled = _settings.GwArtworkFolder.Length > 0;
            clear.Text = clear.Enabled ? "&Clear the artwork folder" : "&Clear the artwork folder - no folder set";
            status.Text = _settings.GwArtworkFolder.Length > 0 ? "Folder: " + _settings.GwArtworkFolder : "Folder: not set";
            // only the first letter lowered: the rest names the .mgw file as it is on disk
            string st = Host.GwArtworkStatus.TrimEnd('.');
            if (Host.GwActive && st.Length > 0) status.Text += " - " + char.ToLowerInvariant(st[0]) + st[1..];
        };
        return menu;
    }

    void ChooseGwArtworkFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Folder with Game & Watch .mgw files (read only)", UseDescriptionForTitle = true };
        if (Directory.Exists(_settings.GwArtworkFolder)) dlg.SelectedPath = _settings.GwArtworkFolder;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        SetGwArtworkFolder(dlg.SelectedPath);
    }

    void SetGwArtworkFolder(string path)
    {
        _settings.GwArtworkFolder = path;
        _settings.Save();
        Host.GwArtworkFolderSetting = path;
        _statusLabel.Text = path.Length > 0 ? "Game & Watch artwork from " + path + " (at the next start of a game)" : "Game & Watch artwork: the game's folder and the library only";
    }
}
