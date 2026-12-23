using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore;
using System.Globalization;

namespace NesAndroid.Debug;

public sealed class MemoryPanel : DebugPanel
{
    static readonly string[] Names = { "CPU $0000-$FFFF", "PPU $0000-$3FFF", "OAM (256)", "Palette RAM $3F00" };
    static readonly int[] Sizes = { 0x10000, 0x4000, 256, 32 };
    static readonly int[] Bases = { 0, 0, 0, 0x3F00 };

    readonly LinearLayout _root;
    readonly Spinner _spin;
    readonly EditText _goto;
    readonly HexList _list;
    readonly Adapter _adapter;
    readonly byte[] _cur = new byte[0x10000], _next = new byte[0x10000];
    int _region, _curRegion = -1, _nextRegion;
    bool _dirty = true;

    public MemoryPanel(Context c)
    {
        float d = c.Resources!.DisplayMetrics!.Density;
        _root = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Vertical };
        var top = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Horizontal };
        top.SetPadding((int)(4 * d), (int)(4 * d), (int)(4 * d), (int)(4 * d));
        _spin = new Spinner(c);
        UiUtil.StyleSpinner(c, _spin); // the control tokens (NesCore.Branding.ControlTokens)
        _spin.Adapter = new ArrayAdapter<string>(c, Android.Resource.Layout.SimpleSpinnerItem, Names);
        _goto = new EditText(c) { Text = "0000", Typeface = Typeface.Monospace };
        UiUtil.StyleInput(c, _goto, mono: true); // the control tokens (NesCore.Branding.ControlTokens)
        _goto.SetTextColor(UiUtil.Fg);
        _goto.SetSingleLine(true);
        _goto.SetMinEms(5);
        _goto.ImeOptions = Android.Views.InputMethods.ImeAction.Go;
        var go = UiUtil.Btn(c, "Go");
        top.AddView(_spin, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        top.AddView(_goto, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        top.AddView(go);
        _adapter = new Adapter(this, c);
        _list = new HexList(c, this) { Adapter = _adapter, DividerHeight = 0 };
        _list.SetBackgroundColor(UiUtil.Bg);
        _root.AddView(top);
        _root.AddView(_list, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        _spin.ItemSelected += (_, e) => { _region = e.Position; _dirty = true; _list.SetSelection(0); };
        void DoGo()
        {
            if (int.TryParse(_goto.Text!.Trim().TrimStart('$'), System.Globalization.NumberStyles.HexNumber, null, out int a))
            {
                int off = a - Bases[_region];
                if (off < 0 || off >= Sizes[_region]) off = Math.Clamp(a, 0, Sizes[_region] - 1);
                _list.SetSelection(off / _adapter.Bpr);
                var imm = (Android.Views.InputMethods.InputMethodManager?)c.GetSystemService(Context.InputMethodService);
                imm?.HideSoftInputFromWindow(_goto.WindowToken, 0);
            }
        }
        go.Click += (_, _) => DoGo();
        _goto.EditorAction += (_, e) => { DoGo(); e.Handled = true; };
    }

    public override View View => _root;

    public override void Capture(Nes nes)
    {
        int r = _region, size = Sizes[r];
        switch (r)
        {
            case 0: for (int i = 0; i < size; i++) _next[i] = nes.Peek((ushort)i); break;
            case 1: for (int i = 0; i < size; i++) _next[i] = nes.Ppu.PeekVram((ushort)i); break;
            case 2: Array.Copy(nes.Ppu.Oam, _next, 256); break;
            default: Array.Copy(nes.Ppu.PaletteRam, _next, 32); break;
        }
        _nextRegion = r;
    }

    public override void Render()
    {
        if (!Loaded) { if (_curRegion != -2) { _curRegion = -2; _adapter.Size = 0; _adapter.NotifyDataSetChanged(); } return; }
        int size = Sizes[_nextRegion];
        bool changed = _dirty || _curRegion != _nextRegion || !_cur.AsSpan(0, size).SequenceEqual(_next.AsSpan(0, size));
        if (!changed) return;
        _dirty = false;
        Array.Copy(_next, _cur, size);
        _curRegion = _nextRegion;
        _adapter.Region = _curRegion;
        _adapter.Size = size;
        _adapter.NotifyDataSetChanged();
    }

    sealed class HexList : ListView
    {
        readonly MemoryPanel _p;
        public HexList(Context c, MemoryPanel p) : base(c) { _p = p; }
        protected override void OnSizeChanged(int w, int h, int ow, int oh)
        {
            base.OnSizeChanged(w, h, ow, oh);
            using var paint = new Paint { TextSize = _p._adapter.TextPx };
            paint.SetTypeface(Typeface.Monospace);
            float cw = paint.MeasureText("0");
            int chars = (int)((w - 2 * _p._adapter.PadPx) / Math.Max(1f, cw));
            int n = (chars - 7) / 4;
            int bpr = n >= 16 ? 16 : n >= 8 ? 8 : 4;
            if (bpr != _p._adapter.Bpr) { _p._adapter.Bpr = bpr; _p._adapter.NotifyDataSetChanged(); }
        }
    }

    sealed class Adapter : BaseAdapter
    {
        readonly MemoryPanel _p;
        readonly StringBuilder _sb = new();
        public int Size, Region, Bpr = 8;
        public readonly float TextPx;
        public readonly int PadPx;
        public Adapter(MemoryPanel p, Context c)
        {
            _p = p;
            var d = c.Resources!.DisplayMetrics!;
            TextPx = 12 * d.Density;
            PadPx = (int)(6 * d.Density);
        }
        public override int Count => (Size + Bpr - 1) / Bpr;
        public override Java.Lang.Object? GetItem(int position) => null;
        public override long GetItemId(int position) => position;
        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            var tv = convertView as TextView;
            if (tv == null)
            {
                tv = new TextView(parent!.Context) { Typeface = Typeface.Monospace };
                tv.SetTextSize(Android.Util.ComplexUnitType.Px, TextPx);
                tv.SetTextColor(UiUtil.Fg);
                tv.SetPadding(PadPx, 0, PadPx, 0);
            }
            int off = position * Bpr, b = Bases[Region];
            var sb = _sb; sb.Clear();
            sb.Append((b + off).ToString("X4", CultureInfo.InvariantCulture)).Append(": ");
            var data = _p._cur;
            int n = Math.Min(Bpr, Size - off);
            for (int i = 0; i < n; i++) sb.Append(data[off + i].ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
            sb.Append(' ');
            for (int i = 0; i < n; i++) { byte v = data[off + i]; sb.Append(v >= 32 && v < 127 ? (char)v : '.'); }
            tv.Text = sb.ToString();
            return tv;
        }
    }
}
