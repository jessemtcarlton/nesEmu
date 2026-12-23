using Android.Content;
using Android.Graphics;
using Android.Views;

namespace NesAndroid;

/// <summary>
/// Full-size overlay for the menu panel: a translucent scrim (tap = close) plus the panel itself.
/// Landscape: the panel is a column on the right (~40% of the width). Portrait: a sheet that fills the area below
/// the game picture (the controls area), so the game stays fully visible above it.
/// </summary>
public sealed class MenuOverlay : ViewGroup
{
    public readonly View Scrim;
    public readonly View Panel;

    public MenuOverlay(Context c, View panel) : base(c)
    {
        Scrim = new View(c) { Focusable = false, Clickable = true };
        Scrim.SetBackgroundColor(Color.Argb(110, 0x0A, 0x0A, 0x14));
        Panel = panel;
        AddView(Scrim);
        AddView(panel);
    }

    public static bool IsPortrait(int w, int h) => h > w;

    Rect PanelRect(int w, int h)
    {
        float d = Resources!.DisplayMetrics!.Density;
        if (IsPortrait(w, h))
        {
            int top = Math.Min(GameLayout.GameHeight(w, h), h * 55 / 100); // at least 45% of the height for the sheet
            return new Rect(0, top, w, h);
        }
        // a TV: clear of the overscan on the right, top and bottom (the scrim still covers the whole screen), and wider for
        // the larger text
        int ox = GameLayout.OverscanX, oy = GameLayout.OverscanY;
        int pw = Math.Max(w * (ox > 0 ? 46 : 40) / 100, (int)(340 * d));
        pw = Math.Min(pw, w * 65 / 100);
        return new Rect(w - pw - ox, oy, w - ox, h - oy);
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int w = MeasureSpec.GetSize(widthMeasureSpec), h = MeasureSpec.GetSize(heightMeasureSpec);
        SetMeasuredDimension(w, h);
        Scrim.Measure(MeasureSpec.MakeMeasureSpec(w, MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(h, MeasureSpecMode.Exactly));
        var r = PanelRect(w, h);
        Panel.Measure(MeasureSpec.MakeMeasureSpec(r.Width(), MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(r.Height(), MeasureSpecMode.Exactly));
    }

    int _rimFor = -1;

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        int w = r - l, h = b - t;
        Scrim.Layout(0, 0, w, h);
        var p = PanelRect(w, h);
        Panel.Layout(p.Left, p.Top, p.Right, p.Bottom);
        int portrait = IsPortrait(w, h) ? 1 : 0;
        if (portrait != _rimFor) { _rimFor = portrait; Panel.Background = new PanelRim(portrait == 1, Resources!.DisplayMetrics!.Density); }
    }
}
