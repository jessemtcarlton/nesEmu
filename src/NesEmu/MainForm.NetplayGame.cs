using NesCore;
using NesCore.Library;
using NesCore.NetplayContent;
using NesCore.Systems;

namespace NesEmu;

// Netplay's game (protocol 8): the joiner finds the host's game in the library and recent files by content, receives the host's
// patch (kept in the data folder or used for the session only) or, when the host offers it and the user accepts, the game itself
// (kept in memory only). The host can offer its game only after confirming, per session, that it may share the file.
public sealed partial class MainForm
{
    NoIntroDat? _dat;
    string? _datFolder;

    /// <summary>No-Intro DATs from Netplay > Game names (null = not configured).</summary>
    NoIntroDat? Dat
    {
        get
        {
            string f = _settings.NetplayDatFolder;
            if (!string.Equals(f, _datFolder, StringComparison.Ordinal)) { _datFolder = f; _dat = NoIntroDat.Open(f); }
            return _dat;
        }
    }

    ToolStripItem[] BuildNetplayGameItems()
    {
        var send = new ToolStripMenuItem("Allow sending &games to players (host)") { CheckOnClick = true, Checked = _settings.NetplayRomSending,
            ToolTipText = "Offer, per session, to send the game to players who don't have it. You confirm each time that you may share the file (e.g. homebrew or your own work)." };
        send.Click += (_, _) => { _settings.NetplayRomSending = send.Checked; _settings.Save(); };
        var dat = new ToolStripMenuItem("Game &names from No-Intro DATs...", null, (_, _) => ChooseDatFolder())
            { ToolTipText = "A folder of No-Intro .dat files: netplay names games by them (title, region, revision). Read only." };
        return new ToolStripItem[] { send, dat };
    }

    void ChooseDatFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Folder with No-Intro DAT files (cancel and leave empty to use file names)", UseDescriptionForTitle = true };
        if (Directory.Exists(_settings.NetplayDatFolder)) dlg.SelectedPath = _settings.NetplayDatFolder;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _settings.NetplayDatFolder = dlg.SelectedPath;
        _settings.Save();
        _statusLabel.Text = "Netplay game names from the DATs in " + dlg.SelectedPath;
    }

    /// <summary>After a netplay session loaded or closed a game: the title, the console's menus and the window size.</summary>
    void AfterNetplayGameChanged()
    {
        RefreshGameName();
        UpdateSystemUi();
        UpdateNsfView();
        UpdatePauseText();
        UpdateTitle();
        _display.Invalidate();
    }

    /// <summary>The joiner's side of the game search: recent files and the library folder, questions to the user, the load.</summary>
    sealed class JoinProvider : INetplayGameProvider
    {
        readonly MainForm _f;
        readonly Func<IWin32Window> _owner;
        public JoinProvider(MainForm f, Func<IWin32Window> owner) { _f = f; _owner = owner; Dat = f.Dat; }

        public NoIntroDat? Dat { get; }
        public bool CanReceiveRom => true;

        public (byte[] Image, ConsoleSystem System)? Loaded
        {
            get { lock (_f.Host.EmuLock) return _f.Host.IsLoaded && _f.Host.GameImage is { } img ? (img, _f.Host.RunningSystem) : null; }
        }

        public IEnumerable<NetplayCandidate> Candidates(NetplayGameOffer offer, CancellationToken ct)
        {
            static NetplayCandidate? Make(string path, int tier, long size = -1, uint? crc = null)
            {
                try
                {
                    if (!File.Exists(path)) return null;
                    return new NetplayCandidate { Name = Path.GetFileName(path), Key = Path.GetFullPath(path), Tier = tier, Size = size >= 0 ? size : new FileInfo(path).Length, ContentCrc = crc, Open = () => File.OpenRead(path),
                        OpenDisc = RomFiles.IsCdName(path) ? () => NesCore.Media.CdImage.Open(path) : null };
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
            }
            var list = new List<NetplayCandidate>();
            foreach (var item in _f._settings.RecentFiles.ToList())
                if (Make(PatchedGame.DecodeRecent(item).rom, 0) is { } c) list.Add(c);
            foreach (var g in _f._settings.PatchedGames.ToList())
                if (Make(g.Rom, 0) is { } c) list.Add(c);
            if (_f._settings.Library.EffectiveFolder is { } folder && Directory.Exists(folder))
            {
                RomIndex idx;
                try { idx = RomIndex.Load(folder, readHeaders: false, ct); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return list; }
                // the index's CRC without header is a hint that rules files out unread (not for a game with a trainer: it covers that too)
                bool hint = offer.Prefix.Length <= 16;
                foreach (var e in idx.Entries)
                    if (e.FullPath is { } p && Make(p, 1, -1, hint ? e.Crc32NoHeader : null) is { } c) list.Add(c);
            }
            return list;
        }

        Task<bool> Ask(string text, string title)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _f.BeginInvokeSafe(() =>
            {
                if (_f.TestAnswer != null) { tcs.TrySetResult(_f.TestAnswer(text)); return; }
                var r = MessageBox.Show(_owner(), text, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                tcs.TrySetResult(r == DialogResult.Yes);
            });
            return tcs.Task;
        }

        public async Task<bool> AcceptRomAsync(NetplayGameOffer offer, CancellationToken ct)
        {
            string text = "The host offers you its copy of the game:\n\n" +
                $"Game:\t{offer.Describe()}\nFile:\t{offer.FileName}\nSystem:\t{ConsoleSystems.Name(offer.System)}\nSize:\t{NetplaySession.SizeText(offer.ImageSize)} ({offer.ImageSize:N0} bytes)\n" +
                $"SHA-256:\t{Convert.ToHexStringLower(offer.ImageSha256)}\n\n" +
                "Accept it? It is kept in memory for this session only: nothing of it is saved (no battery save either), and it is closed when the session ends.\n\n" +
                "Only accept games you may play, for example homebrew the host made.";
            return await Ask(text, "BeamRacer - netplay: receive the game?").WaitAsync(ct).ConfigureAwait(false);
        }

        public async Task<bool> KeepPatchAsync(NetplayGameOffer offer, CancellationToken ct)
        {
            var p = offer.Patch!;
            string text = $"The host plays {offer.Describe()} with the patch \"{p.Name}\" ({p.Format}, {NetplaySession.SizeText(p.Size)}). " +
                "It was applied to your copy of the game and checked against the host's.\n\n" +
                "Keep the patch?\n\nYes: it is saved in BeamRacer's data folder (not next to your ROMs) and the patched game gets its own library entry and saves.\n" +
                "No: use it for this session only (nothing is saved, the game is closed when the session ends).";
            return await Ask(text, "BeamRacer - netplay: keep the patch?").WaitAsync(ct).ConfigureAwait(false);
        }

        public IConsoleCore Load(NetplayGameLoad load)
        {
            string? kept = load.Patch != null && load.KeepPatch && load.Base != null ? SavePatch(load) : null;
            var core = _f.Host.LoadNetplayGame(load, kept);
            _f.BeginInvokeSafe(() =>
            {
                if (kept != null) { _f._settings.RememberPatched(load.Base!.Candidate.Key, kept, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); _f._settings.Save(); }
                _f.AfterNetplayGameChanged();
            });
            return core;
        }

        /// <summary>Stores a kept patch in the data folder's netplay-patches (an existing identical file is reused; a different one with
        /// the same name gets " (2)" etc.). The name is the host's, made safe; the path is checked to stay inside that folder.</summary>
        static string SavePatch(NetplayGameLoad load)
        {
            string dir = Path.GetFullPath(Settings.NetplayPatchDir);
            Directory.CreateDirectory(dir);
            string name = load.PatchFileName, stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
            for (int i = 1; i < 1000; i++)
            {
                string p = Path.GetFullPath(Path.Combine(dir, i == 1 ? name : $"{stem} ({i}){ext}"));
                if (!p.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Bad patch file name");
                if (File.Exists(p))
                {
                    if (File.ReadAllBytes(p).AsSpan().SequenceEqual(load.Patch)) return p;
                    continue;
                }
                NesCore.Sync.SaveSync.WriteAtomic(p, load.Patch!);
                return p;
            }
            throw new IOException("Too many patches named " + name);
        }
    }
}
