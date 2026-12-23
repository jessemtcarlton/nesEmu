using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace BeamRacer.CrossPlatform;

/// <summary>The application: the Fluent theme in its dark variant with the Night Drive colours and control tokens
/// (NesCore.Branding.ControlTokens: cyan accent, square corners) and the main window.</summary>
sealed class App : Application
{
    public override void Initialize()
    {
        static Avalonia.Media.Color C(uint argb) => Avalonia.Media.Color.FromUInt32(argb);
        var fluent = new FluentTheme();
        fluent.Palettes[ThemeVariant.Dark] = new ColorPaletteResources
        {
            Accent = C(NesCore.Branding.ControlTokens.Accent),
            RegionColor = C(NesCore.Branding.Theme.Night),
            AltHigh = C(NesCore.Branding.Theme.Void),
            BaseHigh = C(NesCore.Branding.ControlTokens.Text),
            ChromeMediumLow = C(NesCore.Branding.ControlTokens.Fill),
        };
        Styles.Add(fluent);
        Resources["ControlCornerRadius"] = new CornerRadius(0); // the desktop app's standard controls are square too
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
