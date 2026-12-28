using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The keyboard as the main window saw it: Avalonia sends key events, not a key state to poll, so the window records each key
/// down / up here (by virtual-key code and by position) and the emulation thread reads them per frame. All keys are let go when
/// the window loses the focus (a key released in another window is never seen).
/// </summary>
sealed class KeyState : KeyReader, IPositionalKeys
{
    // written by the UI thread, read by the emulation thread; a stale read is at most one frame late
    readonly bool[] _vk = new bool[256];
    readonly bool[] _pos = new bool[HidKeys.Count];
    readonly int[] _posVk = new int[HidKeys.Count];
    volatile bool _active;

    /// <summary>The main window has the focus (keys count only then). UI thread writes.</summary>
    public bool WindowActive
    {
        get => _active;
        set { _active = value; if (!value) ReleaseAll(); }
    }

    public override bool Down(int vk) => (uint)vk < 256 && Volatile.Read(ref _vk[vk]);

    /// <summary>UI thread: a key went down or up (<paramref name="vk"/> and <paramref name="hid"/> 0 = not known).</summary>
    public void Set(int vk, int hid, bool down)
    {
        if ((uint)vk < 256)
        {
            Volatile.Write(ref _vk[vk], down);
            // the side-less modifier codes follow either side, as GetAsyncKeyState reports them
            if (vk is Vk.LShift or Vk.RShift) Volatile.Write(ref _vk[Vk.Shift], _vk[Vk.LShift] || _vk[Vk.RShift]);
            if (vk is Vk.LControl or Vk.RControl) Volatile.Write(ref _vk[Vk.Control], _vk[Vk.LControl] || _vk[Vk.RControl]);
            if (vk is Vk.LMenu or Vk.RMenu) Volatile.Write(ref _vk[Vk.Menu], _vk[Vk.LMenu] || _vk[Vk.RMenu]);
        }
        if (hid is > 0 and < HidKeys.Count)
        {
            Volatile.Write(ref _pos[hid], down);
            if (vk > 0) _posVk[hid] = vk;
        }
    }

    /// <summary>UI thread: a mouse button (Vk.LButton, RButton, MButton) went down or up.</summary>
    public void SetMouse(int vk, bool down) { if (Vk.IsMouse(vk)) Volatile.Write(ref _vk[vk], down); }

    long _cursor = long.MinValue; // x in the high half, y in the low; MinValue = not over the window

    /// <summary>UI thread: the pointer's place in the window, in device pixels (mouse tilt reads its moves).</summary>
    public void SetCursor(int x, int y) => Interlocked.Exchange(ref _cursor, ((long)x << 32) | (uint)y);

    /// <summary>The pointer's last place in the window (false: never over it).</summary>
    public bool Cursor(out int x, out int y)
    {
        long v = Interlocked.Read(ref _cursor);
        x = (int)(v >> 32); y = (int)v;
        return v != long.MinValue;
    }

    /// <summary>Lets go of every key and button.</summary>
    public void ReleaseAll()
    {
        Array.Clear(_vk);
        Array.Clear(_pos);
    }

    public int[] Ids => AvaloniaKeys.PositionIds;
    bool IPositionalKeys.Down(int id) => (uint)id < (uint)_pos.Length && Volatile.Read(ref _pos[id]);
    /// <summary>The virtual key last typed at that position (the layout's), else a US keyboard's.</summary>
    public int VirtualKey(int id) => (uint)id < (uint)_posVk.Length && _posVk[id] != 0 ? _posVk[id] : AvaloniaKeys.UsVirtualKey(id);
}
