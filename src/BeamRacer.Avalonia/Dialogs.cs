using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The small modal dialogs the Windows app gets from MessageBox and its PromptDialog: a message with OK, a question with OK and
/// Cancel, and a one-line text prompt. Each is a themed window owned by the window that asks; Enter answers OK, Esc cancels.
/// </summary>
static class Dialogs
{
    /// <summary>The dialog last made (the selftest takes its picture and answers it).</summary>
    public static Window? Last { get; private set; }

    /// <summary>A message with an OK button.</summary>
    public static Task Tell(Window owner, string title, string text) => Show(owner, title, text, "OK", null, null);

    /// <summary>A question: true for OK (<paramref name="ok"/>), false for Cancel or Esc.</summary>
    public static async Task<bool> Ask(Window owner, string title, string text, string ok = "OK") =>
        await Show(owner, title, text, ok, "Cancel", null).ConfigureAwait(true) != null;

    /// <summary>A one-line answer, or null for Cancel.</summary>
    public static Task<string?> Prompt(Window owner, string title, string label, string value) => Show(owner, title, label, "OK", "Cancel", value);

    static async Task<string?> Show(Window owner, string title, string text, string ok, string? cancel, string? value)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var w = Make(title, text, ok, cancel, value, out _);
        Last = w;
        return await w.ShowDialog<string?>(owner).ConfigureAwait(true);
    }

    /// <summary>The dialog window (closes with the answer: "" or the text for OK, null for Cancel).</summary>
    public static Window Make(string title, string text, string ok, string? cancel, string? value, out TextBox? box)
    {
        var w = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, MinWidth = 360, MaxWidth = 640,
        };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 600 });
        TextBox? input = value == null ? null : new TextBox { Text = value, MinWidth = 320 };
        if (input != null) panel.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var okButton = new Button { Content = ok, IsDefault = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        okButton.Click += (_, _) => w.Close(input?.Text ?? "");
        buttons.Children.Add(okButton);
        if (cancel != null)
        {
            var c = new Button { Content = cancel, IsCancel = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            c.Click += (_, _) => w.Close(null);
            buttons.Children.Add(c);
        }
        panel.Children.Add(buttons);
        w.Content = panel;
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) { w.Close(null); e.Handled = true; } };
        w.Opened += (_, _) => { if (input != null) { input.Focus(); input.SelectAll(); } else okButton.Focus(); };
        box = input;
        return w;
    }
}
