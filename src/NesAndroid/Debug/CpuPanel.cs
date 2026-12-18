using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Text.Style;
using NesCore;
using System.Globalization;

namespace NesAndroid.Debug;

public sealed class CpuPanel : DebugPanel
{
    readonly ScrollView _scroll;
    readonly TextView _info, _dis;
    readonly StringBuilder _sb = new();
    readonly StringBuilder _db = new();
    string _infoText = "", _disText = "", _shownInfo = "", _shownDis = "";
    int _firstLineLen;
    Func<ushort, byte>? _peek;
    const int DisLines = 22;

    public CpuPanel(Context c)
    {
        float d = c.Resources!.DisplayMetrics!.Density;
        _scroll = new ScrollView(c);
        var ll = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Vertical };
        ll.SetPadding((int)(8 * d), (int)(8 * d), (int)(8 * d), (int)(8 * d));
        _info = UiUtil.Mono(c, 12);
        _dis = UiUtil.Mono(c, 12);
        _dis.SetPadding(0, (int)(8 * d), 0, 0);
        ll.AddView(_info);
        ll.AddView(_dis);
        _scroll.AddView(ll);
    }

    public override Android.Views.View View => _scroll;

    static void Flags(StringBuilder sb, byte p)
    {
        const string names = "NV-BDIZC";
        for (int i = 0; i < 8; i++) sb.Append((p & (0x80 >> i)) != 0 ? names[i] : '.');
    }

    public override void Capture(Nes nes)
    {
        var c = nes.Cpu; var p = nes.Ppu; var cart = nes.Cart!;
        var sb = _sb; sb.Clear();
        sb.Append("PC $").Append(c.PC.ToString("X4", CultureInfo.InvariantCulture)).Append("  A $").Append(c.A.ToString("X2", CultureInfo.InvariantCulture)).Append("  X $").Append(c.X.ToString("X2", CultureInfo.InvariantCulture)).Append("  Y $").Append(c.Y.ToString("X2", CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("SP $").Append(c.SP.ToString("X2", CultureInfo.InvariantCulture)).Append("  P $").Append(c.P.ToString("X2", CultureInfo.InvariantCulture)).Append("  [");
        Flags(sb, c.P);
        sb.Append(']').Append(c.Jammed ? "  JAMMED" : "").Append('\n');
        sb.Append("             NV-BDIZC\n");
        sb.Append("Cycles ").Append(nes.CycleCount).Append("   Frame ").Append(p.FrameCount).Append('\n');
        sb.Append("IRQ ").Append(nes.IrqLine ? "on" : "off").Append("  NMI ").Append(nes.NmiLine ? "on" : "off").Append("\n\n");
        sb.Append("PPU  scanline ").Append(p.Scanline).Append("  dot ").Append(p.Dot).Append('\n');
        sb.Append("CTRL   $").Append(p.Ctrl.ToString("X2", CultureInfo.InvariantCulture)).Append("  nmi=").Append((p.Ctrl >> 7) & 1).Append(" tall=").Append((p.Ctrl >> 5) & 1)
          .Append(" bg=").Append((p.Ctrl >> 4) & 1).Append(" spr=").Append((p.Ctrl >> 3) & 1).Append(" inc=").Append((p.Ctrl & 4) != 0 ? 32 : 1).Append(" nt=").Append(p.Ctrl & 3).Append('\n');
        sb.Append("MASK   $").Append(p.Mask.ToString("X2", CultureInfo.InvariantCulture)).Append("  bg=").Append((p.Mask >> 3) & 1).Append(" spr=").Append((p.Mask >> 4) & 1)
          .Append(" bgL=").Append((p.Mask >> 1) & 1).Append(" sprL=").Append((p.Mask >> 2) & 1).Append('\n');
        sb.Append("STATUS $").Append(p.Status.ToString("X2", CultureInfo.InvariantCulture)).Append("  vbl=").Append((p.Status >> 7) & 1).Append(" s0=").Append((p.Status >> 6) & 1).Append(" ovf=").Append((p.Status >> 5) & 1).Append('\n');
        sb.Append("v $").Append(p.V.ToString("X4", CultureInfo.InvariantCulture)).Append("  t $").Append(p.T.ToString("X4", CultureInfo.InvariantCulture)).Append("  x ").Append(p.FineX).Append("  w ").Append(p.W ? 1 : 0).Append("\n\n");
        sb.Append("Mapper ").Append(cart.MapperNumber).Append(" (").Append(nes.Mapper.Name).Append(")  ").Append(nes.Mapper.Mirroring);
        _infoText = sb.ToString();

        _peek ??= a => nes.Peek(a);
        var db = _db; db.Clear();
        ushort addr = c.PC;
        _firstLineLen = 0;
        for (int i = 0; i < DisLines; i++)
        {
            string s; int len;
            try { s = Disassembler.Disassemble(_peek, addr, out len); } catch { s = "???"; len = 1; }
            if (len < 1) len = 1;
            db.Append(i == 0 ? '>' : ' ').Append(addr.ToString("X4", CultureInfo.InvariantCulture)).Append("  ").Append(s);
            if (i == 0) _firstLineLen = db.Length;
            if (i < DisLines - 1) db.Append('\n');
            addr = (ushort)(addr + len);
        }
        _disText = db.ToString();
    }

    public override void Render()
    {
        if (!Loaded) { _info.Text = "No ROM loaded."; _dis.Text = ""; _shownInfo = _shownDis = ""; return; }
        if (_infoText != _shownInfo) { _shownInfo = _infoText; _info.Text = _infoText; }
        if (_disText != _shownDis)
        {
            _shownDis = _disText;
            var sp = new SpannableString(_disText);
            if (_firstLineLen > 0)
            {
                sp.SetSpan(new BackgroundColorSpan(Color.Rgb(0x3A, 0x5A, 0x9A)), 0, _firstLineLen, SpanTypes.ExclusiveExclusive);
                sp.SetSpan(new ForegroundColorSpan(Color.White), 0, _firstLineLen, SpanTypes.ExclusiveExclusive);
            }
            _dis.TextFormatted = sp;
        }
    }
}
