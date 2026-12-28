namespace NesCore.Branding;

/// <summary>
/// The one look every standard control shares in both apps (buttons, tabs, text boxes, text areas, sliders, drop-downs, check
/// boxes, up-downs, list headers): sizes, spacing, border and the colour of each state. The desktop applies it in
/// src/NesEmu/Theme.Controls.cs, Android in src/NesAndroid/UiUtil.cs. Sizes are 96-DPI pixels on the desktop and dp on
/// Android. frontendtest checks every state's colours against WCAG 2.2 AA (<see cref="StatePairs"/>).
/// </summary>
public static class ControlTokens
{
    /// <summary>Smallest height of a button of one line at 96 DPI. Inputs (text box, drop-down, up-down, slider) and the buttons in
    /// a row with them take the height a one-line text box has at the UI font instead, so every row shares one baseline.</summary>
    public const int DesktopHeight = 24;
    /// <summary>Space between a label and the control it names, and between controls in a row (96-DPI px).</summary>
    public const int DesktopGap = 8;
    /// <summary>Space between two rows of a form (96-DPI px).</summary>
    public const int DesktopRowGap = 6;
    /// <summary>Text inset of buttons and the text in drop-downs (96-DPI px).</summary>
    public const int DesktopPadX = 8;
    /// <summary>The UI font size on the desktop (points, Chakra Petch Medium; wider than Segoe UI, so 8.5 fits the same layouts).</summary>
    public const float DesktopFontPt = 8.5f;
    /// <summary>Size of a check box / radio button mark (96-DPI px).</summary>
    public const int DesktopMark = 13;
    /// <summary>Slider: track thickness and thumb size (96-DPI px).</summary>
    public const int DesktopTrack = 4, DesktopThumbW = 10, DesktopThumbH = 18;

    /// <summary>Smallest touch target on Android (dp): WCAG 2.5.5 / Android's accessibility guideline.</summary>
    public const int AndroidTarget = 48;
    /// <summary>Horizontal padding of buttons and chips on Android (dp).</summary>
    public const int AndroidPadX = 14;
    /// <summary>Space between a label and its control, and between controls in a row, on Android (dp).</summary>
    public const int AndroidGap = 8;
    /// <summary>Space between rows on Android (dp).</summary>
    public const int AndroidRowGap = 6;
    /// <summary>Text size of controls on Android (sp; TV adds its own scale).</summary>
    public const float AndroidTextSp = 14f;

    /// <summary>Outline width of every control, and of the focus ring (px at 96 DPI / dp).</summary>
    public const int Border = 1, FocusBorder = 2;
    /// <summary>Corner cut of a control (the theme's racing-number shape, smaller than a card's): 45° cuts at the top-left and
    /// bottom-right corners, px at 96 DPI / dp. Desktop standard controls keep square corners (Windows draws their frames).</summary>
    public const float Cut = Theme.Cut;

    /// <summary>Fill of a control at rest.</summary>
    public const uint Fill = Theme.Raised;
    /// <summary>Fill under the pointer.</summary>
    public static uint FillHover => Theme.Mix(Theme.Raised, Theme.Rim, 0.6f);
    /// <summary>Fill while pressed.</summary>
    public const uint FillPressed = Theme.Rim;
    /// <summary>Fill of a toggle (or chip) that is on.</summary>
    public static uint FillOn => Theme.Mix(Theme.Raised, Theme.Cyan, 0.35f);
    /// <summary>Fill of a disabled control (the panel shows through).</summary>
    public const uint FillDisabled = Theme.Night;
    /// <summary>Text of a control, and its disabled text.</summary>
    public const uint Text = Theme.Ink, TextDisabled = Theme.Muted;
    /// <summary>Placeholder and secondary text in a control.</summary>
    public const uint TextHint = Theme.Dim;
    /// <summary>Outline at rest (3:1 against the panel and the background) and with the keyboard focus.</summary>
    public const uint Edge = Theme.Edge, EdgeFocus = Theme.Cyan;
    /// <summary>Outline of a disabled control (WCAG does not ask disabled controls for 3:1).</summary>
    public const uint EdgeDisabled = Theme.Rim;
    /// <summary>A slider's filled part and thumb, a check mark's box when on.</summary>
    public const uint Accent = Theme.Cyan;
    /// <summary>The mark drawn on <see cref="Accent"/> (a check box's tick).</summary>
    public const uint OnAccent = Theme.Void;
    /// <summary>Column headers of lists: Dim names on Night.</summary>
    public const uint HeaderText = Theme.Dim, HeaderFill = Theme.Night;

    /// <summary>
    /// Every state's text and outline against what it sits on, with the WCAG 2.2 AA minimum: 4.5:1 for text, 3:1 for a control's
    /// outline, the focus ring and the marks that show a state (slider thumb, check mark).
    /// </summary>
    public static IReadOnlyList<(string What, uint Fg, uint Bg, double Min)> StatePairs =>
    [
        ("control text at rest", Text, Fill, 4.5), ("control text under the pointer", Text, FillHover, 4.5),
        ("control text pressed", Text, FillPressed, 4.5), ("control text on a toggle that is on", Text, FillOn, 4.5),
        ("disabled control text", TextDisabled, FillDisabled, 4.5), ("placeholder text in a control", TextHint, Fill, 4.5),
        ("control outline on panels", Edge, Theme.Night, 3.0), ("control outline on the background", Edge, Theme.Void, 3.0),
        ("control outline against its own fill", Edge, Fill, 3.0),
        ("focus outline on panels", EdgeFocus, Theme.Night, 3.0), ("focus outline against the fill", EdgeFocus, Fill, 3.0),
        ("slider thumb on panels", Accent, Theme.Night, 3.0), ("slider's empty track on panels", Edge, Theme.Night, 3.0),
        ("check mark in its box", OnAccent, Accent, 3.0), ("check box on panels (on)", Accent, Theme.Night, 3.0),
        ("list header text", HeaderText, HeaderFill, 4.5),
        ("tab name (not open)", Theme.Dim, Theme.Night, 4.5), ("open tab's name", Theme.Ink, Fill, 4.5), ("open tab's mark", Theme.Cyan, Fill, 3.0),
    ];
}
