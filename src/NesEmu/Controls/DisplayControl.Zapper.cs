using NesCore;

namespace NesEmu.Controls;

// Pointer devices over the game image.
//  Zapper: mouse aim, left click = trigger, right click = shoot off-screen.
//  Arkanoid paddle: mouse X across the image = paddle position, left button = fire.
public sealed partial class DisplayControl
{
    bool _zapper, _paddle;
    bool _rightDown;

    /// <summary>Where the NES image is drawn inside the control (scaling / letterbox).</summary>
    public Rectangle DestRect()
    {
        int cw = ClientSize.Width, ch = ClientSize.Height;
        if (cw <= 0 || ch <= 0) return Rectangle.Empty;
        double s = Math.Min(cw / (double)Ppu.Width, ch / (double)Ppu.Height);
        if (IntegerScaling) s = Math.Max(1, Math.Floor(s));
        int w = (int)(Ppu.Width * s), h = (int)(Ppu.Height * s);
        return new Rectangle((cw - w) / 2, (ch - h) / 2, w, h);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ZapperActive
    {
        get => _zapper;
        set
        {
            _zapper = value;
            Cursor = value ? Cursors.Cross : Cursors.Default;
            if (!value) _host.Sampler.AimX = _host.Sampler.AimY = -1;
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool PaddleActive
    {
        get => _paddle;
        set { _paddle = value; if (!value) _host.MouseButton = false; }
    }

    void Aim(Point p)
    {
        var s = _host.Sampler;
        var d = DestRect();
        if (_rightDown || d.Width <= 0 || !d.Contains(p)) { s.AimX = s.AimY = -1; return; }
        s.AimX = Math.Clamp((p.X - d.X) * Ppu.Width / d.Width, 0, Ppu.Width - 1);
        s.AimY = Math.Clamp((p.Y - d.Y) * Ppu.Height / d.Height, 0, Ppu.Height - 1);
    }

    void Paddle(Point p)
    {
        var d = DestRect();
        if (d.Width <= 0) return;
        _host.Sampler.Paddle = Math.Clamp((p.X - d.X) * 255 / d.Width, 0, 255);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_zapper) Aim(e.Location);
        if (_paddle) Paddle(e.Location);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_zapper) { var s = _host.Sampler; s.AimX = s.AimY = -1; }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_paddle) { Paddle(e.Location); if (e.Button == MouseButtons.Left) _host.MouseButton = true; }
        if (!_zapper) return;
        if (e.Button == MouseButtons.Right) _rightDown = true; // aim off-screen while shooting
        Aim(e.Location);
        if (e.Button is MouseButtons.Left or MouseButtons.Right) _host.Sampler.Fire(4);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) _host.MouseButton = false;
        if (!_zapper) return;
        if (e.Button == MouseButtons.Right) { _rightDown = false; Aim(e.Location); }
    }
}
