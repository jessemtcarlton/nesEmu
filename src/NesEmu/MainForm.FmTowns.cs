namespace NesEmu;

// The FM Towns' captured mouse (Emulation > FM Towns is the shared SystemMenusModel's, MainForm.SettingsMenus.cs): while
// the keyboard is captured (Scroll Lock) on an FM Towns game with the mouse on, the pointer is hidden and held in the picture,
// and its movement goes to the machine.
public sealed partial class MainForm
{
    bool _townsMouseHooked, _townsCaptured;
    Point _townsCentre;

    /// <summary>Follows the display's mouse for the FM Towns' captured mouse (once; the setting itself is the shared model's).</summary>
    void HookTownsMouse()
    {
        if (_townsMouseHooked) return;
        _townsMouseHooked = true;
        _display.MouseMove += TownsMouseMove;
        _display.MouseDown += (_, e) => TownsMouseButtons(e);
        _display.MouseUp += (_, e) => TownsMouseButtons(e);
    }

    /// <summary>The mouse is captured: an FM Towns game with the mouse on, the keyboard captured, the window active.</summary>
    bool TownsMouseWanted => Host.TownsActive && Host.TownsMouseSetting && Host.KeyboardCapture && ContainsFocus;

    void TownsMouseMove(object? sender, MouseEventArgs e)
    {
        bool want = TownsMouseWanted;
        if (want != _townsCaptured)
        {
            _townsCaptured = want;
            if (want)
            {
                Cursor.Hide();
                var r = _display.RectangleToScreen(_display.ClientRectangle);
                Cursor.Clip = r;
                _townsCentre = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
                Cursor.Position = _townsCentre;
                return;
            }
            Cursor.Clip = Rectangle.Empty;
            Cursor.Show();
        }
        if (!want) return;
        var p = Cursor.Position;
        int dx = p.X - _townsCentre.X, dy = p.Y - _townsCentre.Y;
        if (dx == 0 && dy == 0) return;
        // host pixels to the machine's: the picture's 640 dots across the display's width
        double scale = 640.0 / Math.Max(1, _display.ClientSize.Width);
        Host.TownsMouseInput((int)Math.Round(dx * scale), (int)Math.Round(dy * scale), TownsButtons(MouseButtons));
        Cursor.Position = _townsCentre;
    }

    void TownsMouseButtons(MouseEventArgs e)
    {
        _ = e;
        if (_townsCaptured) Host.TownsMouseInput(0, 0, TownsButtons(MouseButtons));
    }

    static int TownsButtons(MouseButtons b) => ((b & System.Windows.Forms.MouseButtons.Left) != 0 ? 1 : 0) | ((b & System.Windows.Forms.MouseButtons.Right) != 0 ? 2 : 0);
}
