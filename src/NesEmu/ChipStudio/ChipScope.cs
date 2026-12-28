namespace NesEmu.ChipStudio;

/// <summary>One channel's wave (the chip's solo copy of it), drawn from the oldest sample to the newest, scaled to its peak.</summary>
sealed class ChipScope : Control
{
    float[] _data = new float[MusicCore.Studio.SoundChip.ScopeLength];
    PointF[] _pts = new PointF[MusicCore.Studio.SoundChip.ScopeLength];

    /// <summary>A scope, empty.</summary>
    public ChipScope()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(0x10, 0x14, 0x1C);
        ForeColor = Color.FromArgb(0x50, 0xC0, 0x60);
        Height = 36;
    }

    /// <summary>The samples shown (a copy is not taken: the caller fills <see cref="Data"/> and calls Invalidate).</summary>
    public float[] Data => _data;
    /// <summary>Samples in <see cref="Data"/> to show.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Count { get; set; }
    /// <summary>Drawn grey (a muted channel).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Dim { get; set; }

    /// <inheritdoc/>
    protected override void OnPaint(PaintEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var g = e.Graphics;
        g.Clear(BackColor);
        int w = Width, h = Height, mid = h / 2;
        using (var grid = new Pen(Color.FromArgb(0x30, 0x38, 0x48))) g.DrawLine(grid, 0, mid, w, mid);
        int n = Math.Min(Count, _data.Length);
        if (n < 2) return;
        float mean = 0, peak = 1e-4f;
        for (int i = 0; i < n; i++) mean += _data[i];
        mean /= n;
        for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(_data[i] - mean));
        if (_pts.Length < n) _pts = new PointF[n];
        for (int i = 0; i < n; i++) _pts[i] = new PointF(i * (w - 1f) / (n - 1), mid - (_data[i] - mean) / peak * (mid - 2));
        using var pen = new Pen(Dim ? Color.Gray : ForeColor, 1.2f);
        g.DrawLines(pen, n == _pts.Length ? _pts : _pts[..n]);
    }
}
