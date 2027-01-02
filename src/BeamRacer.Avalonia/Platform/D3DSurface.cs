using Avalonia.Controls;
using Avalonia.Platform;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The Direct3D 11 game view's place in the Avalonia window (Windows): a native control host holding a <see cref="SurfaceWindow"/>.
/// Avalonia creates the window when the host is first shown in a window with native controls (never on the headless platform of
/// the selftest), places it over this control's bounds and shows or hides it with the control. It takes no pointer input itself
/// (<see cref="Avalonia.Input.InputElement.IsHitTestVisible"/> off, and the window passes the mouse on), so the game view beneath
/// gets the mouse. Avalonia draws nothing over it (a native window covers what Avalonia draws there), so everything shown over
/// the picture is drawn by Direct3D: the TV frame, the slowdown mark, the Lua overlay, the input display and the HUD.
/// </summary>
sealed class D3DSurface : NativeControlHost
{
    SurfaceWindow? _window;

    public D3DSurface()
    {
        IsHitTestVisible = false;
        Focusable = false;
    }

    /// <summary>The window was made (UI thread): the view starts its renderer on it.</summary>
    public event Action<SurfaceWindow>? Created;

    /// <summary>The window is about to go (UI thread): the view stops its renderer first.</summary>
    public event Action? Destroying;

    /// <summary>The window, once Avalonia made it.</summary>
    public SurfaceWindow? Window => _window;

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        if (!OperatingSystem.IsWindows() || parent.HandleDescriptor != "HWND") return base.CreateNativeControlCore(parent);
        _window = SurfaceWindow.CreateChild(parent.Handle);
        Created?.Invoke(_window);
        return new PlatformHandle(_window.Handle, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        if (_window == null || !OperatingSystem.IsWindows()) { base.DestroyNativeControlCore(control); return; }
        Destroying?.Invoke();
        _window.Dispose();
        _window = null;
    }
}
