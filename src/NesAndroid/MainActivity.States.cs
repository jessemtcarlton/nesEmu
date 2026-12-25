using Android.Graphics;
using Android.Graphics.Drawables;
using System.Globalization;

namespace NesAndroid;

// Save-state slot picker for the menu panel: a scrolling strip of slots 0-9, each with its thumbnail (NesCore.StateThumbnail,
// written next to the state by both apps) and when it was saved; tap a slot to select it, then Save / Load.
public partial class MainActivity
{
    readonly Dictionary<string, (DateTime when, Bitmap? bmp)> _thumbCache = new();

    void BuildStateSlots()
    {
        bool CanUse() => _host.IsLoaded && !_host.NetplayActive;
        var strip = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        var scroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        scroll.AddView(strip);
        _panelList.AddView(scroll, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp4 });
        int tw = (int)(96 * _md), th = tw * NesCore.StateThumbnail.Height / NesCore.StateThumbnail.Width;
        for (int slot = 0; slot < StateSlots; slot++)
        {
            int s = slot;
            var card = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical, Focusable = true, Clickable = true };
            card.SetPadding(_mp4, _mp4, _mp4, _mp4);
            var img = new ImageView(this);
            img.SetScaleType(ImageView.ScaleType.FitCenter);
            img.SetBackgroundColor(UiUtil.Bg);
            card.AddView(img, new LinearLayout.LayoutParams(tw, th));
            var label = UiUtil.Mono(this, 11);
            label.SetSingleLine(false);
            label.SetMaxLines(2);
            card.AddView(label, new LinearLayout.LayoutParams(tw, -2) { TopMargin = _mp4 / 2 });
            card.Click += (_, _) => { _stateSlot = s; RefreshPanel(); };
            BindEnabled(card, CanUse);
            strip.AddView(card, new LinearLayout.LayoutParams(-2, -2) { RightMargin = _mp4 });
            _panelRefresh.Add(() =>
            {
                var t = _host.IsLoaded ? _host.StateTime(s) : null;
                label.Text = "Slot " + s + "\n" + (t == null ? "empty" : t.Value.ToString("MM-dd HH:mm", CultureInfo.CurrentCulture));
                label.SetTextColor(t == null ? UiUtil.Dim : UiUtil.Fg);
                img.SetImageBitmap(t == null ? null : Thumb(s, t.Value));
                card.Background = SlotBg(s == _stateSlot);
            });
        }
        // keep the selected slot in view when the panel opens
        scroll.Post(() =>
        {
            if (_stateSlot >= strip.ChildCount) return;
            var c = strip.GetChildAt(_stateSlot)!;
            scroll.ScrollTo(Math.Max(0, c.Left + c.Width / 2 - scroll.Width / 2), 0); // centred
        });

        var save = PanelButton("Save", () => DoState(_stateSlot, save: true), CanUse);
        var load = PanelButton("Load", () => DoState(_stateSlot, save: false), () => CanUse() && _host.StateTime(_stateSlot) != null && !_host.Hardcore); // RetroAchievements hardcore: no state loads
        _panelRefresh.Add(() => { save.Text = "Save to slot " + _stateSlot; load.Text = "Load slot " + _stateSlot; });
        Row(save, load);
        Caption(() => _host.Hardcore ? "Loading a state is off in hardcore mode." : "");
    }

    /// <summary>A slot tile: a cut card, outlined in cyan when it is the selected slot.</summary>
    Drawable SlotBg(bool selected)
    {
        var s = new StateListDrawable();
        s.AddState(new[] { Android.Resource.Attribute.StateFocused }, new CutDrawable(NesCore.Branding.Theme.Raised, NesCore.Branding.Theme.Cyan, 2.5f * _md, 10 * _md));
        s.AddState(Array.Empty<int>(), new CutDrawable(NesCore.Branding.Theme.Raised, selected ? NesCore.Branding.Theme.Cyan : NesCore.Branding.Theme.Rim, (selected ? 2f : 1f) * _md, 10 * _md));
        return s;
    }

    /// <summary>Decoded thumbnail of a slot, cached until the slot is saved again.</summary>
    Bitmap? Thumb(int slot, DateTime when)
    {
        var path = _host.StateThumbnailPath(slot);
        if (path == null) return null;
        if (_thumbCache.TryGetValue(path, out var c) && c.when == when) return c.bmp;
        Bitmap? bmp = null;
        try { bmp = BitmapFactory.DecodeFile(path); } catch { }
        _thumbCache[path] = (when, bmp);
        return bmp;
    }
}
