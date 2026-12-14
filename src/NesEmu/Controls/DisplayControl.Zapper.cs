using NesCore;

namespace NesEmu.Controls;

// Zapper light gun: mouse aim over the game image, left click = trigger, right click = shoot off-screen.
public sealed partial class DisplayControl
{
    bool _zapper;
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
            if (!value) _host.Nes.Zapper.AimX = _host.Nes.Zapper.AimY = -1;
        }
    }

    void Aim(Point p)
    {
        var z = _host.Nes.Zapper;
        var d = DestRect();
        if (_rightDown || d.Width <= 0 || !d.Contains(p)) { z.AimX = z.AimY = -1; return; }
        z.AimX = Math.Clamp((p.X - d.X) * Ppu.Width / d.Width, 0, Ppu.Width - 1);
        z.AimY = Math.Clamp((p.Y - d.Y) * Ppu.Height / d.Height, 0, Ppu.Height - 1);
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (_zapper) Aim(e.Location); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_zapper) { var z = _host.Nes.Zapper; z.AimX = z.AimY = -1; } }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!_zapper) return;
        if (e.Button == MouseButtons.Right) _rightDown = true; // aim off-screen while shooting
        Aim(e.Location);
        if (e.Button is MouseButtons.Left or MouseButtons.Right) _host.Nes.Zapper.Fire(4);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_zapper) return;
        if (e.Button == MouseButtons.Right) { _rightDown = false; Aim(e.Location); }
    }
}
