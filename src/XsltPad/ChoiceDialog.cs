using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace XsltPad;

/// <summary>A small dialog with a text and one button per choice.</summary>
public static class ChoiceDialog
{
    /// <summary>The first choice is the default (Enter); Escape chooses "Cancel", or the only choice.</summary>
    /// <returns>The chosen button text, or null when the dialog was closed.</returns>
    public static Task<string?> ShowAsync(Window owner, string text, params string[] choices)
    {
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
        };
        var dialog = new Window
        {
            Title = "XsltPad",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 20,
                Children =
                {
                    new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 },
                    buttons,
                },
            },
        };
        foreach (string choice in choices)
        {
            var button = new Button
            {
                Content = choice,
                IsDefault = choice == choices[0],
                IsCancel = choice == "Cancel" || choices.Length == 1,
            };
            button.Classes.Add(button.IsDefault ? "accent" : "quiet");
            button.Click += (_, _) => dialog.Close(choice);
            buttons.Children.Add(button);
        }

        dialog.Opened += (_, _) => buttons.Children[0].Focus();
        return dialog.ShowDialog<string?>(owner);
    }
}
