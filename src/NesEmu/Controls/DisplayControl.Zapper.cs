namespace NesEmu.Controls;

// Pointer devices over the game image, through the host's shared PointerDevices (BeamRacer.Host): the Zapper or the Light Phaser
// (mouse aim, left click = trigger, right click = shoot off-screen), the Arkanoid paddle (mouse X across the image, left button =
// fire) and the scripts' mouse. This control gives it the pointer in its own pixels; the cursor is a cross while a gun is aimed.
public sealed partial class DisplayControl
{
    PointerDevices Pointer => _host.Pointer;

    /// <summary>The mouse aims a light gun.</summary>
    public bool ZapperActive => Pointer.Gun;

    /// <summary>The mouse moves the Arkanoid paddle.</summary>
    public bool PaddleActive => Pointer.Paddle;

    /// <summary>Which devices the mouse drives, after a game opens or the input setup changes (the cursor follows).</summary>
    public void RefreshPointer()
    {
        if (Pointer.Refresh()) Cursor = Pointer.Gun ? Cursors.Cross : Cursors.Default;
    }

    bool Warp => _gpu != null && D3DRenderer.Curved(View);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Pointer.Move(View, ClientSize.Width, ClientSize.Height, e.X, e.Y, Warp);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Pointer.Leave();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Pointer.Down(View, ClientSize.Width, ClientSize.Height, e.X, e.Y, e.Button == MouseButtons.Left, e.Button == MouseButtons.Right, e.Button == MouseButtons.Middle);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        Pointer.Up(View, ClientSize.Width, ClientSize.Height, e.X, e.Y, e.Button == MouseButtons.Left, e.Button == MouseButtons.Right, e.Button == MouseButtons.Middle);
    }
}
