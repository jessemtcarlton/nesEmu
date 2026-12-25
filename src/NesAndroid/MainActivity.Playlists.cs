using System.Text;
using Android.Content;
using Android.Provider;
using MusicCore;
using NesCore.Music;

namespace NesAndroid;

// Playlists (.m3u) on Android. A playlist opened from the library, or picked as a file, names files in its own library folder: those
// documents are its files (MusicLists.cs); a name that is not found is shown as missing and skipped. The music player's list editing
// asks here for the file part: add the playing track to a playlist file (a new one, or an existing one in a library folder), and save
// the list as a playlist file in its folder. The shared list code (MusicPlaylist, MusicPlayer) does the work; this file moves documents.
// The file work runs on a worker thread, the list is copied on the UI thread first.
public partial class MainActivity
{
    const int RequestSaveList = 210, RequestNewList = 211, RequestAddList = 212;
    Android.Net.Uri? _gameDoc; // the document of the music that is playing: its library folder is where a track is added from
    string? _listTitle; // the "# @TITLE" of the playlist that is playing (kept when it is saved again)
    MusicEntry? _pendingTrack; // the track a picked playlist file gets (set until the picker returns)

    /// <summary>The library's folder trees (the documents a playlist's files are read from).</summary>
    IEnumerable<string> LibraryTrees() => LibraryStore.LoadAll(this).folders.Select(f => f.uri).ToList();

    /// <summary>Opens a playlist: its files are the documents of the library folder it is in. The list is read on a worker; the music starts on
    /// the UI thread, with its first playable entry started off the emulation lock.</summary>
    void OpenPlaylist(Android.Net.Uri uri)
    {
        var resolver = ContentResolver!;
        var trees = LibraryTrees().ToList();
        var t = new Thread(() =>
        {
            string? problem = null;
            try
            {
                var folder = MusicLists.FolderOf(this, uri, trees, out var refusal) ?? throw new InvalidDataException(refusal!);
                string listName = MusicLists.NameOf(this, uri) ?? "playlist.m3u";
                byte[] bytes = MusicLists.Read(resolver, uri.ToString()!, MusicLimits.MaxPlaylistBytes);
                if (!NesCore.Systems.RomFiles.IsMusicPlaylist(bytes, listName))
                    throw new InvalidDataException("A playlist of disc images (a disk set) opens on the desktop app only. Open its discs from the library.");
                var entries = MusicPlaylist.Parse(MusicPlaylist.Decode(bytes), null);
                if (entries.Count > 100) RunOnUiThread(() => { if (!_destroyed) Toast.MakeText(this, "Finding the files of the playlist…", ToastLength.Short)!.Show(); });
                var listing = new MusicLists.FolderListing(resolver, folder);
                var files = new Dictionary<string, (string Uri, string Name)>(StringComparer.Ordinal); // written here, read by the player after this
                MusicPlaylist.Bind(entries, n =>
                {
                    if (listing.Find(n) is not { } hit) return null;
                    files[hit.Path] = (hit.Uri, n);
                    return hit.Path;
                });
                if (!entries.Any(e => e.Error == null)) throw new InvalidDataException(entries.Select(e => e.Error).FirstOrDefault() ?? "The playlist lists no music.");
                var list = new MusicPlayer(p =>
                {
                    // a file that cannot be read now (deleted, moved, its access ended) refuses its entry: the list goes on
                    if (!files.TryGetValue(p, out var f)) throw new InvalidDataException($"{Path.GetFileName(p)} was not found.");
                    try { return MusicEngines.Open(MusicLists.Read(resolver, f.Uri, MusicLimits.MaxFileBytes), f.Name, libraries: false); }
                    catch (Java.Lang.Exception ex) { throw new IOException($"{f.Name} cannot be read ({ex.Message}).", ex); }
                })
                { ListPath = folder.Root + listName };
                list.Entries.AddRange(entries);
                RunOnUiThread(() => { if (!_destroyed) StartPlaylist(uri, listName, bytes, list); });
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or Java.Lang.Exception)
            {
                problem = ex.Message;
            }
            if (problem != null) RunOnUiThread(() => { if (!_destroyed) ShowMessage("Cannot open the playlist", problem + (_host.IsLoaded ? "\n\nThe current game keeps running." : "")); });
        }) { IsBackground = true, Name = "Playlist open" };
        t.Start();
    }

    /// <summary>On the UI thread: the list becomes the music player's (the core switch and the first start are the host's).</summary>
    void StartPlaylist(Android.Net.Uri uri, string name, byte[] text, MusicPlayer list)
    {
        try { lock (_host.EmuLock) list.Repeat = _host.Music.Player.Repeat; _host.OpenMusicList(text, name, list); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or Java.Lang.Exception)
        {
            ShowMessage("Cannot open the playlist", ex.Message + (_host.IsLoaded ? "\n\nThe current game keeps running." : ""));
            return;
        }
        _gameDoc = null; // the list's own files are its folder's (their paths)
        _listTitle = MusicPlaylist.TitleOf(MusicPlaylist.Decode(text)); // a list saved again keeps its title
        Store.Edit()!.PutString(PrefUri, uri.ToString())!.Remove(PrefPatch)!.Apply();
        LibraryStore.Touch(this, uri.ToString()!, name, null, NesCore.Systems.ConsoleSystem.Music);
        RefreshGameTitle();
        UpdateNsfView();
    }

    /// <summary>The music player's "Save list": the list is written as a playlist file the user picks, in the folder its files are in.</summary>
    void SaveMusicList()
    {
        string? listPath;
        lock (_host.EmuLock) listPath = _host.Music.Player.ListPath;
        if (listPath == null) { Toast.MakeText(this, "Only a playlist from a library folder is saved as a playlist.", ToastLength.Long)!.Show(); return; }
        var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("audio/x-mpegurl");
        intent.PutExtra(Intent.ExtraTitle, Path.GetFileName(listPath));
        try { StartActivityForResult(intent, RequestSaveList); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    /// <summary>The music player's "Add to playlist": the playing track (or a track of its file the user picks) goes to a playlist file the user
    /// picks: a new one, or one already in a library folder (written in place).</summary>
    void AddTrackToPlaylist()
    {
        var trees = LibraryTrees().ToList();
        var tracks = new List<MusicEntry>();
        var titles = new List<string>();
        MusicEntry? track = null;
        string? refusal = null; // decided under the emulation lock, toasted after it (no UI call under the lock)
        lock (_host.EmuLock)
        {
            var p = _host.Music.Player;
            var cur = p.Current;
            // the folder the track goes to: the list's own (its entry's path is the folder and the entry's name), or (a music file opened from
            // the library) the folder of its document
            string rel = cur?.Name.Replace('\\', '/') ?? ""; // a name written with a backslash is the file's path with "/"
            string? root = cur != null && cur.Path.StartsWith("/library/", StringComparison.Ordinal) && cur.Path.EndsWith(rel, StringComparison.Ordinal)
                ? cur.Path[..(cur.Path.Length - rel.Length)] : null;
            if (cur == null) refusal = "Nothing is playing.";
            else
            {
                if (root == null && _gameDoc != null) root = MusicLists.FolderOf(this, _gameDoc, trees, out _)?.Root;
                if (root == null) refusal = MusicFolders.NotInLibrary;
                else
                {
                    foreach (var t in p.CurrentFileTracks()) { tracks.Add(new MusicEntry { Path = root + rel, Name = cur.Name, Format = t.Format, Track = t.Track }); titles.Add(p.TitleOf(t)); }
                    if (tracks.Count == 0) refusal = "Nothing is playing.";
                    else track = tracks.FirstOrDefault(x => x.Track == (p.Current?.Track ?? -1)) ?? tracks[0];
                }
            }
        }
        if (refusal != null || track == null) { Toast.MakeText(this, refusal ?? "Nothing is playing.", ToastLength.Long)!.Show(); return; }
        if (tracks.Count > 1)
        {
            new AlertDialog.Builder(this)!.SetTitle("Add which track?")!
                .SetItems(titles.ToArray(), (_, a) => AskPlaylistKind(tracks[a.Which]))!
                .SetNegativeButton("Cancel", (_, _) => { })!.Show();
            return;
        }
        AskPlaylistKind(track);
    }

    /// <summary>Asks whether the track goes to a new playlist file or to one that exists, then the picker for it.</summary>
    void AskPlaylistKind(MusicEntry track)
    {
        new AlertDialog.Builder(this)!.SetTitle("Add to which playlist?")!
            .SetPositiveButton("New playlist…", (_, _) => PickPlaylistFile(track, existing: false))!
            .SetNeutralButton("Existing playlist…", (_, _) => PickPlaylistFile(track, existing: true))!
            .SetNegativeButton("Cancel", (_, _) => { })!.Show();
    }

    /// <summary>The picker of the playlist file a track is added to. The picked file is checked when it comes back (its folder).</summary>
    void PickPlaylistFile(MusicEntry track, bool existing)
    {
        _pendingTrack = track;
        var intent = existing ? new Intent(Intent.ActionOpenDocument) : new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        if (existing)
        {
            intent.SetType("*/*");
            intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        }
        else
        {
            intent.SetType("audio/x-mpegurl");
            intent.PutExtra(Intent.ExtraTitle, "Playlist.m3u");
        }
        try { StartActivityForResult(intent, existing ? RequestAddList : RequestNewList); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    /// <summary>The picked playlist file of "Save list" or "Add to playlist": the work runs on a worker, the message is toasted.</summary>
    bool HandleMusicListResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode is not (RequestSaveList or RequestNewList or RequestAddList)) return false;
        var doc = resultCode == Result.Ok ? data?.Data : null;
        var track = _pendingTrack;
        _pendingTrack = null;
        if (doc == null) return true;
        var trees = LibraryTrees().ToList();
        var resolver = ContentResolver!;
        // a document the app created (the save, a new list) is removed again when its write is refused; a picked one is never removed
        bool created = requestCode is RequestSaveList or RequestNewList;
        if (requestCode == RequestSaveList)
        {
            // a copy of the list, taken here, is written by the worker
            List<MusicEntry> copy; string listPath = "";
            lock (_host.EmuLock) { copy = _host.Music.Player.Entries.Select(e => e.Clone()).ToList(); listPath = _host.Music.Player.ListPath ?? ""; }
            string? title = _listTitle;
            FileWork(() => SaveListTo(this, resolver, doc, trees, listPath, copy, title), created ? doc : null);
        }
        else if (track != null)
        {
            bool existing = requestCode == RequestAddList;
            FileWork(() => AddTrackTo(this, resolver, doc, trees, track, existing), created ? doc : null);
        }
        else if (created) FileWork(() => throw new InvalidDataException("Nothing was added."), doc); // a new file with no track to add is removed
        return true;
    }

    /// <summary>Writes the list into the picked document: only in the folder its files are in (names are kept relative to it).</summary>
    static string SaveListTo(Context context, ContentResolver resolver, Android.Net.Uri doc, IEnumerable<string> trees, string listPath, List<MusicEntry> entries, string? title)
    {
        var folder = MusicLists.FolderOf(context, doc, trees, out var refusal) ?? throw new InvalidDataException(refusal!);
        if (!MusicFolders.SameFolder(listPath, folder.Root))
            throw new InvalidDataException("Save the list in the folder its files are in (the same folder as the music).");
        string name = MusicLists.NameOf(context, doc) ?? "Playlist.m3u";
        if (!name.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Name the playlist with .m3u at its end.");
        string newPath = folder.Root + name;
        MusicLists.Write(resolver, doc, new UTF8Encoding(false).GetBytes(MusicPlaylist.Text(newPath, entries, title)));
        return "Saved " + name;
    }

    /// <summary>Adds a track to the picked playlist file: a new file holds it alone; an existing one keeps its lines and title. The shared rule
    /// (MusicPlaylist.AppendText) refuses a file that is not a music playlist before anything is written.</summary>
    static string AddTrackTo(Context context, ContentResolver resolver, Android.Net.Uri doc, IEnumerable<string> trees, MusicEntry track, bool existing)
    {
        var folder = MusicLists.FolderOf(context, doc, trees, out var refusal) ?? throw new InvalidDataException(refusal!);
        string name = MusicLists.NameOf(context, doc) ?? "Playlist.m3u";
        string text = existing ? MusicPlaylist.Decode(MusicLists.Read(resolver, doc.ToString()!, MusicLimits.MaxPlaylistBytes)) : "";
        string next = MusicPlaylist.AppendText(text, folder.Root + name, track);
        MusicLists.Write(resolver, doc, new UTF8Encoding(false).GetBytes(next));
        return $"Added {Path.GetFileName(track.Path)} to {name}";
    }

    /// <summary>Runs file work on a worker and toasts its message (or its refusal) on the UI thread. A document the app created
    /// (<paramref name="created"/>) is removed when the work is refused, so a refused save leaves no empty file behind.</summary>
    void FileWork(Func<string> work, Android.Net.Uri? created)
    {
        var resolver = ContentResolver!;
        var t = new Thread(() =>
        {
            string msg;
            try { msg = work(); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or Java.Lang.Exception)
            {
                msg = ex.Message;
                if (created != null) { try { DocumentsContract.DeleteDocument(resolver, created); } catch (Java.Lang.Exception) { } }
            }
            RunOnUiThread(() => { if (!_destroyed) Toast.MakeText(this, msg, ToastLength.Long)!.Show(); });
        }) { IsBackground = true, Name = "Playlist file" };
        t.Start();
    }
}
