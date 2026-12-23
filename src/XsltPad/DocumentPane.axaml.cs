using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace XsltPad;

/// <summary>An XML editor with a heading and buttons to open and save its file.</summary>
public partial class DocumentPane : UserControl
{
    private string? note;

    public DocumentPane()
    {
        InitializeComponent();
        Editor.Options.IndentationSize = 2;
        Editor.Options.ConvertTabsToSpaces = true;
        // Namespaces look like links, but nobody wants to open them.
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        Editor.Options.HighlightCurrentLine = true;
        TextView textView = Editor.TextArea.TextView;
        textView[!TextView.CurrentLineBackgroundProperty] = new DynamicResourceExtension("CurrentLineBrush");
        textView.CurrentLineBorder = new Pen(Brushes.Transparent);
        Editor.TextChanged += (_, _) =>
        {
            UpdateFileName();
            TextChanged?.Invoke(this, EventArgs.Empty);
        };
        ActualThemeVariantChanged += (_, _) => UpdateHighlighting();
        UpdateHighlighting();
    }

    public event EventHandler? TextChanged;

    public string Heading
    {
        get => HeadingText.Text ?? "";
        set => HeadingText.Text = value;
    }

    /// <summary>Extension of new files, without the dot.</summary>
    public string FileExtension { get; set; } = "xml";

    /// <summary>For the output: it cannot be edited or opened, only saved.</summary>
    public bool IsReadOnly
    {
        get => Editor.IsReadOnly;
        set
        {
            Editor.IsReadOnly = value;
            OpenButton.IsVisible = !value;
            SaveButton.IsVisible = !value;
        }
    }

    /// <summary>Short text shown next to the heading.</summary>
    public string? Note
    {
        get => note;
        set
        {
            note = value;
            UpdateFileName();
        }
    }

    public string? FilePath { get; private set; }

    public string Text => Editor.Text;

    public bool HasUnsavedChanges => !IsReadOnly && Editor.IsModified;

    /// <summary>Replaces the whole text; the new text counts as saved.</summary>
    public void Load(string text, string? filePath = null)
    {
        FilePath = filePath;
        Editor.Text = text;
        Editor.IsModified = false;
        UpdateFileName();
    }

    public void GoTo(int line, int column)
    {
        DocumentLine documentLine = Editor.Document.GetLineByNumber(
            Math.Clamp(line, 1, Editor.Document.LineCount)
        );
        Editor.CaretOffset = documentLine.Offset + Math.Clamp(column - 1, 0, documentLine.Length);
        Editor.ScrollTo(documentLine.LineNumber, Math.Max(column, 1));
        Editor.TextArea.Focus();
    }

    public async Task OpenAsync()
    {
        if (IsReadOnly || !await ConfirmLosingChangesAsync())
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await ParentWindow.StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = $"Open {Heading}",
                FileTypeFilter = [XmlFileType, FilePickerFileTypes.All],
            }
        );
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        try
        {
            Load(await XmlTextFile.ReadAsync(path), path);
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            await ChoiceDialog.ShowAsync(ParentWindow, $"The file could not be opened.\n{exception.Message}", "OK");
        }
    }

    /// <returns>Whether the document is saved now.</returns>
    public async Task<bool> SaveAsync(bool askForPath = false)
    {
        string? path = FilePath;
        if (path is null || askForPath || IsReadOnly)
        {
            IStorageFile? file = await ParentWindow.StorageProvider.SaveFilePickerAsync(
                new FilePickerSaveOptions
                {
                    Title = $"Save {Heading}",
                    DefaultExtension = FileExtension,
                    SuggestedFileName = Path.GetFileName(FilePath) ?? $"{Heading}.{FileExtension}",
                    FileTypeChoices = [XmlFileType, FilePickerFileTypes.All],
                }
            );
            path = file?.TryGetLocalPath();
        }

        if (path is null)
        {
            return false;
        }

        try
        {
            string savedText = Text;
            await XmlTextFile.WriteAsync(path, savedText);
            FilePath = path;
            // Typing may have continued while the file was being written.
            Editor.IsModified = Text != savedText;
            UpdateFileName();
            return true;
        }
        catch (Exception exception) when (IsFileProblem(exception))
        {
            await ChoiceDialog.ShowAsync(ParentWindow, $"The file could not be saved.\n{exception.Message}", "OK");
            return false;
        }
    }

    /// <returns>Whether the text may be replaced or closed.</returns>
    public async Task<bool> ConfirmLosingChangesAsync()
    {
        if (!HasUnsavedChanges)
        {
            return true;
        }

        string? choice = await ChoiceDialog.ShowAsync(
            ParentWindow,
            $"Save the changes to {Heading}?",
            "Save",
            "Don't save",
            "Cancel"
        );
        return choice switch
        {
            "Save" => await SaveAsync(),
            "Don't save" => true,
            _ => false,
        };
    }

    private Window ParentWindow => (Window)TopLevel.GetTopLevel(this)!;

    private FilePickerFileType XmlFileType =>
        FileExtension == "xsl"
            ? new FilePickerFileType("XSLT stylesheet") { Patterns = ["*.xsl", "*.xslt"] }
            : new FilePickerFileType("XML document") { Patterns = ["*.xml"] };

    // ArgumentException: the XML declaration names an unknown encoding, or one that lacks a character.
    private static bool IsFileProblem(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException;

    private void UpdateFileName()
    {
        string fileName = FilePath is null ? "" : Path.GetFileName(FilePath);
        string unsavedMark = HasUnsavedChanges ? "●" : "";
        FileNameText.Text = string.Join(
            "  ",
            new[] { fileName, unsavedMark, Note }.Where(part => !string.IsNullOrEmpty(part))
        );
        ToolTip.SetTip(FileNameText, FilePath);
    }

    private void UpdateHighlighting() =>
        Editor.SyntaxHighlighting =
            ActualThemeVariant == ThemeVariant.Dark ? XmlHighlighting.Dark : XmlHighlighting.Light;

    private async void OnOpenClick(object? sender, RoutedEventArgs eventArguments) => await OpenAsync();

    private async void OnSaveClick(object? sender, RoutedEventArgs eventArguments) => await SaveAsync();

    private async void OnSaveAsClick(object? sender, RoutedEventArgs eventArguments) =>
        await SaveAsync(askForPath: true);
}
