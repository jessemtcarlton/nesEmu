namespace NesEmu;

/// <summary>
/// High-DPI helpers. The app is Per-Monitor-V2 DPI aware (csproj ApplicationHighDpiMode): every window works in physical
/// pixels and WinForms rescales a form when it moves to a monitor with a different DPI (WM_DPICHANGED). The forms here are
/// built in code with sizes and positions written for 96 DPI (100%); <see cref="AutoScale96"/> makes WinForms scale them to
/// the window's DPI on creation and on every later DPI change. Custom-drawn controls scale their own metrics with
/// <see cref="Control.DeviceDpi"/> / <see cref="Control.LogicalToDeviceUnits(int)"/>.
/// </summary>
static class DpiUi
{
    /// <summary>
    /// Call at the end of a code-built form's constructor, after every child is added: declares the layout as 96-DPI pixels
    /// so WinForms scales the form, its children, minimum size and list columns by DeviceDpi / 96 (and again on DPI changes).
    /// </summary>
    public static void AutoScale96(this Form f)
    {
        f.SuspendLayout();
        f.AutoScaleDimensions = new SizeF(96f, 96f);
        f.AutoScaleMode = AutoScaleMode.Dpi;
        f.ResumeLayout(false);
        FitAutoSizeButtons(f);
        f.PerformLayout();
    }

    /// <summary>
    /// Auto-sized buttons grow only: their size was measured with the (already DPI-sized) font before the form scaled, then
    /// scaled again. Re-fit them to their text, at least the standard 75x23 button.
    /// </summary>
    static void FitAutoSizeButtons(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            if (c is Button { AutoSize: true, AutoSizeMode: AutoSizeMode.GrowOnly } b)
            {
                // same as grow-only from the default 75x23 at 96 DPI; the minimum size is rescaled with the form
                b.MinimumSize = b.LogicalToDeviceUnits(new Size(75, 23));
                b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            }
            if (c.HasChildren) FitAutoSizeButtons(c);
        }
    }

    /// <summary>DataGridView column widths are 96-DPI values too (see <see cref="ScaleColumns(ListView)"/>).</summary>
    public static void ScaleColumns(DataGridView g)
    {
        int dpi = 96;
        void Apply()
        {
            int now = g.DeviceDpi;
            if (now == dpi) return;
            foreach (DataGridViewColumn c in g.Columns) c.Width = (int)Math.Round(c.Width * (double)now / dpi);
            dpi = now;
        }
        Apply();
        g.DpiChangedAfterParent += (_, _) => Apply();
        g.HandleCreated += (_, _) => Apply();
    }

    /// <summary>
    /// Restores a window to saved bounds (physical pixels, saved at <paramref name="savedDpi"/>; 0 = unknown). Call once the
    /// handle exists (Load). The window is moved first (Windows rescales it if that puts it on a monitor with another DPI),
    /// then sized for the DPI of the monitor it is on now, so a window saved on a 100% monitor and restored on a 200% one
    /// keeps its apparent size.
    /// </summary>
    public static void PlaceAt(Form f, Rectangle r, int savedDpi)
    {
        f.Location = r.Location;
        int dpi = f.DeviceDpi;
        var size = savedDpi > 0 && savedDpi != dpi
            ? new Size((int)Math.Round(r.Width * (double)dpi / savedDpi), (int)Math.Round(r.Height * (double)dpi / savedDpi))
            : r.Size;
        f.Size = size;
    }

    /// <summary>A 96-DPI length in this control's current device pixels.</summary>
    public static int Px(this Control c, int logical) => c.LogicalToDeviceUnits(logical);

    /// <summary>A 96-DPI size in this control's current device pixels.</summary>
    public static Size Px(this Control c, Size logical) => c.LogicalToDeviceUnits(logical);

    /// <summary>
    /// Keeps a ListView's column widths proportional to the DPI: WinForms scales the control's bounds but not the widths of its
    /// columns. Widths given to Columns.Add are 96-DPI values; call once after the columns are added.
    /// </summary>
    public static void ScaleColumns(ListView lv)
    {
        int dpi = 96;
        void Apply()
        {
            int now = lv.DeviceDpi;
            if (now == dpi) return;
            foreach (ColumnHeader c in lv.Columns) c.Width = (int)Math.Round(c.Width * (double)now / dpi);
            dpi = now;
        }
        Apply();
        lv.DpiChangedAfterParent += (_, _) => Apply();
        lv.HandleCreated += (_, _) => Apply();
    }
}
