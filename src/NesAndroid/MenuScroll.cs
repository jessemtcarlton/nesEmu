using Android.Content;
namespace NesAndroid;

/// <summary>
/// The menu's list. After each layout it calls <see cref="AfterLayout"/>: ScrollView also scrolls a newly focused row into view
/// in its layout pass, after the focus change, so a row kept below the pinned section band (MainActivity.Menu.cs,
/// KeepFocusBelowBand) must be checked once that pass is done.
/// </summary>
public sealed class MenuScroll : ScrollView
{
    public Action? AfterLayout;

    public MenuScroll(Context c) : base(c) { }

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        base.OnLayout(changed, l, t, r, b);
        AfterLayout?.Invoke();
    }
}
