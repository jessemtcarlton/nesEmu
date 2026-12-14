namespace NesEmu;

public sealed partial class MainForm
{
    LibraryForm? _library;
    internal Settings AppSettings => _settings;

    /// <summary>File > Library... (Ctrl+Shift+O): opens (or brings forward) the game library window.</summary>
    public LibraryForm ShowLibrary()
    {
        if (_library == null || _library.IsDisposed)
        {
            _library = new LibraryForm(this, _settings);
            _library.Show(this);
        }
        else
        {
            if (_library.WindowState == FormWindowState.Minimized) _library.WindowState = FormWindowState.Normal;
            _library.Activate();
        }
        return _library;
    }
}
