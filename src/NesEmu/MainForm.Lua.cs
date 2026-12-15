namespace NesEmu;

public sealed partial class MainForm
{
    LuaForm? _luaForm;

    /// <summary>Tools > Lua Script Window (Ctrl+L).</summary>
    public void ShowLua()
    {
        if (_luaForm == null || _luaForm.IsDisposed)
        {
            _luaForm = new LuaForm(Host, _settings) { Owner = this };
            _luaForm.Location = new Point(Left + this.Px(60), Top + this.Px(60));
            _luaForm.Show();
        }
        else
        {
            if (_luaForm.WindowState == FormWindowState.Minimized) _luaForm.WindowState = FormWindowState.Normal;
            _luaForm.Activate();
        }
    }
}
