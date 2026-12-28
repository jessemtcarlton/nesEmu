using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Brand = NesCore.Branding.Theme;
using Tok = NesCore.Branding.ControlTokens;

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
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://BeamRacer.Avalonia/")) { Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml") }); // the Lua editor
        Resources["ControlCornerRadius"] = new CornerRadius(0); // the desktop app's standard controls are square too
        // the control tokens where the Fluent theme's own greys differ from the Windows app: text boxes outlined in Edge (Cyan
        // with the focus) on the control fill, buttons outlined in Edge, and a selected item in the theme's selection colour
        // (the accent under Ink text reads below 4.5:1)
        static Avalonia.Media.SolidColorBrush B(uint argb) => new(C(argb));
        foreach (var (key, argb) in new (string, uint)[]
        {
            ("TextControlBorderBrush", Tok.Edge),
            ("TextControlBorderBrushPointerOver", Brand.Dim),
            ("TextControlBorderBrushFocused", Tok.EdgeFocus),
            ("TextControlBorderBrushDisabled", Tok.EdgeDisabled),
            ("TextControlBackground", Tok.Fill),
            ("TextControlBackgroundPointerOver", Tok.Fill),
            ("TextControlBackgroundFocused", Tok.Fill),
            ("ButtonBackground", Tok.Fill),
            ("ButtonBorderBrush", Tok.Edge),
            ("ButtonBorderBrushPointerOver", Brand.Dim),
            ("ButtonBorderBrushPressed", Tok.EdgeFocus),
            ("ButtonBackgroundDisabled", Tok.FillDisabled),
            ("ButtonBorderBrushDisabled", Tok.EdgeDisabled),
            ("ButtonForegroundDisabled", Tok.TextDisabled),
            ("TreeViewItemBackgroundSelected", Brand.Selection),
            ("TreeViewItemBackgroundSelectedPointerOver", Brand.Selection),
            ("TreeViewItemForegroundSelected", Tok.Text),
            ("TreeViewItemForegroundSelectedPointerOver", Tok.Text),
            ("ListBoxItemBackgroundSelected", Brand.Selection),
            ("ListBoxItemBackgroundSelectedPointerOver", Brand.Selection),
            ("ListBoxItemForegroundSelected", Tok.Text),
        })
            Resources[key] = B(argb);
        // a text box's hint (its watermark) in the hint colour at full strength: the Fluent theme draws it in the text colour
        // at half opacity, which its template sets (a style cannot change it), a grey only just above 4.5:1 on the control fill
        Styles.Add(new Style(x => x.OfType<Avalonia.Controls.TextBox>().Template().OfType<Avalonia.Controls.TextBlock>().Name("PART_Watermark"))
        {
            Setters = { new Setter(Avalonia.Controls.TextBlock.ForegroundProperty, B(Tok.TextHint)) },
        });
        Avalonia.Controls.Primitives.TemplatedControl.TemplateAppliedEvent.AddClassHandler<Avalonia.Controls.TextBox>((_, e) =>
        {
            if (e.NameScope.Find("PART_Watermark") is Avalonia.Controls.TextBlock hint) hint.Opacity = 1;
        });
        Resources["ButtonBorderThemeThickness"] = new Thickness(Tok.Border);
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
