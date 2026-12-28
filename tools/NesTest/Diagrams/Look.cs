using NesCore.Text;
using NesCore.Branding;

namespace DocDiagrams;

/// <summary>The diagrams' fonts, sizes and colours: the app's Night Drive palette (NesCore.Branding.Theme) on an opaque
/// panel, so a picture reads the same on a light page, a dark page and in the apps' help.</summary>
sealed class Look
{
    public readonly TextFace Title, Subtitle, BoxTitle, Detail, Mono, Label, GroupTitle, Small, SmallMono, Header;

    public const float Margin = 22, PadX = 10, PadY = 7, MaxTextWidth = 200, MinBoxWidth = 84, BusHeight = 24;
    public const float GroupPad = 12, GroupTitleHeight = 24, Cut = 7, LineWidth = 2, BorderWidth = 1.5f;
    /// <summary>The widest a picture may be: about the width of the GitHub and site text column, so nothing is shrunk.</summary>
    public const int MaxWidth = 900;

    public const uint Background = Theme.Night;
    public const uint Frame = Theme.Rim;
    public const uint Ink = Theme.Ink, Dim = Theme.Dim, Muted = Theme.Muted;
    public const uint LabelFill = Theme.Void;

    public Look(string fontDir)
    {
        TtfFont Load(string f) => new(File.ReadAllBytes(Path.Combine(fontDir, f)));
        var bold = Load(Theme.FontTitle);
        var semi = Load(Theme.FontSemi);
        var body = Load(Theme.FontBody);
        var regular = Load(Theme.FontRegular);
        var mono = Load(Theme.FontMono);
        Title = new TextFace(bold, 22, Theme.FontTitle);
        Subtitle = new TextFace(regular, 14, Theme.FontRegular);
        BoxTitle = new TextFace(semi, 14.5f, Theme.FontSemi);
        GroupTitle = new TextFace(semi, 13.5f, Theme.FontSemi);
        Header = new TextFace(semi, 12.5f, Theme.FontSemi);
        Detail = new TextFace(body, 12.5f, Theme.FontBody);
        Label = new TextFace(body, 12, Theme.FontBody);
        Small = new TextFace(body, 12, Theme.FontBody);
        Mono = new TextFace(mono, 11.5f, Theme.FontMono);
        SmallMono = new TextFace(mono, 11, Theme.FontMono);
    }

    /// <summary>The colour of a kind (box outline, group frame, arrow).</summary>
    public static uint Color(string kind) => kind switch
    {
        "cpu" or "iface" => Theme.Cyan,
        "video" or "front" => Theme.Magenta,
        "sound" or "host" => Theme.Orange,
        "memory" or "cart" or "core" => Theme.Amber,
        "media" or "bios" => Theme.Hot,
        "io" or "plugin" => Theme.Edge,
        "service" => Theme.Green,
        _ => Theme.Dim,
    };

    /// <summary>A box's fill: the panel tinted with its kind's colour.</summary>
    public static uint Fill(string kind) => Theme.Mix(Theme.Raised, Color(kind), 0.13f);
    /// <summary>A group's fill.</summary>
    public static uint GroupFill(string kind) => Theme.Mix(Background, Color(kind), 0.05f);
    /// <summary>A group's frame.</summary>
    public static uint GroupFrame(string kind) => Theme.Mix(Background, Color(kind), 0.55f);
    /// <summary>The text colour of a group's title: its kind's colour where that is readable, else Ink.</summary>
    public static uint GroupTitleColor(string kind) =>
        Theme.Contrast(Color(kind), GroupFill(kind)) >= 4.5 ? Color(kind) : Ink;

    /// <summary>The default legend words of a kind.</summary>
    public static string KindName(string kind) => kind switch
    {
        "cpu" => "processor",
        "video" => "video",
        "sound" => "sound",
        "memory" => "memory",
        "cart" => "cartridge and mappers",
        "media" => "discs, tapes, disks",
        "io" => "input, timers, interrupts",
        "bios" => "firmware",
        "front" => "front end",
        "host" => "host",
        "service" => "shared service",
        "iface" => "interface",
        "core" => "console core",
        "plugin" => "plugin",
        _ => kind,
    };

    /// <summary>Every text / surface pair a diagram can draw, with its WCAG minimum; `diagrams` fails if one is too faint.</summary>
    public static IEnumerable<(string What, uint Fg, uint Bg, double Min)> ContrastPairs()
    {
        foreach (var k in Diagram.Kinds)
        {
            yield return ($"{k} box title", Ink, Fill(k), 4.5);
            yield return ($"{k} box detail", Dim, Fill(k), 4.5);
            yield return ($"{k} box outline", Color(k), Background, 3.0);
            yield return ($"{k} group title", GroupTitleColor(k), GroupFill(k), 4.5);
            yield return ($"{k} arrow on the panel", Color(k), Background, 3.0);
            yield return ($"{k} bus title", Ink, BusFill(k), 4.5);
        }
        yield return ("title", Ink, Background, 4.5);
        yield return ("subtitle and sources", Dim, Background, 4.5);
        yield return ("arrow label", Ink, LabelFill, 4.5);
        yield return ("table row text", Ink, Background, 4.5);
        yield return ("table band text", Theme.Cyan, TableBand, 4.5);
        yield return ("table striped row", Ink, TableStripe, 4.5);
        yield return ("table yes mark", Theme.Green, TableStripe, 3.0);
        yield return ("table partial mark", Theme.Amber, TableStripe, 3.0);
        yield return ("table no mark", Muted, TableStripe, 3.0);
    }

    public static uint BusFill(string kind) => Theme.Mix(Theme.Raised, Color(kind), 0.3f);
    public static uint TableStripe => Theme.Mix(Background, Theme.Raised, 0.7f);
    public static uint TableBand => Theme.Raised;
}
