using Avalonia.Input;

namespace BeamRacer.CrossPlatform;

// The mouse over the picture: light guns, the Arkanoid paddle and the scripts' mouse through the host's shared NesEmu.PointerDevices
// (the view's device pixels and size, as the Windows app's DisplayControl.Zapper.cs gives them), and the pointer's place for mouse
// tilt (Platform/KeyState.cs). The cursor is a cross while a light gun is aimed.
sealed partial class GameView
{
    static readonly Cursor Cross = new(StandardCursorType.Cross);

    (int W, int H, double X, double Y) Device(PointerEventArgs e)
    {
        double k = Avalonia.Controls.TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var p = e.GetPosition(this);
        return ((int)(Bounds.Width * k), (int)(Bounds.Height * k), p.X * k, p.Y * k);
    }

    /// <summary>The pointer moved over the view.</summary>
    public void PointerMove(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var (w, h, x, y) = Device(e);
        _session.Platform.KeyBoard.SetCursor((int)x, (int)y);
        // the Direct3D view's curved CRT: aim through the same curve the picture is drawn with, as the Windows app does
        var o = _session.View;
        _session.Host.Pointer.Move(o, w, h, x, y, D3DShown && NesEmu.Controls.D3DRenderer.Curved(o));
    }

    /// <summary>A button went down over the view.</summary>
    public void PointerDown(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var (w, h, x, y) = Device(e);
        var k = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        _session.Host.Pointer.Down(_session.View, w, h, x, y, k == PointerUpdateKind.LeftButtonPressed, k == PointerUpdateKind.RightButtonPressed, k == PointerUpdateKind.MiddleButtonPressed);
    }

    /// <summary>A button came up over the view.</summary>
    public void PointerUp(PointerReleasedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var (w, h, x, y) = Device(e);
        var k = e.InitialPressMouseButton;
        _session.Host.Pointer.Up(_session.View, w, h, x, y, k == MouseButton.Left, k == MouseButton.Right, k == MouseButton.Middle);
    }

    /// <summary>The cross-hair while a light gun is aimed, the arrow otherwise.</summary>
    public void UpdateCursor() => Cursor = _session.Host.Pointer.Gun ? Cross : Cursor.Default;
}
