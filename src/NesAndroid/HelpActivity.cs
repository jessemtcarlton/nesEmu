using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Text;
using Android.Text.Method;
using Android.Text.Style;
using Android.Views;
using Android.Views.InputMethods;
using NesCore.Help;

namespace NesAndroid;

/// <summary>
/// The in-app help, offline: the user manual, the tool tutorials and the Lua manual of docs/site, embedded in the APK at build
/// time (src/Help.props) and read with NesCore.Help. The contents (each part's pages in its index's order), search across
/// every page (each result with its page, section and a snippet), links between pages and headings (Back goes back), web
/// addresses opened in the browser when chosen, tables, code and pictures. Laid out for touch and for a TV remote: every
/// link, result and button takes the D-pad focus. Other screens open it at their own page with their Help button
/// (<see cref="TitleRow(Activity, TextView, string)"/>), the targets in NesCore.Help.HelpTopics.
/// </summary>
[Activity(Label = "Help", Theme = "@style/BeamRacer",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class HelpActivity : Activity
{
    /// <summary>The intent extra with the page to open ("manual/controls.md#players"); none = the contents.</summary>
    public const string ExtraTarget = "help_target";
    const string ContentsTarget = "";

    static HelpLibrary? _library;
    static readonly Lock _libraryLock = new();

    /// <summary>The help embedded in the app, read on first use and kept.</summary>
    public static HelpLibrary Library
    {
        get { lock (_libraryLock) return _library ??= HelpLibrary.FromAssembly(typeof(HelpActivity).Assembly); }
    }

    /// <summary>Opens the help at a target (see <see cref="HelpTopics"/>); "" = the contents.</summary>
    public static void Open(Context c, string target) => c.StartActivity(new Intent(c, typeof(HelpActivity)).PutExtra(ExtraTarget, target));

    /// <summary>A screen's title with a Help button at its end that opens the help at <paramref name="target"/> (context help).</summary>
    public static LinearLayout TitleRow(Activity a, TextView title, string target) => TitleRow(a, title, () => target);

    /// <summary>A title row whose Help button opens a target chosen when it is pressed (the Settings screen: the page shown).</summary>
    public static LinearLayout TitleRow(Activity a, TextView title, Func<string> target)
    {
        var row = new LinearLayout(a) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.AddView(title, new LinearLayout.LayoutParams(0, -2, 1f));
        var help = UiUtil.Btn(a, "Help");
        help.ContentDescription = "Help for this screen";
        help.Click += (_, _) => Open(a, target());
        row.AddView(help, UiUtil.RowParams(a, last: true));
        return row;
    }

    readonly List<(string Target, int Scroll)> _history = [];
    readonly Dictionary<string, Bitmap?> _pictures = new(StringComparer.Ordinal);
    readonly Dictionary<string, View> _anchors = new(StringComparer.Ordinal);
    LinearLayout _page = null!;
    ScrollView _scroll = null!;
    EditText _search = null!;
    Button _back = null!;
    TextView _where = null!;
    HelpPage? _shown;

    protected override void AttachBaseContext(Context? @base) => base.AttachBaseContext(Tv.Wrap(@base)); // larger text on a TV

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        int p8 = Px(8);
        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetPadding(p8, p8, p8, p8);
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        frame.AddView(root, new FrameLayout.LayoutParams(-1, -1));

        var bar = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        _back = UiUtil.Btn(this, "\u2190 Back");
        _back.Click += (_, _) => GoBack();
        var contents = UiUtil.Btn(this, "Contents");
        contents.Click += (_, _) => Navigate(ContentsTarget);
        _search = UiUtil.StyleInput(this, new EditText(this) { Hint = "Search the help" });
        _search.SetSingleLine(true);
        _search.ImeOptions = ImeAction.Search;
        _search.EditorAction += (_, e) =>
        {
            if (e.ActionId is ImeAction.Search or ImeAction.Done || e.Event?.KeyCode == Keycode.Enter) { RunSearch(); e.Handled = true; }
            else e.Handled = false;
        };
        var go = UiUtil.Btn(this, "Search");
        go.Click += (_, _) => RunSearch();
        bar.AddView(_back, UiUtil.RowParams(this));
        bar.AddView(contents, UiUtil.RowParams(this));
        bar.AddView(_search, UiUtil.RowParams(this, 1f));
        bar.AddView(go, UiUtil.RowParams(this, last: true));
        root.AddView(bar);
        _where = UiUtil.Label(this, 12);
        _where.SetTextColor(UiUtil.Dim);
        _where.SetPadding(Px(4), Px(6), Px(4), 0);
        root.AddView(_where);

        _scroll = new ScrollView(this) { FillViewport = true };
        _page = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        _page.SetPadding(Px(6), Px(4), Px(6), Px(32));
        _page.SetClipToPadding(false); // a link's focus ring reaches into the padding (Outdent)
        _page.SetClipChildren(false); // and past a list's edges (a list item's text, ItemList)
        _scroll.AddView(_page, new FrameLayout.LayoutParams(-1, -2));
        root.AddView(_scroll, new LinearLayout.LayoutParams(-1, 0, 1f) { TopMargin = Px(4) });
        SetContentView(frame);
        Tv.Setup(this); // focus ring; on a TV landscape and overscan margins
        Navigate(Intent?.GetStringExtra(ExtraTarget) ?? ContentsTarget);
    }

    int Px(float dp) => UiUtil.Px(this, dp);

    /// <summary>Opens a target and adds it to the history.</summary>
    void Navigate(string target)
    {
        if (_history.Count > 0) _history[^1] = (_history[^1].Target, _scroll.ScrollY);
        if (_history.Count > 0 && _history[^1].Target == target) { Show(target, -1); return; }
        _history.Add((target, 0));
        Show(target, -1);
    }

    void GoBack()
    {
        if (_history.Count <= 1) { Finish(); return; }
        _history.RemoveAt(_history.Count - 1);
        Show(_history[^1].Target, _history[^1].Scroll);
    }

#pragma warning disable CS0672, CA1422 // OnBackPressed: obsolete from Android 13, still called without a back-invoked callback (minSdk 24)
    public override void OnBackPressed()
    {
        if (_history.Count > 1) GoBack();
        else base.OnBackPressed();
    }
#pragma warning restore CS0672, CA1422

    void RunSearch()
    {
        string q = _search.Text?.Trim() ?? "";
        if (q.Length == 0) return;
        (GetSystemService(InputMethodService) as InputMethodManager)?.HideSoftInputFromWindow(_search.WindowToken, 0);
        Navigate("search:" + q);
    }

    void Show(string target, int scroll)
    {
        _page.RemoveAllViews();
        _anchors.Clear();
        _back.Text = _history.Count > 1 ? "\u2190 Back" : "\u2190 Close";
        var lib = Library;
        View? focus = null;
        string anchor = "";
        if (target.Length == 0) // ContentsTarget
        {
            _shown = null;
            _where.Text = "Contents";
            focus = ShowContents(lib);
        }
        else if (target.StartsWith("search:", StringComparison.Ordinal))
        {
            string q = target["search:".Length..];
            _shown = lib.ResultsPage(q, lib.Search(q));
            _where.Text = "Search";
            focus = Blocks(_page, _shown.Blocks, 0);
        }
        else
        {
            var t = lib.Topic(target);
            if (t.Kind != HelpTargetKind.Page) t = lib.Topic(target.Split('#')[0]);
            if (t.Kind != HelpTargetKind.Page || lib.Page(t.Path) is not { } page) { Show(ContentsTarget, -1); return; }
            _shown = page;
            anchor = t.Anchor;
            _where.Text = PartTitle(lib, page.Path) + " > " + page.Title;
            focus = Blocks(_page, page.Blocks, 0);
        }
        _scroll.Post(() =>
        {
            if (scroll >= 0) _scroll.ScrollTo(0, scroll);
            else if (anchor.Length > 0 && _anchors.TryGetValue(anchor, out var v)) _scroll.ScrollTo(0, Math.Max(0, Top(v) - Px(8)));
            else _scroll.ScrollTo(0, 0);
            // with a remote the focus goes into the page, so the next press reaches a link of this page
            if (!_scroll.IsInTouchMode) (anchor.Length > 0 && _anchors.TryGetValue(anchor, out var a) ? NextFocusable(a) ?? focus : focus)?.RequestFocus();
        });
    }

    /// <summary>A view's top inside the page (it may sit in a list item).</summary>
    int Top(View v)
    {
        int y = 0;
        for (View? p = v; p != null && p != _page; p = p.Parent as View) y += p.Top;
        return y;
    }

    /// <summary>The first view after <paramref name="v"/> in the page that takes the focus (a link below a heading).</summary>
    View? NextFocusable(View v)
    {
        int top = Top(v);
        return _page.GetFocusables(FocusSearchDirection.Forward)?.FirstOrDefault(f => Top(f) >= top);
    }

    static string PartTitle(HelpLibrary lib, string path) =>
        lib.Contents.FirstOrDefault(c => path.StartsWith(c.Page[..(c.Page.IndexOf('/', StringComparison.Ordinal) + 1)], StringComparison.Ordinal))?.Title ?? "Help";

    /// <summary>The contents: each part's title and its pages as buttons. Returns the first button.</summary>
    View? ShowContents(HelpLibrary lib)
    {
        View? first = null;
        var title = UiUtil.TitleText(this, "BeamRacer help", 24);
        _page.AddView(title);
        var intro = UiUtil.Label(this, 14);
        intro.SetTextColor(UiUtil.Dim);
        intro.Text = "The user manual, the tool tutorials and the Lua manual, in the app and offline. Search finds every page that has your words.";
        intro.SetPadding(0, Px(4), 0, Px(8));
        _page.AddView(intro);
        foreach (var part in lib.Contents)
        {
            var header = UiUtil.Header(this, part.Title, 13);
            header.SetPadding(0, Px(16), 0, Px(6));
            _page.AddView(header);
            var partButton = PageButton(part.Title + " (overview)", part.Target);
            _page.AddView(partButton, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Px(4) });
            first ??= partButton;
            foreach (var page in part.Children)
                _page.AddView(PageButton(page.Title, page.Target), new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Px(4) });
        }
        return first;
    }

    Button PageButton(string text, string target)
    {
        var b = UiUtil.Btn(this, text);
        b.Gravity = GravityFlags.CenterVertical | GravityFlags.Start;
        b.Click += (_, _) => Navigate(target);
        return b;
    }

    // ---------------------------------------------------------------- the page's blocks as views
    /// <summary>Adds the blocks' views to <paramref name="into"/>; returns the first view that takes the focus.</summary>
    View? Blocks(LinearLayout into, IReadOnlyList<HelpBlock> blocks, int depth)
    {
        View? first = null;
        bool firstBlock = true;
        foreach (var b in blocks)
        {
            var v = Block(b, depth, firstBlock);
            firstBlock = false;
            if (v == null) continue;
            into.AddView(v.Value.View, v.Value.Params);
            first ??= v.Value.Focus;
        }
        return first;
    }

    (View View, LinearLayout.LayoutParams Params, View? Focus)? Block(HelpBlock b, int depth, bool first)
    {
        int gap = Px(depth > 0 ? 3 : 8);
        switch (b)
        {
            case HelpBlock.Heading h:
            {
                var t = Rich(h.Text, h.Level switch { 1 => 24, 2 => 20, 3 => 17, _ => 15 }, UiUtil.Title(this));
                t.SetPadding(t.PaddingLeft, first ? 0 : Px(h.Level <= 2 ? 18 : 12), t.PaddingRight, Px(4));
                if (h.Anchor.Length > 0) _anchors.TryAdd(h.Anchor, t);
                if (h.Level <= 2)
                {
                    var box = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
                    box.AddView(t, Outdent(t, new LinearLayout.LayoutParams(-1, -2)));
                    var line = new View(this);
                    line.SetBackgroundColor(UiUtil.Rim);
                    box.AddView(line, new LinearLayout.LayoutParams(-1, Math.Max(1, Px(1))) { BottomMargin = Px(6) });
                    if (h.Anchor.Length > 0) _anchors[h.Anchor] = box;
                    return (box, new LinearLayout.LayoutParams(-1, -2), t.Focusable ? t : null);
                }
                return (t, Outdent(t, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Px(2) }), t.Focusable ? t : null);
            }
            case HelpBlock.Paragraph p:
            {
                var t = Rich(p.Text, 15, UiUtil.Body(this));
                return (t, Outdent(t, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = gap }), t.Focusable ? t : null);
            }
            case HelpBlock.CodeBlock c:
            {
                var t = UiUtil.Mono(this, 13);
                t.Text = c.Text;
                t.SetTextIsSelectable(!Tv.Is(this)); // long-press copies on a phone; on a TV it would only take the focus
                t.SetPadding(Px(10), Px(8), Px(10), Px(8));
                var hs = new HorizontalScrollView(this);
                hs.Background = UiUtil.Card(this);
                hs.AddView(t);
                return (hs, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = gap + Px(2) }, null);
            }
            case HelpBlock.ItemList l:
            {
                var list = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
                list.SetClipChildren(false); // an item's focus ring reaches past the item's column (Outdent): its sides showed cut off
                View? focus = null;
                for (int k = 0; k < l.Items.Count; k++)
                {
                    var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
                    row.SetClipChildren(false);
                    var marker = UiUtil.Label(this, 15);
                    marker.Text = l.Ordered ? (l.Start + k).ToString(System.Globalization.CultureInfo.InvariantCulture) + "." : (depth % 3) switch { 0 => "\u2022", 1 => "\u25E6", _ => "\u25AA" };
                    marker.SetTextColor(l.Ordered ? UiUtil.Dim : UiUtil.Accent);
                    marker.Gravity = GravityFlags.End;
                    row.AddView(marker, new LinearLayout.LayoutParams(Px(22), -2) { RightMargin = Px(8) });
                    var body = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
                    focus ??= Blocks(body, l.Items[k], depth + 1);
                    row.AddView(body, new LinearLayout.LayoutParams(0, -2, 1f));
                    list.AddView(row, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Px(3) });
                }
                return (list, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = gap }, focus);
            }
            case HelpBlock.Table t:
                return Table(t, gap);
            case HelpBlock.Picture pic:
            {
                var bmp = _shown == null ? null : Picture(Library.Resolve(_shown.Path, pic.Source).Path);
                var box = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
                if (bmp != null)
                {
                    var img = new ImageView(this) { ContentDescription = pic.Alt };
                    img.SetAdjustViewBounds(true);
                    img.SetScaleType(ImageView.ScaleType.FitStart);
                    img.SetImageBitmap(bmp);
                    img.SetMaxWidth(bmp.Width);
                    box.AddView(img, new LinearLayout.LayoutParams(-1, -2));
                }
                var caption = UiUtil.Label(this, 13);
                caption.Text = bmp == null ? "[picture: " + pic.Alt + "]" : pic.Alt;
                caption.SetTextColor(UiUtil.Dim);
                caption.SetTypeface(caption.Typeface, TypefaceStyle.Italic);
                box.AddView(caption);
                return (box, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = gap + Px(4) }, null);
            }
            case HelpBlock.Rule:
            {
                var line = new View(this);
                line.SetBackgroundColor(UiUtil.Rim);
                return (line, new LinearLayout.LayoutParams(-1, Math.Max(1, Px(1))) { TopMargin = Px(8), BottomMargin = Px(12) }, null);
            }
        }
        return null;
    }

    /// <summary>A text with links has room inside its focus ring (<see cref="Rich"/>); its margins take that room back, so its
    /// letters line up with the text around it.</summary>
    LinearLayout.LayoutParams Outdent(TextView t, LinearLayout.LayoutParams lp)
    {
        if (t.Focusable) { lp.LeftMargin -= t.PaddingLeft; lp.RightMargin -= t.PaddingRight; }
        return lp;
    }

    (View View, LinearLayout.LayoutParams Params, View? Focus) Table(HelpBlock.Table t, int gap)
    {
        var table = new TableLayout(this);
        table.SetBackgroundColor(UiUtil.Rim); // shows through the 1 dp gaps between the cells: the grid
        table.SetPadding(Math.Max(1, Px(1)), Math.Max(1, Px(1)), 0, 0);
        View? focus = null;
        int maxCell = Px(Tv.Is(this) ? 360 : 260);
        void Row(IReadOnlyList<IReadOnlyList<HelpRun>> cells, bool head)
        {
            var row = new TableRow(this);
            foreach (var cell in cells)
            {
                var tv = Rich(cell, 13, head ? UiUtil.Semi(this) : UiUtil.Body(this));
                tv.SetBackgroundColor(head ? UiUtil.Panel : UiUtil.Surface);
                tv.SetPadding(Px(7), Px(5), Px(7), Px(5));
                tv.SetMaxWidth(maxCell);
                var lp = new TableRow.LayoutParams(-2, -1) { RightMargin = Math.Max(1, Px(1)), BottomMargin = Math.Max(1, Px(1)) };
                row.AddView(tv, lp);
                if (tv.Focusable) focus ??= tv;
            }
            table.AddView(row);
        }
        Row(t.Header, true);
        foreach (var r in t.Rows) Row(r, false);
        var hs = new HorizontalScrollView(this);
        hs.AddView(table);
        return (hs, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = gap + Px(4) }, focus);
    }

    /// <summary>Inline text as a TextView: bold (in the theme's Hot), italics, code (JetBrains Mono on the raised colour) and
    /// links (cyan, underlined; with links the view takes the focus and the D-pad moves between them).</summary>
    TextView Rich(IReadOnlyList<HelpRun> runs, float sp, Typeface face)
    {
        var t = UiUtil.Label(this, sp);
        t.Typeface = face;
        t.SetLineSpacing(0, 1.15f);
        var sb = new SpannableStringBuilder();
        var mono = UiUtil.MonoFace(this);
        int linkStart = -1;
        string? linkHref = null;
        void CloseLink()
        {
            if (linkHref != null && sb.Length() > linkStart)
            {
                string href = linkHref;
                sb.SetSpan(new LinkSpan(() => Follow(href)), linkStart, sb.Length(), SpanTypes.ExclusiveExclusive);
            }
            linkHref = null;
        }
        foreach (var r in runs)
        {
            if (r.Link != linkHref) { CloseLink(); if (r.Link != null) { linkHref = r.Link; linkStart = sb.Length(); } }
            int start = sb.Length();
            sb.Append(r.Text);
            int end = sb.Length();
            if (end == start) continue;
            if (r.Code)
            {
                sb.SetSpan(new FaceSpan(mono, 0.9f), start, end, SpanTypes.ExclusiveExclusive);
                sb.SetSpan(new BackgroundColorSpan(UiUtil.Panel), start, end, SpanTypes.ExclusiveExclusive);
            }
            if (r.Bold || r.Italic)
                sb.SetSpan(new StyleSpan(r.Bold && r.Italic ? TypefaceStyle.BoldItalic : r.Bold ? TypefaceStyle.Bold : TypefaceStyle.Italic), start, end, SpanTypes.ExclusiveExclusive);
            if (r.Bold && !r.Code && r.Link == null)
                sb.SetSpan(new ForegroundColorSpan(UiUtil.Col(NesCore.Branding.Theme.Hot)), start, end, SpanTypes.ExclusiveExclusive);
        }
        CloseLink();
        t.TextFormatted = sb;
        if (runs.Any(r => r.Link != null))
        {
            t.MovementMethod = LinkMovementMethod.Instance;
            t.SetLinkTextColor(UiUtil.Accent);
            t.SetHighlightColor(UiUtil.Col(NesCore.Branding.Theme.Selection));
            t.Focusable = true;
            // room inside the focus ring, which is drawn on the view's edge (the text's first letter stays clear of it)
            if (t.PaddingLeft == 0) t.SetPadding(Px(6), t.PaddingTop, Px(6), t.PaddingBottom);
        }
        return t;
    }

    /// <summary>A link on the page: another page or heading opens here, a web address in the browser (after the user chose it).</summary>
    void Follow(string href)
    {
        var lib = Library;
        var t = lib.Resolve(_shown?.Path ?? HelpLibrary.Home, href);
        switch (t.Kind)
        {
            case HelpTargetKind.Page when lib.Page(t.Path) != null:
                Navigate(t.PageAndAnchor);
                break;
            case HelpTargetKind.External:
                try { StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(t.Url))); }
                catch (ActivityNotFoundException) { Toast.MakeText(this, "No browser to open " + t.Url, ToastLength.Long)?.Show(); }
                break;
            default:
                Toast.MakeText(this, "The help has no page " + href, ToastLength.Short)?.Show();
                break;
        }
    }

    Bitmap? Picture(string path)
    {
        if (_pictures.TryGetValue(path, out var bmp)) return bmp;
        var data = Library.Picture(path);
        bmp = data == null ? null : BitmapFactory.DecodeByteArray(data, 0, data.Length);
        return _pictures[path] = bmp;
    }

    protected override void OnDestroy()
    {
        foreach (var b in _pictures.Values) { b?.Recycle(); b?.Dispose(); }
        _pictures.Clear();
        base.OnDestroy();
    }

    /// <summary>A link: cyan and underlined, follows its target when tapped or chosen with the D-pad's centre.</summary>
    sealed class LinkSpan(Action click) : ClickableSpan
    {
        public override void OnClick(View widget) => click();

        public override void UpdateDrawState(TextPaint ds)
        {
            base.UpdateDrawState(ds);
            ds.Color = UiUtil.Accent;
            ds.UnderlineText = true;
        }
    }

    /// <summary>Text in another typeface (code in JetBrains Mono), at a share of the surrounding size; TypefaceSpan(Typeface)
    /// needs API 28, the app runs from 24.</summary>
    sealed class FaceSpan(Typeface face, float scale) : MetricAffectingSpan
    {
        public override void UpdateDrawState(TextPaint? tp) => Apply(tp);
        public override void UpdateMeasureState(TextPaint textPaint) => Apply(textPaint);

        void Apply(TextPaint? tp)
        {
            if (tp == null) return;
            tp.SetTypeface(face);
            tp.TextSize *= scale;
        }
    }
}
