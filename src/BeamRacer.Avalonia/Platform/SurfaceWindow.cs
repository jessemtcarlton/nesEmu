using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The Win32 window the Direct3D 11 game view presents into (<see cref="D3DSurface"/> hosts it in the Avalonia window): a child
/// window of its own class that GDI never paints (no background brush, WM_ERASEBKGND answered). The mouse is not its: it answers
/// WM_NCHITTEST with HTTRANSPARENT, as the Windows app's GpuSurface does, and so does every window between it and the Avalonia
/// window (the native control host's holder, subclassed here), so Windows hit-tests on down to the Avalonia window, which gets
/// the mouse with its own coordinates: the pointer reaches <see cref="GameView"/> as it does over the Skia picture. It never
/// takes the keyboard focus (nothing here calls SetFocus), so keys stay with the Avalonia window. Windows only; UI thread only.
/// </summary>
[SupportedOSPlatform("windows")]
sealed unsafe class SurfaceWindow : IDisposable
{
    const uint WS_CHILD = 0x40000000, WS_POPUP = 0x80000000, WS_CLIPSIBLINGS = 0x04000000, WS_CLIPCHILDREN = 0x02000000;
    const uint WM_NCDESTROY = 0x0082, WM_NCHITTEST = 0x0084, WM_SIZE = 0x0005, WM_PAINT = 0x000F, WM_ERASEBKGND = 0x0014;
    const int GWLP_WNDPROC = -4, HTTRANSPARENT = -1;
    const uint GA_ROOT = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct WndClassEx
    {
        public uint Size, Style;
        public IntPtr WndProc;
        public int ClsExtra, WndExtra;
        public IntPtr Instance, Icon, Cursor, Background, MenuName, ClassName, IconSmall;
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)] static extern ushort RegisterClassEx(ref WndClassEx wc);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowEx(uint exStyle, string className, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")] static extern IntPtr CallWindowProc(IntPtr proc, IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern bool ValidateRect(IntPtr hwnd, IntPtr rect);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Rect r);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW")] static extern IntPtr GetModuleHandle(IntPtr name);

    const string ClassName = "BeamRacerD3DSurface";
    static bool _registered;
    /// <summary>The live surfaces by handle (their messages find them here), and the subclassed holders' own window procedures.</summary>
    static readonly Dictionary<IntPtr, SurfaceWindow> Live = [];
    static readonly Dictionary<IntPtr, IntPtr> Holders = [];

    bool _holdersDone;

    /// <summary>The window's handle (zero once disposed).</summary>
    public IntPtr Handle { get; private set; }

    /// <summary>The client area changed size (device pixels).</summary>
    public event Action<int, int>? Resized;

    /// <summary>Windows asked for a repaint (shown again, uncovered): the next present draws it.</summary>
    public event Action? Exposed;

    SurfaceWindow() { }

    /// <summary>A child window of <paramref name="parent"/>, not shown yet (the native control host shows and places it).</summary>
    public static SurfaceWindow CreateChild(IntPtr parent) => Create(parent, WS_CHILD | WS_CLIPSIBLINGS | WS_CLIPCHILDREN, 1, 1);

    /// <summary>A top-level window that is never shown, of <paramref name="w"/> x <paramref name="h"/> (the selftest's swap chain:
    /// nothing is presented into it).</summary>
    public static SurfaceWindow CreateHidden(int w, int h) => Create(IntPtr.Zero, WS_POPUP, w, h);

    static SurfaceWindow Create(IntPtr parent, uint style, int w, int h)
    {
        IntPtr instance = GetModuleHandle(IntPtr.Zero);
        if (!_registered)
        {
            var name = Marshal.StringToHGlobalUni(ClassName); // kept for the process: the class stays registered
            var wc = new WndClassEx
            {
                Size = (uint)sizeof(WndClassEx), WndProc = (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&Proc,
                Instance = instance, ClassName = name,
            };
            if (RegisterClassEx(ref wc) == 0) throw new InvalidOperationException("RegisterClassEx failed (" + Marshal.GetLastPInvokeError() + ")");
            _registered = true;
        }
        var s = new SurfaceWindow();
        s.Handle = CreateWindowEx(0, ClassName, "", style, 0, 0, w, h, parent, IntPtr.Zero, instance, IntPtr.Zero);
        if (s.Handle == IntPtr.Zero) throw new InvalidOperationException("CreateWindowEx failed (" + Marshal.GetLastPInvokeError() + ")");
        Live[s.Handle] = s;
        return s;
    }

    /// <summary>The client area's size now (device pixels).</summary>
    public (int W, int H) ClientSize => GetClientRect(Handle, out var r) ? (r.Right - r.Left, r.Bottom - r.Top) : (0, 0);

    [UnmanagedCallersOnly]
    static IntPtr Proc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l)
    {
        Live.TryGetValue(hwnd, out var s);
        switch (msg)
        {
            case WM_NCHITTEST:
                s?.PassMouseThroughHolders();
                return HTTRANSPARENT;
            case WM_ERASEBKGND:
                return 1; // the swap chain covers it all
            case WM_PAINT:
                ValidateRect(hwnd, IntPtr.Zero);
                s?.Exposed?.Invoke();
                return 0;
            case WM_SIZE:
                s?.Resized?.Invoke((int)(l.ToInt64() & 0xFFFF), (int)((l.ToInt64() >> 16) & 0xFFFF));
                return 0;
            case WM_NCDESTROY:
                Live.Remove(hwnd);
                break;
            default:
                break;
        }
        return DefWindowProc(hwnd, msg, w, l);
    }

    /// <summary>The windows between this one and the Avalonia window (the native control host puts a holder of its own between them)
    /// pass the mouse on too: HTTRANSPARENT from each, so Windows hit-tests down to the Avalonia window. Done once, at the first
    /// hit test (the host re-parents the window after making it).</summary>
    void PassMouseThroughHolders()
    {
        if (_holdersDone || Handle == IntPtr.Zero) return;
        var root = GetAncestor(Handle, GA_ROOT);
        if (root == IntPtr.Zero || root == Handle) return;
        _holdersDone = true;
        for (var p = GetParent(Handle); p != IntPtr.Zero && p != root; p = GetParent(p))
        {
            if (Holders.ContainsKey(p)) continue;
            var old = SetWindowLongPtr(p, GWLP_WNDPROC, (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&HolderProc);
            if (old != IntPtr.Zero) Holders[p] = old;
        }
    }

    [UnmanagedCallersOnly]
    static IntPtr HolderProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l)
    {
        if (!Holders.TryGetValue(hwnd, out var old)) return DefWindowProc(hwnd, msg, w, l);
        if (msg == WM_NCHITTEST) return HTTRANSPARENT;
        if (msg == WM_NCDESTROY) Holders.Remove(hwnd);
        return CallWindowProc(old, hwnd, msg, w, l);
    }

    public void Dispose()
    {
        if (Handle == IntPtr.Zero) return;
        var h = Handle;
        Handle = IntPtr.Zero;
        Live.Remove(h);
        DestroyWindow(h);
    }
}
