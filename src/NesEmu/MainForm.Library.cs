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
            _library.Show(); // not owned: the game window can come in front of it
            FormClosed -= CloseLibrary; FormClosed += CloseLibrary; // an unowned window does not close with the game window by itself
        }
        else
        {
            if (_library.WindowState == FormWindowState.Minimized) _library.WindowState = FormWindowState.Normal;
            _library.Activate();
        }
        return _library;
    }

    void CloseLibrary(object? sender, FormClosedEventArgs e)
    {
        if (_library != null && !_library.IsDisposed) _library.Close();
    }
}
