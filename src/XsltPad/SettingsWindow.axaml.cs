using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace XsltPad;

/// <summary>Every change takes effect at once, so that it can be seen in the window behind.</summary>
public partial class SettingsWindow : Window
{
    private readonly UserSettings settings;
    private readonly Action settingsChanged;

    // The XAML loader needs a constructor without parameters.
    public SettingsWindow()
        : this(new UserSettings(), () => { }) { }

    public SettingsWindow(UserSettings settings, Action settingsChanged)
    {
        this.settings = settings;
        this.settingsChanged = settingsChanged;
        InitializeComponent();

        ThemeBox.SelectedItem = ThemeBox
            .Items.OfType<ComboBoxItem>()
            .First(item => (string?)item.Tag == settings.Theme);
        ThemeBox.SelectionChanged += (_, _) =>
            Change(() => settings.Theme = (string?)((ComboBoxItem)ThemeBox.SelectedItem!).Tag);

        EditorColorsBox.ItemsSource = Enum.GetValues<EditorColors>();
        EditorColorsBox.SelectedItem = settings.EditorColors;
        EditorColorsBox.SelectionChanged += (_, _) =>
            Change(() => settings.EditorColors = (EditorColors)EditorColorsBox.SelectedItem!);

        TextSizeBox.Minimum = (decimal)UserSettings.SmallestFontSize;
        TextSizeBox.Maximum = (decimal)UserSettings.LargestFontSize;
        TextSizeBox.Value = (decimal)settings.FontSize;
        TextSizeBox.ValueChanged += (_, _) =>
        {
            // Null while the box is empty.
            if (TextSizeBox.Value is { } size)
            {
                Change(() => settings.FontSize = (double)size);
            }
        };

        Connect(ShowBlocksSwitch, settings.ShowBlocks, isOn => settings.ShowBlocks = isOn);
        Connect(WordWrapSwitch, settings.WordWrap, isOn => settings.WordWrap = isOn);
        Connect(ProposeSwitch, settings.ProposeWhileTyping, isOn => settings.ProposeWhileTyping = isOn);
        Connect(CloseTagsSwitch, settings.CloseTags, isOn => settings.CloseTags = isOn);
        Connect(IndentSwitch, settings.IndentWhileTyping, isOn => settings.IndentWhileTyping = isOn);
        Connect(RunSwitch, settings.RunWhileTyping, isOn => settings.RunWhileTyping = isOn);
    }

    private void Connect(ToggleButton toggle, bool isOn, Action<bool> store)
    {
        toggle.IsChecked = isOn;
        toggle.IsCheckedChanged += (_, _) => Change(() => store(toggle.IsChecked == true));
    }

    private void Change(Action store)
    {
        store();
        settingsChanged();
    }

    private void OnDoneClick(object? sender, RoutedEventArgs eventArguments) => Close();
}
