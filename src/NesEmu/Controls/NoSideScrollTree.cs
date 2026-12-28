namespace NesEmu.Controls;

/// <summary>
/// A tree view that never scrolls sideways (TVS_NOHSCROLL, which a tree takes only when its window is made, not later). Its
/// long titles are cut by the owner's drawing instead. The theme styles it as a standard tree view.
/// </summary>
public sealed class NoSideScrollTree : TreeView
{
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style |= 0x8000; // TVS_NOHSCROLL
            return cp;
        }
    }
}
