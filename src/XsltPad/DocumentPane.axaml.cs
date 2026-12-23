using System.Xml;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using XsltPad.Editing;

namespace XsltPad;

/// <summary>An XML editor with a heading and buttons to open and save its file.</summary>
public partial class DocumentPane : UserControl
{
    private static readonly XmlFoldingStrategy FoldingStrategy = new() { ShowAttributesWhenFolded = true };

    private readonly BlockRenderer blockRenderer = new();
    private readonly CompletionAssistant completionAssistant;
    private readonly ErrorLineRenderer errorLineRenderer = new();
    private readonly FoldingManager foldingManager;
    private EditorColors editorColors;
    private readonly DispatcherTimer foldingTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    /// <summary>Two writes at the same time would block each other.</summary>
    private readonly SemaphoreSlim writing = new(1);
    private string fileExtension = "xml";

    /// <summary>Whether the shortcuts work on this document; only then its current line is marked.</summary>
    public bool IsActive
    {
        get => Editor.Options.HighlightCurrentLine;
        set => Editor.Options.HighlightCurrentLine = value;
    }

    public DocumentPane()
    {
        InitializeComponent();
        Editor.Options.IndentationSize = 2;
        Editor.Options.ConvertTabsToSpaces = true;
        // Namespaces look like links, but nobody wants to open them.
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        TextView textView = Editor.TextArea.TextView;
        textView[!TextView.CurrentLineBackgroundProperty] = new DynamicResourceExtension("CurrentLineBrush");
        Editor.TextArea[!TextArea.SelectionBrushProperty] = new DynamicResourceExtension("SelectedTextBrush");
        Editor[!FoldingMargin.FoldingMarkerBrushProperty] = new DynamicResourceExtension("LineNumberBrush");
        Editor[!FoldingMargin.FoldingMarkerBackgroundBrushProperty] = new DynamicResourceExtension("EditorBackgroundBrush");
        Editor[!FoldingMargin.SelectedFoldingMarkerBrushProperty] = new DynamicResourceExtension("AccentBrush");
        Editor[!FoldingMargin.SelectedFoldingMarkerBackgroundBrushProperty] = new DynamicResourceExtension("EditorBackgroundBrush");
        textView.CurrentLineBorder = new Pen(Brushes.Transparent);
        textView.BackgroundRenderers.Add(errorLineRenderer);
        textView.BackgroundRenderers.Add(blockRenderer);
        completionAssistant = new CompletionAssistant(Editor);
        foldingManager = FoldingManager.Install(Editor.TextArea);
        foldingTimer.Tick += (_, _) =>
        {
            foldingTimer.Stop();
            FoldingStrategy.UpdateFoldings(foldingManager, Editor.Document);
        };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DropEvent, OnDrop, RoutingStrategies.Tunnel);
        Editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            blockRenderer.CaretOffset = Editor.CaretOffset;
            RedrawBackground();
            CaretMoved?.Invoke(this, EventArgs.Empty);
        };
        Editor.TextChanged += (_, _) =>
        {
            foldingTimer.Stop();
            foldingTimer.Start();
            TextChanged?.Invoke(this, EventArgs.Empty);
        };
        // Not when the text changes: the editor only knows afterwards that it is modified.
        Editor.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextEditor.IsModifiedProperty)
            {
                UpdateFileName();
            }
        };
        // The editor has no find bar before.
        Editor.TemplateApplied += (_, _) => SetUpFindBar();
        // Before the editor selects the word.
        textView.AddHandler(PointerPressedEvent, OnTextPointerPressed, RoutingStrategies.Tunnel);
        textView.PointerMoved += OnTextPointerMoved;
        ActualThemeVariantChanged += (_, _) => UpdateColors();
        UpdateFileName();
        UpdateColors();
    }

    public event EventHandler? TextChanged;

    /// <summary>The file name, or whether there are unsaved changes, may be different now.</summary>
    public event EventHandler? FileNameChanged;

    public event EventHandler? CaretMoved;

    /// <summary>A file was opened, saved or let go.</summary>
    public event EventHandler? FilePathChanged;

    /// <summary>Something could not be done; the text says why.</summary>
    public event EventHandler<string>? ActionFailed;

    public string Heading
    {
        get => HeadingText.Text ?? "";
        set => HeadingText.Text = value;
    }

    /// <summary>Extension of new files, without the dot.</summary>
    public string FileExtension
    {
        get => fileExtension;
        set
        {
            fileExtension = value;
            completionAssistant.IsStylesheet = value == "xsl";
        }
    }

    /// <summary>Opens the given file somewhere else, instead of replacing the text of this pane.</summary>
    public Func<string, Task>? FileOpener { get; set; }

    /// <summary>
    /// Jumps to the definition of what is used at the given offset; false when nothing is used there.
    /// </summary>
    public Func<int, bool>? DefinitionOpener { get; set; }

    /// <summary>The bar with the heading, with which the pane can be dragged.</summary>
    public Control DragHandle => Header;

    public bool HasHeader
    {
        set => Header.IsVisible = value;
    }

    /// <summary>Whether the file name is a button with which another file can be chosen.</summary>
    public bool HasFileButton
    {
        get => FileButton.IsVisible;
        set => FileButton.IsVisible = value;
    }

    /// <summary>Proposes where to save a document that has no file yet.</summary>
    public Func<string>? NewFilePath { get; set; }

    /// <summary>Tells why a file cannot be the one of this pane; null when it can.</summary>
    public Func<string, string?> FindFileProblem { get; set; } = _ => null;

    public (int Line, int Column) CaretPosition => (Editor.TextArea.Caret.Line, Editor.TextArea.Caret.Column);

    /// <summary>The encoding in which the document will be saved.</summary>
    public string EncodingName =>
        // The declaration is at the beginning; reading all of a long document would be slow.
        XmlTextFile.EncodingName(Editor.Document.GetText(0, Math.Min(200, Editor.Document.TextLength)));

    /// <summary>Newest first; shown in the menu.</summary>
    public List<string> RecentFiles { get; set; } = [];

    /// <summary>Gives the XML input, whose names completion offers in a stylesheet.</summary>
    public Func<string> InputDocument
    {
        set => completionAssistant.InputDocument = value;
    }

    /// <summary>Short text shown next to the heading.</summary>
    public string? Note
    {
        get => NoteText.Text;
        set => NoteText.Text = value;
    }

    public string? FilePath { get; private set; }

    public string Text => Editor.Text;

    public bool HasUnsavedChanges => Editor.IsModified;

    public void ApplySettings(UserSettings settings)
    {
        Editor.FontSize = settings.FontSize;
        Editor.WordWrap = settings.WordWrap;
        blockRenderer.IsEnabled = settings.ShowBlocks;
        completionAssistant.ProposesWhileTyping = settings.ProposeWhileTyping;
        completionAssistant.ClosesTags = settings.CloseTags;
        completionAssistant.IndentsWhileTyping = settings.IndentWhileTyping;
        editorColors = settings.EditorColors;
        UpdateColors();
    }

    /// <summary>Replaces the whole text; the new text counts as saved.</summary>
    public void Load(string text, string? filePath = null)
    {
        FilePath = filePath;
        Editor.Text = text;
        Editor.IsModified = false;
        UpdateFileName();
    }

    /// <summary>
    /// Changes the text to what a stylesheet produced. This can be undone, and the view stays where
    /// it is. Without a file the new text does not count as unsaved.
    /// </summary>
    public void ShowGeneratedText(string text)
    {
        string oldText = Text;
        // Only the part that is different, so that a long document does not fill the undo history.
        int sameStart = oldText.AsSpan().CommonPrefixLength(text);
        int longestEnd = Math.Min(oldText.Length, text.Length) - sameStart;
        int sameEnd = 0;
        while (sameEnd < longestEnd && oldText[^(sameEnd + 1)] == text[^(sameEnd + 1)])
        {
            sameEnd++;
        }

        if (oldText != text)
        {
            Editor.Document.Replace(sameStart, oldText.Length - sameEnd - sameStart, text[sameStart..^sameEnd]);
            if (oldText.Length == 0)
            {
                Editor.CaretOffset = 0;
            }
        }

        if (FilePath is null)
        {
            Editor.IsModified = false;
        }

        UpdateFileName();
    }

    /// <summary>The text stays, but does not belong to a file any more.</summary>
    private void LetFileGo()
    {
        FilePath = null;
        Editor.IsModified = false;
        UpdateFileName();
        FilePathChanged?.Invoke(this, EventArgs.Empty);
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

    public void GoTo(int offset)
    {
        TextLocation location = Editor.Document.GetLocation(Math.Min(offset, Editor.Document.TextLength));
        GoTo(location.Line, location.Column);
    }

    /// <summary>Jumps between the opening and the closing tag of the element around the caret.</summary>
    public void GoToMatchingTag() => GoToMatchingTag(Editor.CaretOffset);

    private void GoToMatchingTag(int offset)
    {
        if (XmlScanner.FindMatchingTag(Text, offset) is { } tagOffset)
        {
            GoTo(tagOffset);
        }
    }

    /// <summary>Jumps to where the variable, function or template at the caret is defined.</summary>
    public void GoToDefinition()
    {
        if (DefinitionOpener?.Invoke(Editor.CaretOffset) != true)
        {
            ActionFailed?.Invoke(this, "Put the cursor on a variable, function or template");
        }
    }

    public void MarkErrorLines(IEnumerable<int> lineNumbers)
    {
        errorLineRenderer.LineNumbers = lineNumbers.ToHashSet();
        RedrawBackground();
    }

    public void Format()
    {
        try
        {
            using XmlReader reader = XmlReader.Create(
                new StringReader(Text),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null }
            );
            while (reader.Read()) { }
        }
        catch (XmlException exception)
        {
            ActionFailed?.Invoke(this, $"Cannot format: {exception.Message}");
            return;
        }

        string formatted = XmlFormatter.Format(Text);
        if (formatted != Text)
        {
            int line = Editor.TextArea.Caret.Line;
            Editor.Document.Replace(0, Editor.Document.TextLength, formatted);
            GoTo(line, 1);
        }
    }

    /// <summary>Turns the selection, or else the current line, into a comment or back.</summary>
    public void ToggleComment()
    {
        bool hasSelection = Editor.SelectionLength > 0;
        DocumentLine currentLine = Editor.Document.GetLineByNumber(Editor.TextArea.Caret.Line);
        int start = hasSelection ? Editor.SelectionStart : currentLine.Offset;
        int length = hasSelection ? Editor.SelectionLength : currentLine.Length;
        string selected = Editor.Document.GetText(start, length);
        string content = selected.Trim();
        if (content.Length == 0)
        {
            return;
        }

        string replacement;
        if (content.StartsWith("<!--") && content.EndsWith("-->") && content.IndexOf("-->") == content.Length - 3)
        {
            replacement = content[4..^3].Trim();
        }
        else if (content.Contains("--") || content.EndsWith('-'))
        {
            ActionFailed?.Invoke(this, "A comment cannot contain --");
            return;
        }
        else
        {
            replacement = $"<!-- {content} -->";
        }

        int contentStart = start + selected.IndexOf(content, StringComparison.Ordinal);
        Editor.Document.Replace(contentStart, content.Length, replacement);
        if (hasSelection)
        {
            // Stays selected, so that the same key turns it back.
            Editor.Select(contentStart, replacement.Length);
        }
    }

    public void ShowFind(bool withReplace = false)
    {
        Editor.SearchPanel.Open();
        Editor.SearchPanel.IsReplaceMode = withReplace;
        // The box appears only after the bar has been laid out.
        Dispatcher.UIThread.Post(Editor.SearchPanel.Reactivate, DispatcherPriority.Background);
    }

    // Later, because a pane that has just become visible cannot take the focus yet.
    public void FocusEditor() =>
        Dispatcher.UIThread.Post(() => Editor.TextArea.Focus(), DispatcherPriority.Background);

    /// <summary>Shows the menu of the pane next to a button outside of it.</summary>
    public void ShowMoreMenu(Control button)
    {
        var menu = (MenuFlyout)MoreButton.Flyout!;
        menu.Placement = PlacementMode.RightEdgeAlignedBottom;
        menu.ShowAt(button);
    }

    public void ShowGoToLine()
    {
        var lineBox = new TextBox { PlaceholderText = $"Line 1–{Editor.Document.LineCount}", Width = 160 };
        var flyout = new Flyout { Content = lineBox, Placement = PlacementMode.Center };
        lineBox.KeyDown += (_, eventArguments) =>
        {
            if (eventArguments.Key == Key.Enter && int.TryParse(lineBox.Text, out int line))
            {
                flyout.Hide();
                GoTo(line, 1);
            }
        };
        flyout.Opened += (_, _) => lineBox.Focus();
        flyout.ShowAt(this);
    }

    public async Task OpenAsync()
    {
        IReadOnlyList<IStorageFile> files = await ParentWindow.StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = $"Open {Heading}",
                FileTypeFilter = [FileType(FileExtension), FilePickerFileTypes.All],
            }
        );
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            await OpenAsync(path);
        }
    }

    private async Task OpenAsync(string path)
    {
        if (FindFileProblem(path) is { } problem)
        {
            await ChoiceDialog.ShowAsync(ParentWindow, problem, "OK");
        }
        else if (FileOpener is not null)
        {
            await FileOpener(path);
        }
        else if (await ConfirmLosingChangesAsync())
        {
            await LoadFileAsync(path);
        }
    }

    /// <summary>Replaces the text with that of the file, without asking.</summary>
    /// <returns>Whether it worked; if not, a message was shown.</returns>
    public async Task<bool> LoadFileAsync(string path)
    {
        try
        {
            Load(await XmlTextFile.ReadAsync(path), path);
            FilePathChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (Exception exception) when (XmlTextFile.IsFileProblem(exception))
        {
            await ChoiceDialog.ShowAsync(ParentWindow, $"The file could not be opened.\n{exception.Message}", "OK");
            return false;
        }
    }

    /// <summary>Shows what is in the file now, unless there are unsaved changes.</summary>
    public async Task ReloadAsync()
    {
        try
        {
            string text = await XmlTextFile.ReadAsync(FilePath!);
            if (!HasUnsavedChanges && text != Text)
            {
                int caret = Editor.CaretOffset;
                double scrollOffset = Editor.VerticalOffset;
                Load(text, FilePath);
                Editor.CaretOffset = Math.Min(caret, text.Length);
                Editor.ScrollToVerticalOffset(scrollOffset);
            }
        }
        catch (Exception exception) when (XmlTextFile.IsFileProblem(exception))
        {
            // The file is gone; the text stays, so that it can be saved again.
        }
    }

    /// <returns>Whether the document is saved now.</returns>
    public async Task<bool> SaveAsync(bool askForPath = false)
    {
        string? path = FilePath;
        if (path is null || askForPath)
        {
            path = await AskForNewPathAsync();
        }

        if (path is null)
        {
            return false;
        }

        if (FindFileProblem(path) is { } problem)
        {
            await ChoiceDialog.ShowAsync(ParentWindow, problem, "OK");
            return false;
        }

        await writing.WaitAsync();
        try
        {
            string savedText = Text;
            await XmlTextFile.WriteAsync(path, savedText);
            FilePath = path;
            // Typing may have continued while the file was being written.
            Editor.IsModified = Text != savedText;
            UpdateFileName();
            FilePathChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (Exception exception) when (XmlTextFile.IsFileProblem(exception))
        {
            await ChoiceDialog.ShowAsync(ParentWindow, $"The file could not be saved.\n{exception.Message}", "OK");
            return false;
        }
        finally
        {
            writing.Release();
        }
    }

    private async Task<string?> AskForNewPathAsync()
    {
        string suggestedPath = FilePath ?? NewFilePath?.Invoke() ?? $"{Heading}.{FileExtension}";
        string extension = Path.GetExtension(suggestedPath).TrimStart('.');
        IStorageProvider storageProvider = ParentWindow.StorageProvider;
        IStorageFile? file = await storageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions
            {
                Title = $"Save {Heading}",
                DefaultExtension = extension,
                SuggestedFileName = Path.GetFileName(suggestedPath),
                SuggestedStartLocation = Path.GetDirectoryName(suggestedPath) is { Length: > 0 } folder
                    ? await storageProvider.TryGetFolderFromPathAsync(folder)
                    : null,
                FileTypeChoices = [FileType(extension), FilePickerFileTypes.All],
            }
        );
        return file?.TryGetLocalPath();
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
            $"Save the changes to {(FilePath is null ? Heading : Path.GetFileName(FilePath))}?",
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

    private static FilePickerFileType FileType(string extension) =>
        extension switch
        {
            "xsl" or "xslt" => new FilePickerFileType("XSLT stylesheet") { Patterns = ["*.xsl", "*.xslt"] },
            "xml" => new FilePickerFileType("XML document") { Patterns = ["*.xml"] },
            _ => new FilePickerFileType($"{extension.ToUpperInvariant()} file") { Patterns = [$"*.{extension}"] },
        };

    private void UpdateFileName()
    {
        string fileName = Path.GetFileName(FilePath) ?? "";
        FileButtonText.Text = FilePath is null ? "Choose file" : fileName;
        ToolTip.SetTip(FileButton, FilePath is null ? "Run writes to this file" : $"Run writes to {FilePath}");
        FileNameText.Text = fileName;
        FileNameText.IsVisible = !HasFileButton && FilePath is not null;
        UnsavedMark.IsVisible = HasUnsavedChanges;
        ToolTip.SetTip(FileNameText, FilePath);
        FileNameChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetUpFindBar()
    {
        if (!Header.IsVisible)
        {
            // The handle for dragging is in the corner instead.
            Editor.SearchPanel.Margin = new Thickness(8, 4, 48, 8);
        }

        // After typing in the bar, its counter would show the last match instead of the selected one.
        Editor.SearchPanel.SearchOptionsChanged += (_, _) =>
            Dispatcher.UIThread.Post(() =>
            {
                if (Editor.SelectionLength > 0)
                {
                    Editor.SearchPanel.FindNext(Editor.SelectionStart);
                }
            });
        UpdateColors();
    }

    private void UpdateColors()
    {
        bool isDark = ActualThemeVariant == ThemeVariant.Dark;
        Editor.SyntaxHighlighting = XmlHighlighting.Definition(editorColors, isDark);
        Editor.Foreground = XmlHighlighting.TextBrush(editorColors, isDark);
        Editor.SearchPanel?.SetSearchResultsBrush(ThemeBrush("FoundTextBrush"));
        blockRenderer.LineBrush = ThemeBrush("BlockLineBrush");
        blockRenderer.CurrentLineBrush = ThemeBrush("AccentBrush");
        blockRenderer.CurrentTagBrush = ThemeBrush("BlockTagBrush");
        RedrawBackground();
    }

    // From the application, because the pane does not see its resources before it is shown.
    private IBrush? ThemeBrush(string name) =>
        Application.Current!.TryGetResource(name, ActualThemeVariant, out object? brush) ? (IBrush?)brush : null;

    private void RedrawBackground() => Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);

    private async void OnOpenClick(object? sender, RoutedEventArgs eventArguments) => await OpenAsync();

    private async void OnSaveClick(object? sender, RoutedEventArgs eventArguments) => await SaveAsync();

    private async void OnSaveAsClick(object? sender, RoutedEventArgs eventArguments) =>
        await SaveAsync(askForPath: true);

    private void OnMoreMenuOpening(object? sender, EventArgs eventArguments)
    {
        FillRecentFiles(RecentFilesItem);
        DefinitionItem.IsVisible = DefinitionOpener is not null;
    }

    private void OnFileMenuOpening(object? sender, EventArgs eventArguments)
    {
        FillRecentFiles(FileButtonRecentItem);
        NoFileItem.IsEnabled = FilePath is not null;
    }

    private void FillRecentFiles(MenuItem menuItem)
    {
        menuItem.IsEnabled = RecentFiles.Count > 0;
        menuItem.ItemsSource = RecentFiles
            .Select(path =>
            {
                // A text block, because a plain header would treat _ as an access key.
                var item = new MenuItem { Header = new TextBlock { Text = path } };
                item.Click += async (_, _) => await OpenAsync(path);
                return item;
            })
            .ToList();
    }

    private void OnFormatClick(object? sender, RoutedEventArgs eventArguments) => Format();

    private void OnCommentClick(object? sender, RoutedEventArgs eventArguments) => ToggleComment();

    private void OnFindClick(object? sender, RoutedEventArgs eventArguments) => ShowFind();

    private void OnReplaceClick(object? sender, RoutedEventArgs eventArguments) => ShowFind(withReplace: true);

    private void OnNoFileClick(object? sender, RoutedEventArgs eventArguments) => LetFileGo();

    private void OnMatchingTagClick(object? sender, RoutedEventArgs eventArguments) => GoToMatchingTag();

    private void OnTextPointerPressed(object? sender, PointerPressedEventArgs eventArguments)
    {
        if (
            !eventArguments.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || FindLinkOffset(eventArguments) is not { } offset
        )
        {
            return;
        }

        eventArguments.Handled = true;
        if (DefinitionOpener?.Invoke(offset) != true)
        {
            GoToMatchingTag(offset);
        }
    }

    private void OnTextPointerMoved(object? sender, PointerEventArgs eventArguments) =>
        Editor.TextArea.TextView.Cursor =
            FindLinkOffset(eventArguments) is null ? null : new Cursor(StandardCursorType.Hand);

    /// <returns>The offset under the pointer when a click with Ctrl there jumps somewhere, or null.</returns>
    private int? FindLinkOffset(PointerEventArgs eventArguments)
    {
        TextView textView = Editor.TextArea.TextView;
        KeyModifiers commandKey = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (
            eventArguments.KeyModifiers != commandKey
            || textView.GetPosition(eventArguments.GetPosition(textView) + textView.ScrollOffset) is not { } position
        )
        {
            return null;
        }

        int offset = Editor.Document.GetOffset(position.Location);
        bool isLink =
            (DefinitionOpener is not null && DefinitionFinder.ReferenceAt(Text, offset) is not null)
            || XmlScanner.IsInTagWithPartner(Text, offset);
        return isLink ? offset : null;
    }

    private void OnDefinitionClick(object? sender, RoutedEventArgs eventArguments) => GoToDefinition();

    private void OnGoToLineClick(object? sender, RoutedEventArgs eventArguments) => ShowGoToLine();

    private async void OnCopyAllClick(object? sender, RoutedEventArgs eventArguments)
    {
        if (ParentWindow.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(Text);
        }
    }

    private void OnFoldAllClick(object? sender, RoutedEventArgs eventArguments)
    {
        // The root element stays open, or nothing would be left to see.
        foreach (FoldingSection folding in foldingManager.AllFoldings.Skip(1))
        {
            folding.IsFolded = true;
        }
    }

    private void OnUnfoldAllClick(object? sender, RoutedEventArgs eventArguments)
    {
        foreach (FoldingSection folding in foldingManager.AllFoldings)
        {
            folding.IsFolded = false;
        }
    }

    private void OnDragOver(object? sender, DragEventArgs eventArguments)
    {
        if (eventArguments.DataTransfer.Contains(DataFormat.File))
        {
            eventArguments.DragEffects = DragDropEffects.Copy;
            eventArguments.Handled = true;
        }
    }

    private async void OnDrop(object? sender, DragEventArgs eventArguments)
    {
        if (eventArguments.DataTransfer.TryGetFile()?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        eventArguments.Handled = true;
        await OpenAsync(path);
    }
}
