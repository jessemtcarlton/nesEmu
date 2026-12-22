using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace BeamRacer.CrossPlatform;

/// <summary>The application: the Fluent theme in its dark variant (the Night Drive look's base) and the main window.</summary>
sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var session = AppSession.Create(testRun: false);
            desktop.MainWindow = new MainWindow(session, Program.StartupGame);
            desktop.Exit += (_, _) => session.Dispose();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
