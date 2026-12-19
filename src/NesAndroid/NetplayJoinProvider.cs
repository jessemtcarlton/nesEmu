using Android.Content;
using NesCore;
using NesCore.NetplayContent;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>
/// The joiner's side of netplay's game search (protocol 8, NesCore/Netplay.Content.cs): the recent games and the library folders
/// as candidates (read through the document provider), the questions to the user (keep a patch, accept the host's game), and the
/// load. A kept patch is stored in the app's own files (netplay-patches), never next to the user's ROMs. Accepting the host's game
/// is compiled in only with the NetplayRomReceive build property (NETPLAY_ROM_RECEIVE; off in a store build): without it this side
/// never says it can receive one, and a player without the game is told which game they need.
/// </summary>
sealed class NetplayJoinProvider : INetplayGameProvider
{
    readonly Activity _a;
    readonly EmulatorHost _h;

    public NetplayJoinProvider(Activity activity, EmulatorHost host) { _a = activity; _h = host; }

    /// <summary>No DATs on Android: names come from the host's announcement.</summary>
    public NoIntroDat? Dat => null;

#if NETPLAY_ROM_RECEIVE
    public bool CanReceiveRom => true;
#else
    public bool CanReceiveRom => false;
#endif

    public (byte[] Image, ConsoleSystem System)? Loaded
    {
        get { lock (_h.EmuLock) return _h.IsLoaded && _h.GameImage is { } img ? (img, _h.RunningSystem) : null; }
    }

    public IEnumerable<NetplayCandidate> Candidates(NetplayGameOffer offer, CancellationToken ct)
    {
        var resolver = _a.ContentResolver!;
        NetplayCandidate Make(string uri, string name, int tier, uint? crc) => new()
        {
            Name = name, Key = uri, Tier = tier, Size = -1, ContentCrc = crc,
            Open = () => resolver.OpenInputStream(Android.Net.Uri.Parse(uri)!) ?? throw new IOException("Cannot open " + name),
        };
        var list = new List<NetplayCandidate>();
        var (recent, folders) = LibraryStore.Load(_a);
        foreach (var e in recent) list.Add(Make(e.Uri, e.Name, 0, null));
        bool hint = offer.Prefix.Length <= 16; // the index's CRC without header also covers a trainer
        foreach (var (uri, name) in folders)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                var games = LibraryStore.ScanIndexed(_a, uri, name, ct)?.Games ?? LibraryStore.Scan(_a, uri, name, ct);
                foreach (var g in games) list.Add(Make(g.Uri, g.Name, 1, hint ? g.Rom?.Crc32NoHeader : null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { } // a folder whose access was revoked: skipped
        }
        return list;
    }

    Task<bool> Ask(string title, string text, string yes, string no)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _a.RunOnUiThread(() =>
        {
            if (_a.IsFinishing || _a.IsDestroyed) { tcs.TrySetResult(false); return; }
            new AlertDialog.Builder(_a)!.SetTitle(title)!.SetMessage(text)!.SetCancelable(false)!
                .SetPositiveButton(yes, (_, _) => tcs.TrySetResult(true))!
                .SetNegativeButton(no, (_, _) => tcs.TrySetResult(false))!
                .Show();
        });
        return tcs.Task;
    }

#if NETPLAY_ROM_RECEIVE
    public Task<bool> AcceptRomAsync(NetplayGameOffer offer, CancellationToken ct) =>
        Ask("Receive the game?",
            "The host offers you its copy of the game:\n\n" +
            $"{offer.Describe()}\nFile: {offer.FileName}\nSystem: {ConsoleSystems.Name(offer.System)}\nSize: {NetplaySession.SizeText(offer.ImageSize)} ({offer.ImageSize:N0} bytes)\n" +
            $"SHA-256: {Convert.ToHexStringLower(offer.ImageSha256)}\n\n" +
            "It is kept in memory for this session only: nothing of it is saved (no battery save either), and it is closed when the session ends. " +
            "Only accept games you may play, for example homebrew the host made.",
            "Accept", "Decline").WaitAsync(ct);
#else
    public Task<bool> AcceptRomAsync(NetplayGameOffer offer, CancellationToken ct) => Task.FromResult(false);
#endif

    public Task<bool> KeepPatchAsync(NetplayGameOffer offer, CancellationToken ct)
    {
        var p = offer.Patch!;
        return Ask("Keep the patch?",
            $"The host plays {offer.Describe()} with the patch \"{p.Name}\" ({p.Format}, {NetplaySession.SizeText(p.Size)}). It was applied to your copy and checked against the host's.\n\n" +
            "Keep: saved in the app's own storage (not next to your ROMs); the patched game gets its own library entry and saves.\n" +
            "This session only: nothing is saved, and the game is closed when the session ends.",
            "Keep", "This session only").WaitAsync(ct);
    }

    public IConsoleCore Load(NetplayGameLoad load)
    {
        string? keptName = null, keptUri = null;
        if (load.Patch != null && load.KeepPatch && load.Base != null)
        {
            string path = SavePatch(_a, load);
            keptName = Path.GetFileName(path);
            keptUri = Android.Net.Uri.FromFile(new Java.IO.File(path))!.ToString();
        }
        var m = load.Base;
        var core = _h.LoadNetplayGame(load, m?.Candidate.Name, m?.Candidate.Key, keptName, keptUri);
        if (m != null && keptUri != null)
            PatchStore.Touch(_a, m.Candidate.Key, keptUri, m.Candidate.Name, keptName!, NesCore.Library.RomIndex.KeyForRom(m.Raw));
        return core;
    }

    /// <summary>Stores a kept patch in the app's files (netplay-patches): an identical file of the same name is reused, a different one
    /// gets " (2)" etc. The name is the host's, made safe (NetplayGameOffer.SafeFileName); the path is checked to stay in that folder.</summary>
    static string SavePatch(Context c, NetplayGameLoad load)
    {
        string dir = Path.GetFullPath(Path.Combine(c.FilesDir!.AbsolutePath, "netplay-patches"));
        Directory.CreateDirectory(dir);
        string name = load.PatchFileName, stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
        for (int i = 1; i < 1000; i++)
        {
            string p = Path.GetFullPath(Path.Combine(dir, i == 1 ? name : $"{stem} ({i}){ext}"));
            if (!p.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new InvalidDataException("Bad patch file name");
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
