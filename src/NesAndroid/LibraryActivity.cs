using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using NesAndroid.Debug;

namespace NesAndroid;

/// <summary>
/// Game library: recently played ROMs plus ROMs found in user-added folders (ACTION_OPEN_DOCUMENT_TREE).
/// Tap = play (returns the uri to MainActivity), long-press = remove. Optional box art: image with the same base name next to the ROM.
/// </summary>
[Activity(Label = "Library", Theme = "@android:style/Theme.Material.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class LibraryActivity : Activity
{
    public const string ExtraPick = "pick", ExtraName = "name";
    const int RequestTree = 1;

    sealed class Row
    {
        public string? Header;                  // non-null: section header
        public string? FolderUri;               // header of a folder section (long-press removes it)
        public LibEntry? Entry;
        public bool IsRecent;
    }

    readonly List<Row> _rows = new();
    readonly Dictionary<string, string?> _artByUri = new();           // rom uri -> art uri, from scans
    readonly Dictionary<string, List<LibEntry>?> _scans = new();      // folder uri -> games (null = inaccessible)
    readonly Dictionary<string, Bitmap?> _thumbs = new();
    List<LibEntry> _recent = new();
    List<(string uri, string name)> _folders = new();
    ListView _list = null!;
    TextView _empty = null!;
    RowAdapter _adapter = null!;
    CancellationTokenSource? _cts;
    bool _destroyed;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        float d = Resources!.DisplayMetrics!.Density;
        int p8 = (int)(8 * d);
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetPadding(p8, p8, p8, p8);
        frame.AddView(root, new FrameLayout.LayoutParams(-1, -1));

        var title = UiUtil.Mono(this, 16);
        title.Text = "Library";
        root.AddView(title);

        var bar = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        bar.SetPadding(0, p8, 0, p8);
        var open = UiUtil.Btn(this, "Open file…");
        open.Click += (_, _) => { var i = new Intent(); i.PutExtra(ExtraPick, true); SetResult(Result.Ok, i); Finish(); };
        var add = UiUtil.Btn(this, "Add folder…");
        add.Click += (_, _) => AddFolder();
        var close = UiUtil.Btn(this, "Close");
        close.Click += (_, _) => Finish();
        bar.AddView(open, new LinearLayout.LayoutParams(-2, -2) { RightMargin = p8 });
        bar.AddView(add, new LinearLayout.LayoutParams(-2, -2) { RightMargin = p8 });
        bar.AddView(close);
        root.AddView(bar);

        _empty = UiUtil.Mono(this, 13);
        _empty.SetTextColor(UiUtil.Dim);
        _empty.Text = "No games yet.\nUse \"Open file…\" or \"Add folder…\" to find your ROMs.";
        _empty.SetPadding(0, p8 * 2, 0, 0);
        root.AddView(_empty);

        _adapter = new RowAdapter(this);
        _list = new ListView(this) { Adapter = _adapter };
        _list.Divider = null;
        _list.ItemClick += (_, e) => OnTap(_rows[e.Position]);
        _list.ItemLongClick += (_, e) => OnLong(_rows[e.Position]);
        root.AddView(_list, new LinearLayout.LayoutParams(-1, 0, 1f));
        SetContentView(frame);
    }

    protected override void OnResume()
    {
        base.OnResume();
        Reload();
    }

    protected override void OnPause()
    {
        _cts?.Cancel();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        _destroyed = true;
        _cts?.Cancel();
        base.OnDestroy();
    }

    void Reload()
    {
        (_recent, _folders) = LibraryStore.Load(this);
        Rebuild();
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var folders = _folders.ToList();
        foreach (var (uri, name) in folders)
        {
            string u = uri, n = name;
            Task.Run(() =>
            {
                List<LibEntry>? games;
                try { games = LibraryStore.Scan(this, u, n, cts.Token); }
                catch { games = null; }   // permission revoked / folder deleted
                if (cts.IsCancellationRequested) return;
                RunOnUiThread(() =>
                {
                    if (_destroyed || cts.IsCancellationRequested) return;
                    _scans[u] = games;
                    if (games != null) foreach (var g in games) _artByUri[g.Uri] = g.Art;
                    Rebuild();
                });
            });
        }
    }

    void Rebuild()
    {
        _rows.Clear();
        if (_recent.Count > 0)
        {
            _rows.Add(new Row { Header = "Recently played" });
            foreach (var r in _recent) { if (_artByUri.TryGetValue(r.Uri, out var a)) r.Art = a; _rows.Add(new Row { Entry = r, IsRecent = true }); }
        }
        foreach (var (uri, name) in _folders)
        {
            if (_scans.TryGetValue(uri, out var games))
            {
                if (games == null) _rows.Add(new Row { Header = name + " - not accessible (long-press to remove)", FolderUri = uri });
                else
                {
                    _rows.Add(new Row { Header = name + " (" + games.Count + ")", FolderUri = uri });
                    foreach (var g in games) _rows.Add(new Row { Entry = g });
                }
            }
            else _rows.Add(new Row { Header = name + " - scanning…", FolderUri = uri });
        }
        _empty.Visibility = _rows.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
        _adapter.NotifyDataSetChanged();
    }

    // ------------------------------------------------------------ actions
    void OnTap(Row r)
    {
        if (r.Entry == null) return;
        var e = r.Entry;
        if (!LibraryStore.CanRead(this, e.Uri))
        {
            new AlertDialog.Builder(this)!.SetTitle("File not accessible")!
                .SetMessage("\"" + e.Name + "\" can no longer be opened (moved, deleted or access revoked). Remove it from the list?")!
                .SetPositiveButton("Remove", (_, _) => { LibraryStore.RemoveRecent(this, e.Uri); Reload(); })!
                .SetNegativeButton("Keep", (_, _) => { })!.Show();
            return;
        }
        var i = new Intent();
        i.SetData(Android.Net.Uri.Parse(e.Uri));
        i.PutExtra(ExtraName, e.Name);
        SetResult(Result.Ok, i);
        Finish();
    }

    void OnLong(Row r)
    {
        if (r.FolderUri != null)
        {
            string u = r.FolderUri;
            new AlertDialog.Builder(this)!.SetTitle("Remove folder")!.SetMessage("Stop scanning this folder? Your files are not touched.")!
                .SetPositiveButton("Remove", (_, _) => { LibraryStore.RemoveFolder(this, u); _scans.Remove(u); Reload(); })!
                .SetNegativeButton("Cancel", (_, _) => { })!.Show();
        }
        else if (r.IsRecent && r.Entry != null)
        {
            var e = r.Entry;
            new AlertDialog.Builder(this)!.SetTitle("Remove from recent")!.SetMessage("Remove \"" + e.Name + "\" from the recently played list?")!
                .SetPositiveButton("Remove", (_, _) => { LibraryStore.RemoveRecent(this, e.Uri); Reload(); })!
                .SetNegativeButton("Cancel", (_, _) => { })!.Show();
        }
    }

    void AddFolder()
    {
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission | ActivityFlags.GrantPrefixUriPermission);
        try { StartActivityForResult(intent, RequestTree); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open folder picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != RequestTree || resultCode != Result.Ok || data?.Data == null) return;
        var uri = data.Data;
        try { ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission); }
        catch (Exception ex) { Toast.MakeText(this, "Could not keep access to the folder: " + ex.Message, ToastLength.Long)!.Show(); return; }
        string name = uri.LastPathSegment ?? "Folder";
        int c = name.LastIndexOfAny(new[] { ':', '/' });
        if (c >= 0 && c < name.Length - 1) name = name.Substring(c + 1);
        LibraryStore.AddFolder(this, uri.ToString()!, name);
        // OnResume follows and reloads
    }

    // ------------------------------------------------------------ thumbnails
    void LoadThumb(ImageView iv, string artUri)
    {
        if (_thumbs.TryGetValue(artUri, out var cached)) { if (cached != null) iv.SetImageBitmap(cached); return; }
        iv.SetTag(Resource_TagKey, artUri);
        Task.Run(() =>
        {
            Bitmap? bmp = null;
            try
            {
                var uri = Android.Net.Uri.Parse(artUri)!;
                var o = new BitmapFactory.Options { InJustDecodeBounds = true };
                using (var s = ContentResolver!.OpenInputStream(uri)) BitmapFactory.DecodeStream(s, null, o);
                int sample = 1;
                while (o.OutWidth / (sample * 2) >= 128 && o.OutHeight / (sample * 2) >= 128) sample *= 2;
                var o2 = new BitmapFactory.Options { InSampleSize = sample };
                using (var s = ContentResolver!.OpenInputStream(uri)) bmp = BitmapFactory.DecodeStream(s, null, o2);
            }
            catch { }
            RunOnUiThread(() =>
            {
                if (_destroyed) return;
                _thumbs[artUri] = bmp;
                if (bmp != null && (iv.GetTag(Resource_TagKey)?.ToString() == artUri)) iv.SetImageBitmap(bmp);
            });
        });
    }

    const int Resource_TagKey = unchecked((int)0x7f0b0001);

    sealed class RowAdapter : BaseAdapter
    {
        readonly LibraryActivity _a;
        public RowAdapter(LibraryActivity a) { _a = a; }
        public override int Count => _a._rows.Count;
        public override Java.Lang.Object? GetItem(int position) => null;
        public override long GetItemId(int position) => position;
        public override bool IsEnabled(int position) => _a._rows[position].Entry != null || _a._rows[position].FolderUri != null;

        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            var a = _a;
            var r = a._rows[position];
            float d = a.Resources!.DisplayMetrics!.Density;
            int p8 = (int)(8 * d);
            if (r.Header != null)
            {
                var h = UiUtil.Mono(a, 12);
                h.Text = r.Header;
                h.SetTextColor(UiUtil.Accent);
                h.SetPadding(p8, p8 * 2, p8, p8 / 2);
                return h;
            }
            var e = r.Entry!;
            var row = new LinearLayout(a) { Orientation = Android.Widget.Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetBackgroundColor(UiUtil.Panel);
            row.SetPadding(p8, p8 / 2, p8, p8 / 2);
            var iv = new ImageView(a);
            iv.SetScaleType(ImageView.ScaleType.CenterCrop);
            iv.SetBackgroundColor(Color.Rgb(0x18, 0x1B, 0x24));
            row.AddView(iv, new LinearLayout.LayoutParams((int)(52 * d), (int)(52 * d)) { RightMargin = p8 });
            if (e.Art != null) a.LoadThumb(iv, e.Art);
            var col = new LinearLayout(a) { Orientation = Android.Widget.Orientation.Vertical };
            var name = UiUtil.Mono(a, 14);
            name.Text = System.IO.Path.GetFileNameWithoutExtension(e.Name);
            name.SetSingleLine(true);
            name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            col.AddView(name);
            var sub = UiUtil.Mono(a, 11);
            sub.SetTextColor(UiUtil.Dim);
            sub.Text = e.LastPlayed > 0
                ? "Played " + DateTimeOffset.FromUnixTimeMilliseconds(e.LastPlayed).LocalDateTime.ToString("yyyy-MM-dd HH:mm")
                : (e.Folder ?? "");
            col.AddView(sub);
            row.AddView(col, new LinearLayout.LayoutParams(0, -2, 1f));
            // spacing between rows
            var wrap = new FrameLayout(a);
            wrap.SetPadding(0, 0, 0, (int)(3 * d));
            wrap.AddView(row);
            wrap.LayoutParameters = new AbsListView.LayoutParams(-1, -2);
            return wrap;
        }
    }
}
