using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XsltPad.Editing;
using XsltPad.Layout;
using XsltPad.Transformation;

namespace XsltPad;

public partial class MainWindow : Window
{
    private readonly UserSettings settings = UserSettings.Load();
    private readonly TransformWorkerClient workerClient = new();

    // Separate, so that trying an XPath does not have to wait for a running stylesheet.
    private readonly TransformWorkerClient xpathWorkerClient = new();
    private readonly DispatcherTimer parameterTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly ObservableCollection<StylesheetTab> tabs = [];
    private DocumentPane activePane;
    private CancellationTokenSource? runningXPath;
    private readonly DispatcherTimer typingPauseTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CancellationTokenSource? runningTransformation;
    private bool runAgain;
    private bool writeOutputFile;
    private bool closeConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        // Not an override of OnPropertyChanged: that is already called while the controls are created.
        PropertyChanged += (_, change) =>
        {
            if (change.Property == IsExtendedIntoWindowDecorationsProperty || change.Property == WindowStateProperty)
            {
                UpdateTitleBarMargin();
            }
        };
        UpdateTitleBarMargin();
        Workspace.AddArea(WorkspaceArea.Stylesheet, StylesheetArea);
        Workspace.AddArea(WorkspaceArea.Input, InputArea);
        Workspace.AddArea(WorkspaceArea.Output, OutputArea);
        Workspace.AddArea(WorkspaceArea.Tools, ToolsArea);
        Workspace.AddHandle(WorkspaceArea.Stylesheet, StylesheetHandle);
        Workspace.AddHandle(WorkspaceArea.Input, XmlInputPane.DragHandle);
        Workspace.AddHandle(WorkspaceArea.Tools, ToolsHandle);
        Workspace.CurrentLayout = settings.Layout is { IsComplete: true } layout ? layout : LayoutTemplates.Standard;
        ActivateOnClick(StylesheetArea, () => CurrentTab.StylesheetPane);
        ActivateOnClick(InputArea, () => XmlInputPane);
        ActivateOnClick(OutputArea, () => CurrentTab.OutputPane);
        FillLayoutMenu();
        SetUpGit();
        activePane = XmlInputPane;
        TabList.ItemsSource = tabs;
        if (!TryLoad(XmlInputPane, settings.LastInput))
        {
            XmlInputPane.Load(EmbeddedFile.ReadText("example.xml"));
        }

        XmlInputPane.RecentFiles = settings.RecentInputs;
        OpenLastStylesheets();
        SetUpPane(XmlInputPane);
        SetUpSource(XmlInputPane);
        ActualThemeVariantChanged += (_, _) => UpdateThemeButton();
        ApplySettings();
        Width = settings.WindowWidth;
        Height = settings.WindowHeight;
        WindowState = settings.IsWindowMaximized ? WindowState.Maximized : WindowState.Normal;
        UpdateThemeButton();

        parameterTimer.Tick += (_, _) =>
        {
            parameterTimer.Stop();
            UpdateParameters();
        };
        typingPauseTimer.Tick += async (_, _) =>
        {
            typingPauseTimer.Stop();
            if (!CurrentTab.WasRunWith(CreateRequest(CurrentTab)))
            {
                await RunAsync(writesOutputFile: false);
            }
        };
        AddHandler(PointerWheelChangedEvent, OnWheelChanged, RoutingStrategies.Tunnel);
        // Before the editors see the keys.
        AddHandler(KeyDownEvent, OnShortcutKeyDown, RoutingStrategies.Tunnel);
        Opened += async (_, _) =>
        {
            FitIntoScreen();
            CurrentTab.StylesheetPane.GoTo(1, 1);
            // The file may have been edited by hand, so it is shown as it is.
            if (CurrentTab.OutputPane.FilePath is null)
            {
                await RunAsync(writesOutputFile: false);
            }
        };
    }

    // One tab is always open.
    private StylesheetTab CurrentTab => (StylesheetTab)TabList.SelectedItem!;

    private IEnumerable<DocumentPane> AllPanes =>
        tabs.SelectMany(tab => new[] { tab.StylesheetPane, tab.OutputPane }).Append(XmlInputPane);

    /// <summary>The document on which the shortcuts and the buttons at the left work.</summary>
    private DocumentPane ActivePane
    {
        get => activePane;
        set
        {
            activePane.IsActive = false;
            activePane = value;
            activePane.IsActive = true;
            StylesheetArea.Classes.Set("active", activePane == CurrentTab.StylesheetPane);
            InputArea.Classes.Set("active", activePane == XmlInputPane);
            OutputArea.Classes.Set("active", activePane == CurrentTab.OutputPane);
            ShowCaret();
        }
    }

    private bool RunsWhileTyping => RunWhileTypingButton.IsChecked == true;

    /// <summary>Otherwise the title bar could be out of reach on a small screen.</summary>
    private void FitIntoScreen()
    {
        if (WindowState != WindowState.Normal || Screens.ScreenFromWindow(this) is not { } screen)
        {
            return;
        }

        PixelSize available = screen.WorkingArea.Size;
        var size = PixelSize.FromSize(FrameSize ?? ClientSize, screen.Scaling);
        if (size.Width <= available.Width && size.Height <= available.Height)
        {
            return;
        }

        var frame = (FrameSize ?? ClientSize) - ClientSize;
        Width = Math.Min(Width, available.Width / screen.Scaling - frame.Width);
        Height = Math.Min(Height, available.Height / screen.Scaling - frame.Height);
        Position = screen.WorkingArea.Position;
    }

    /// <summary>Leaves room for the window buttons, which lie on top of the title bar.</summary>
    private void UpdateTitleBarMargin() =>
        TitleBar.Margin =
            !IsExtendedIntoWindowDecorations ? default
            : OperatingSystem.IsMacOS() ? new Thickness(WindowState == WindowState.FullScreen ? 0 : 72, 0, 0, 0)
            : new Thickness(0, 0, 140, 0);

    private static bool TryLoad(DocumentPane pane, string? path)
    {
        try
        {
            if (File.Exists(path))
            {
                pane.Load(XmlTextFile.Read(path), path);
                return true;
            }
        }
        catch (Exception exception) when (XmlTextFile.IsFileProblem(exception))
        {
            // Not readable any more.
        }

        return false;
    }

    /// <summary>A click anywhere in an area makes its document the active one, also next to the text.</summary>
    private void ActivateOnClick(Control area, Func<DocumentPane> findPane) =>
        area.AddHandler(
            PointerPressedEvent,
            (_, eventArguments) =>
            {
                // Clicks in menus and other popups of the area arrive here, too.
                if (eventArguments.Source is not Visual source || !area.IsVisualAncestorOf(source))
                {
                    return;
                }

                ActivePane = findPane();
                if (!ActivePane.IsKeyboardFocusWithin)
                {
                    ActivePane.FocusEditor();
                }
            },
            // After the button or the text that was clicked has taken the focus.
            RoutingStrategies.Bubble,
            handledEventsToo: true
        );

    private void ActivateStylesheet()
    {
        ActivePane = CurrentTab.StylesheetPane;
        ActivePane.FocusEditor();
    }

    private void SetUpPane(DocumentPane pane)
    {
        pane.CaretMoved += (_, _) =>
        {
            if (pane == ActivePane)
            {
                ShowCaret();
            }
        };
        // The editor marks the event as handled.
        pane.AddHandler(
            GotFocusEvent,
            (_, _) => ActivePane = pane,
            handledEventsToo: true
        );
        pane.ActionFailed += (_, text) => ShowStatus(text, isFailure: true);
        pane.FilePathChanged += async (_, _) =>
        {
            if (pane.FilePath is not null)
            {
                UserSettings.AddRecentFile(pane.RecentFiles, pane.FilePath);
            }

            await ShowRepositoryAsync();
        };
    }

    /// <summary>For the stylesheets and the input, from which the output is made.</summary>
    private void SetUpSource(DocumentPane pane)
    {
        pane.TextChanged += OnDocumentChanged;
        pane.FilePathChanged += (_, _) =>
        {
            // Other stylesheets may include the file that was saved.
            foreach (StylesheetTab tab in tabs)
            {
                tab.LastRequest = null;
            }
        };
    }

    private StylesheetTab AddTab()
    {
        var pane = new DocumentPane
        {
            Heading = "the stylesheet",
            FileExtension = "xsl",
            HasHeader = false,
            IsVisible = false,
            InputDocument = () => XmlInputPane.Text,
            RecentFiles = settings.RecentStylesheets,
            FileOpener = OpenStylesheetAsync,
        };
        var outputPane = new DocumentPane
        {
            Heading = "Output",
            HasFileButton = true,
            IsVisible = false,
            RecentFiles = settings.RecentOutputs,
            FindFileProblem = path =>
                IsSourceFile(path) ? "This file is open as stylesheet or input. Choose another one." : null,
        };
        var tab = new StylesheetTab(pane, outputPane);
        pane.DefinitionOpener = offset => GoToDefinition(pane, offset);
        outputPane.NewFilePath = () => ProposeOutputPath(tab);
        outputPane.FilePathChanged += (_, _) => RememberOutputFile(tab);
        Workspace.AddHandle(WorkspaceArea.Output, outputPane.DragHandle);
        outputPane.ApplySettings(settings);
        SetUpPane(outputPane);
        OutputPanes.Children.Add(outputPane);

        pane.ApplySettings(settings);
        SetUpPane(pane);
        SetUpSource(pane);
        pane.FilePathChanged += (_, _) =>
        {
            if (outputPane.FilePath is not null)
            {
                RememberOutputFile(tab);
            }
        };
        pane.TextChanged += (_, _) =>
        {
            parameterTimer.Stop();
            parameterTimer.Start();
        };
        StylesheetPanes.Children.Add(pane);
        tabs.Add(tab);
        return tab;
    }

    private bool IsSourceFile(string path) =>
        tabs.Select(tab => tab.FilePath)
            .Append(XmlInputPane.FilePath)
            .Contains(path, StringComparer.OrdinalIgnoreCase);

    /// <summary>Next to the stylesheet and named like it.</summary>
    private string ProposeOutputPath(StylesheetTab tab)
    {
        string folder = Path.GetDirectoryName(tab.FilePath ?? XmlInputPane.FilePath) ?? "";
        string name = Path.GetFileNameWithoutExtension(tab.FilePath) ?? "output";
        string extension = StylesheetInspector.FindOutputExtension(tab.StylesheetPane.Text);
        string path = Path.Combine(folder, $"{name}.{extension}");
        // The input is often named like the stylesheet.
        return IsSourceFile(path) ? Path.Combine(folder, $"{name}-output.{extension}") : path;
    }

    private void RememberOutputFile(StylesheetTab tab)
    {
        if (tab.FilePath is null)
        {
            return;
        }

        if (tab.OutputPane.FilePath is { } outputPath)
        {
            settings.OutputFiles[tab.FilePath] = outputPath;
        }
        else
        {
            settings.OutputFiles.Remove(tab.FilePath);
        }
    }

    /// <summary>Shows the output file that the stylesheet had last time.</summary>
    private void LoadOutputFile(StylesheetTab tab)
    {
        string? path = settings.OutputFiles.GetValueOrDefault(tab.FilePath!);
        if (!TryLoad(tab.OutputPane, path))
        {
            // The next run creates the file again.
            tab.OutputPane.Load("", path);
        }
    }

    /// <summary>Opens the stylesheets from last time, or the example when there are none.</summary>
    private void OpenLastStylesheets()
    {
        foreach (string path in settings.LastStylesheets)
        {
            StylesheetTab tab = AddTab();
            if (TryLoad(tab.StylesheetPane, path))
            {
                LoadOutputFile(tab);
            }
            else
            {
                RemoveTab(tab);
            }
        }

        if (tabs.Count == 0)
        {
            AddTab().StylesheetPane.Load(EmbeddedFile.ReadText("example.xsl"));
        }

        TabList.SelectedItem = tabs.FirstOrDefault(tab => tab.FilePath == settings.SelectedStylesheet) ?? tabs[0];
    }

    private void RemoveTab(StylesheetTab tab)
    {
        tabs.Remove(tab);
        StylesheetPanes.Children.Remove(tab.StylesheetPane);
        OutputPanes.Children.Remove(tab.OutputPane);
    }

    private void OpenNewTab()
    {
        StylesheetTab tab = AddTab();
        tab.StylesheetPane.Load(EmbeddedFile.ReadText("new.xsl"));
        TabList.SelectedItem = tab;
    }

    private StylesheetTab? FindTab(string path) =>
        tabs.FirstOrDefault(tab => path.Equals(tab.FilePath, StringComparison.OrdinalIgnoreCase));

    /// <returns>Whether something is used at the offset that is defined elsewhere.</returns>
    private bool GoToDefinition(DocumentPane pane, int offset)
    {
        if (DefinitionFinder.ReferenceAt(pane.Text, offset) is not { } reference)
        {
            return false;
        }

        var finder = new DefinitionFinder(ReadStylesheet, tabs.Select(tab => tab.FilePath).OfType<string>().ToList());
        if (finder.Find(pane.Text, pane.FilePath, reference) is { } definition)
        {
            _ = ShowDefinitionAsync(pane, definition);
        }
        else
        {
            ShowStatus($"Not found: {reference.Name}", isFailure: true);
        }

        return true;
    }

    private async Task ShowDefinitionAsync(DocumentPane pane, Definition definition)
    {
        if (definition.FilePath is { } path && definition.FilePath != pane.FilePath)
        {
            await OpenStylesheetAsync(path);
            if (FindTab(path) != CurrentTab)
            {
                return;
            }

            pane = CurrentTab.StylesheetPane;
        }

        // Later, because a pane that has just become visible cannot scroll yet.
        Dispatcher.UIThread.Post(() => pane.GoTo(definition.Offset), DispatcherPriority.Background);
    }

    /// <summary>Open stylesheets as they are in the editor, with the changes that are not saved.</summary>
    private string? ReadStylesheet(string path)
    {
        if (FindTab(path) is { } tab)
        {
            return tab.StylesheetPane.Text;
        }

        try
        {
            return XmlTextFile.Read(path);
        }
        catch (Exception exception) when (XmlTextFile.IsFileProblem(exception))
        {
            return null;
        }
    }

    private async Task OpenStylesheetAsync(string path)
    {
        StylesheetTab? openTab = FindTab(path);
        if (openTab is not null)
        {
            TabList.SelectedItem = openTab;
            return;
        }

        bool usesCurrentTab = CurrentTab.IsUntouched;
        StylesheetTab tab = usesCurrentTab ? CurrentTab : AddTab();
        if (await tab.StylesheetPane.LoadFileAsync(path))
        {
            tab.LastResult = null;
            LoadOutputFile(tab);
            TabList.SelectedItem = tab;
            ShowCurrentTab();
        }
        else if (!usesCurrentTab)
        {
            RemoveTab(tab);
        }
    }

    private async Task CloseTabAsync(StylesheetTab tab)
    {
        if (!await ConfirmLosingChangesAsync(tab))
        {
            return;
        }

        if (tabs.Count == 1)
        {
            OpenNewTab();
        }
        else if (tab == CurrentTab)
        {
            int index = tabs.IndexOf(tab);
            TabList.SelectedItem = tabs[index == tabs.Count - 1 ? index - 1 : index + 1];
        }

        RemoveTab(tab);
    }

    /// <returns>Whether the tab may be closed.</returns>
    private async Task<bool> ConfirmLosingChangesAsync(StylesheetTab tab)
    {
        if (tab.HasUnsavedChanges || tab.OutputPane.HasUnsavedChanges)
        {
            // Show what the question is about.
            TabList.SelectedItem = tab;
        }

        return await tab.StylesheetPane.ConfirmLosingChangesAsync() && await tab.OutputPane.ConfirmLosingChangesAsync();
    }

    /// <summary>
    /// Saves the active pane, and also the stylesheet and the input when they were changed:
    /// it is easy to miss that the last click was somewhere else.
    /// </summary>
    private async Task SaveAsync()
    {
        List<DocumentPane> panes = new[] { CurrentTab.StylesheetPane, XmlInputPane, ActivePane }
            .Distinct()
            .Where(pane => pane.HasUnsavedChanges && (pane.FilePath is not null || pane == ActivePane))
            .ToList();
        if (panes.Count == 0)
        {
            // Nothing to save, or something without a file, for which this asks.
            panes.Add(CurrentTab.HasUnsavedChanges ? CurrentTab.StylesheetPane : ActivePane);
        }

        bool isSaved = true;
        foreach (DocumentPane pane in panes)
        {
            isSaved &= await pane.SaveAsync();
        }

        ShowSaved(isSaved);
    }

    private void ShowSaved(bool isSaved)
    {
        if (isSaved)
        {
            ShowStatus("Saved");
        }
    }

    private void SelectNextTab(int step) =>
        TabList.SelectedIndex = (TabList.SelectedIndex + step + tabs.Count) % tabs.Count;

    private void ShowCurrentTab()
    {
        foreach (StylesheetTab tab in tabs)
        {
            tab.StylesheetPane.IsVisible = tab == CurrentTab;
            tab.OutputPane.IsVisible = tab == CurrentTab;
        }

        ActivateStylesheet();
        UpdateParameters();
        ParameterList.ItemsSource = CurrentTab.ParameterRows;
        NoParametersText.IsVisible = CurrentTab.ParameterRows.Count == 0;
        ShowResult(CurrentTab);
        OnDocumentChanged(this, EventArgs.Empty);
        _ = ShowRepositoryAsync();
    }

    private void SetUpGit()
    {
        GitChanges.SaveFiles = SaveFilesInAsync;
        GitChanges.ReloadFiles = async folder =>
        {
            foreach (DocumentPane pane in PanesWithFilesIn(folder))
            {
                await pane.ReloadAsync();
            }
        };
        GitChanges.SummaryChanged += (_, _) =>
        {
            BranchButton.IsVisible = GitChanges.Summary is not null;
            BranchText.Text = GitChanges.Summary;
        };
        // Other programs may have changed something in the meantime.
        Activated += async (_, _) => await GitChanges.RefreshAsync();
    }

    private Task ShowRepositoryAsync() =>
        GitChanges.ShowRepositoryOfAsync(CurrentTab.FilePath ?? XmlInputPane.FilePath);

    private async Task<bool> SaveFilesInAsync(string folder)
    {
        foreach (DocumentPane pane in PanesWithFilesIn(folder).Where(pane => pane.HasUnsavedChanges))
        {
            if (!await pane.SaveAsync())
            {
                return false;
            }
        }

        return true;
    }

    private List<DocumentPane> PanesWithFilesIn(string folder) =>
        AllPanes
            .Where(pane =>
                pane.FilePath is not null
                && Path.GetRelativePath(folder, pane.FilePath) is var relativePath
                && !Path.IsPathRooted(relativePath)
                && relativePath.Split(Path.DirectorySeparatorChar)[0] != ".."
            )
            .ToList();

    private void ShowCaret()
    {
        var (line, column) = ActivePane.CaretPosition;
        CaretText.Text = $"Line {line}, column {column}";
        EncodingText.Text = ActivePane.EncodingName;
    }

    private void ApplyTheme() =>
        Application.Current!.RequestedThemeVariant = settings.Theme switch
        {
            "Light" => ThemeVariant.Light,
            "Dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };

    /// <summary>The button shows the theme that a click changes to.</summary>
    private void UpdateThemeButton()
    {
        bool isDark = ActualThemeVariant == ThemeVariant.Dark;
        ThemeIcon.Data = (Geometry)this.FindResource(isDark ? "SunIcon" : "MoonIcon")!;
        ToolTip.SetTip(ThemeButton, isDark ? "Light theme" : "Dark theme");
    }

    private void ApplyEditorSettings()
    {
        ShowBlocksButton.Classes.Set("on", settings.ShowBlocks);
        foreach (DocumentPane pane in AllPanes)
        {
            pane.ApplySettings(settings);
        }
    }

    /// <summary>Everything that can be changed in the settings window.</summary>
    private void ApplySettings()
    {
        ApplyTheme();
        ApplyEditorSettings();
        RunWhileTypingButton.IsChecked = settings.RunWhileTyping;
        ShowRunWhileTyping();
    }

    private void SaveSettings()
    {
        settings.LastStylesheets = tabs.Select(tab => tab.FilePath).OfType<string>().ToList();
        settings.SelectedStylesheet = CurrentTab.FilePath;
        settings.LastInput = XmlInputPane.FilePath;
        settings.Layout = Workspace.CurrentLayout;
        settings.IsWindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            settings.WindowWidth = Width;
            settings.WindowHeight = Height;
        }

        settings.Save();
    }

    protected override async void OnClosing(WindowClosingEventArgs eventArguments)
    {
        base.OnClosing(eventArguments);
        if (closeConfirmed || !AllPanes.Any(pane => pane.HasUnsavedChanges))
        {
            SaveSettings();
            return;
        }

        // The window has to stay open while the questions are shown.
        eventArguments.Cancel = true;
        foreach (StylesheetTab tab in tabs.ToList())
        {
            if (!await ConfirmLosingChangesAsync(tab))
            {
                return;
            }
        }

        if (await XmlInputPane.ConfirmLosingChangesAsync())
        {
            closeConfirmed = true;
            Close();
        }
    }

    protected override void OnClosed(EventArgs eventArguments)
    {
        typingPauseTimer.Stop();
        runAgain = false;
        runningTransformation?.Cancel();
        parameterTimer.Stop();
        runningXPath?.Cancel();
        workerClient.Dispose();
        xpathWorkerClient.Dispose();
        base.OnClosed(eventArguments);
    }

    /// <param name="writesOutputFile">Not while typing, when the output is only a preview.</param>
    private async Task RunAsync(bool writesOutputFile)
    {
        writeOutputFile |= writesOutputFile;
        if (runningTransformation is not null)
        {
            runAgain = true;
            return;
        }

        do
        {
            runAgain = false;
            await RunOnceAsync();
        } while (runAgain);
    }

    private async Task RunOnceAsync()
    {
        using var cancellation = new CancellationTokenSource();
        runningTransformation = cancellation;
        StylesheetTab tab = CurrentTab;
        bool writesOutputFile = writeOutputFile;
        writeOutputFile = false;
        ShowStatus("Running…");
        ShowStopButtonAfterDelay(cancellation);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            TransformRequest request = CreateRequest(tab);
            TransformResult result = await workerClient.TransformAsync(request, cancellation.Token);
            tab.LastResult = result;
            tab.LastDuration = stopwatch.ElapsedMilliseconds;
            tab.LastRequest = request;
            if (result.Output is not null)
            {
                tab.OutputPane.ShowGeneratedText(result.Output);
            }

            tab.StylesheetPane.MarkErrorLines(ErrorLines(result, MessageSource.Stylesheet));
            if (tab == CurrentTab)
            {
                ShowResult(tab);
                if (result.Output is null && !RunsWhileTyping)
                {
                    MessagesTab.IsSelected = true;
                }
            }

            if (writesOutputFile && result.Output is not null && tab.OutputPane.FilePath is not null)
            {
                await tab.OutputPane.SaveAsync();
            }
        }
        catch (OperationCanceledException)
        {
            ShowStatus("Stopped");
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            ShowStatus($"Could not start: {exception.Message}", isFailure: true);
        }
        finally
        {
            runningTransformation = null;
            ShowRunButton(isRunning: false);
        }
    }

    private TransformRequest CreateRequest(StylesheetTab tab) =>
        new(
            tab.StylesheetPane.Text,
            tab.FilePath,
            XmlInputPane.Text,
            XmlInputPane.FilePath,
            tab.ParameterRows
                .Where(row => !string.IsNullOrEmpty(row.Value))
                .ToDictionary(row => row.Parameter.Name, row => row.Value)
        );

    // Most runs are so short that the button would only flicker.
    private async void ShowStopButtonAfterDelay(CancellationTokenSource run)
    {
        await Task.Delay(300);
        if (runningTransformation == run)
        {
            ShowRunButton(isRunning: true);
        }
    }

    private void ShowRunButton(bool isRunning)
    {
        RunText.Text = isRunning ? "Stop" : "Run";
        RunIconPath.Data = (Geometry)this.FindResource(isRunning ? "StopIcon" : "RunIcon")!;
        ToolTip.SetTip(RunButton, isRunning ? "Shift+F5" : "F5");
    }

    private void ShowResult(StylesheetTab tab)
    {
        IReadOnlyList<TransformMessage> messages = tab.LastResult?.Messages ?? [];
        MessageList.ItemsSource = messages.Select(message => new MessageRow(message)).ToList();
        NoMessagesText.IsVisible = messages.Count == 0;
        XmlInputPane.MarkErrorLines(tab.LastResult is null ? [] : ErrorLines(tab.LastResult, MessageSource.Input));

        bool hasFailed = tab.LastResult is { Output: null };
        tab.OutputPane.Note = hasFailed && tab.OutputPane.Text.Length > 0 ? "from the last successful run" : null;
        string status =
            tab.LastResult is null ? "Not run yet"
            : hasFailed ? "Failed"
            : $"Done in {tab.LastDuration} ms";
        ShowStatus(status, hasFailed);
    }

    private static IEnumerable<int> ErrorLines(TransformResult result, MessageSource source) =>
        result
            .Messages.Where(message => message.Severity == MessageSeverity.Error && message.Source == source)
            .Select(message => message.Line);

    private void UpdateParameters()
    {
        StylesheetTab tab = CurrentTab;
        // While the stylesheet is not well-formed, the parameters from before stay.
        if (
            StylesheetInspector.FindParameters(tab.StylesheetPane.Text) is not { } parameters
            || parameters.SequenceEqual(tab.ParameterRows.Select(row => row.Parameter))
        )
        {
            return;
        }

        Dictionary<string, string> values = tab.ParameterRows.ToDictionary(
            row => row.Parameter.Name,
            row => row.Value
        );
        tab.ParameterRows = parameters
            .DistinctBy(parameter => parameter.Name)
            .Select(parameter => new ParameterRow(parameter, values.GetValueOrDefault(parameter.Name, "")))
            .ToList();
        ParameterList.ItemsSource = tab.ParameterRows;
        NoParametersText.IsVisible = tab.ParameterRows.Count == 0;
    }

    private async Task EvaluateXPathAsync()
    {
        if (string.IsNullOrWhiteSpace(XPathBox.Text))
        {
            return;
        }

        runningXPath?.Cancel();
        using var cancellation = new CancellationTokenSource();
        runningXPath = cancellation;
        XPathStatusText.Text = "Running…";
        try
        {
            string input = XmlInputPane.Text;
            string stylesheet = CurrentTab.StylesheetPane.Text;
            XPathResult result = await xpathWorkerClient.EvaluateAsync(
                new XPathRequest(
                    XPathBox.Text,
                    input,
                    XmlInputPane.FilePath,
                    StylesheetInspector.FindNamespaces(stylesheet, input),
                    StylesheetInspector.FindXPathDefaultNamespace(stylesheet)
                ),
                cancellation.Token
            );
            XPathResultList.ItemsSource = result.Items;
            XPathStatusText.Text = result.Error ?? (result.ItemCount == 1 ? "1 result" : $"{result.ItemCount} results");
            ToolTip.SetTip(XPathStatusText, result.Error);
        }
        catch (OperationCanceledException)
        {
            // When a newer expression took over, its own status stays.
            if (runningXPath == cancellation)
            {
                XPathStatusText.Text = "Stopped";
            }
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            XPathStatusText.Text = $"Could not start: {exception.Message}";
        }
        finally
        {
            if (runningXPath == cancellation)
            {
                runningXPath = null;
            }
        }
    }

    private void ChangeTextSize(double change)
    {
        settings.FontSize = Math.Clamp(settings.FontSize + change, UserSettings.SmallestFontSize, UserSettings.LargestFontSize);
        ApplyEditorSettings();
    }

    /// <summary>The badge changes its color when something failed.</summary>
    private void ShowStatus(string text, bool isFailure = false)
    {
        StatusText.Text = text;
        // Bound instead of set, so that the colors follow a change of the theme.
        StatusBadge[!Border.BackgroundProperty] = new DynamicResourceExtension(
            isFailure ? "FailureBrush" : "AccentBrush"
        );
        StatusBadge[!TextElement.ForegroundProperty] = new DynamicResourceExtension(
            isFailure ? "OnFailureBrush" : "OnAccentBrush"
        );
    }

    private void ShowRunWhileTyping() => RunWhileTypingButton.Content = RunsWhileTyping ? "Live on" : "Live off";

    private void Stop()
    {
        runAgain = false;
        writeOutputFile = false;
        typingPauseTimer.Stop();
        runningTransformation?.Cancel();
        runningXPath?.Cancel();
    }

    private void GoToSelectedMessage()
    {
        if (MessageList.SelectedItem is not MessageRow { Message: { Line: > 0 } message })
        {
            return;
        }

        DocumentPane? pane = message.Source switch
        {
            MessageSource.Stylesheet => CurrentTab.StylesheetPane,
            MessageSource.Input => XmlInputPane,
            _ => null,
        };
        pane?.GoTo(message.Line, message.Column);
    }

    private void OnDocumentChanged(object? sender, EventArgs eventArguments)
    {
        typingPauseTimer.Stop();
        if (RunsWhileTyping)
        {
            typingPauseTimer.Start();
        }
    }

    private void OnShortcutKeyDown(object? sender, KeyEventArgs eventArguments)
    {
        KeyModifiers commandKey = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        Action? action = (eventArguments.Key, eventArguments.KeyModifiers) switch
        {
            (Key.F5, KeyModifiers.None) => async () => await RunAsync(writesOutputFile: true),
            (Key.F5, KeyModifiers.Shift) => Stop,
            // On some keyboards + needs Shift.
            (Key.OemPlus or Key.Add, var modifiers) when (modifiers & ~KeyModifiers.Shift) == commandKey => () =>
                ChangeTextSize(1),
            (Key.OemMinus or Key.Subtract, var modifiers) when modifiers == commandKey => () => ChangeTextSize(-1),
            (Key.N, var modifiers) when modifiers == commandKey => OpenNewTab,
            (Key.W, var modifiers) when modifiers == commandKey => async () => await CloseTabAsync(CurrentTab),
            (Key.Tab, KeyModifiers.Control) => () => SelectNextTab(1),
            (Key.Tab, KeyModifiers.Control | KeyModifiers.Shift) => () => SelectNextTab(-1),
            (Key.OemComma, var modifiers) when modifiers == commandKey => async () => await ShowSettingsAsync(),
            (Key.B, var modifiers) when modifiers == commandKey => ToggleBlocks,
            (Key.L, var modifiers) when modifiers == commandKey => () =>
                Workspace.CurrentLayout = LayoutTemplates.After(Workspace.CurrentLayout),
            (Key.F, var modifiers) when modifiers == commandKey => () => ActivePane.ShowFind(),
            (Key.H, var modifiers) when modifiers == commandKey => () => ActivePane.ShowFind(withReplace: true),
            (Key.G, var modifiers) when modifiers == commandKey => ActivePane.ShowGoToLine,
            (Key.F12, KeyModifiers.None) => ActivePane.GoToDefinition,
            (Key.M, var modifiers) when modifiers == commandKey => ActivePane.GoToMatchingTag,
            (Key.K, var modifiers) when modifiers == commandKey => ActivePane.ToggleComment,
            (Key.F, var modifiers) when modifiers == (commandKey | KeyModifiers.Shift) => ActivePane.Format,
            (Key.O, var modifiers) when modifiers == commandKey => async () => await ActivePane.OpenAsync(),
            (Key.S, var modifiers) when modifiers == commandKey => async () => await SaveAsync(),
            (Key.S, var modifiers) when modifiers == (commandKey | KeyModifiers.Shift) => async () =>
                ShowSaved(await ActivePane.SaveAsync(askForPath: true)),
            _ => null,
        };
        if (action is not null)
        {
            eventArguments.Handled = true;
            action();
        }
    }

    private async void OnRunClick(object? sender, RoutedEventArgs eventArguments)
    {
        if (runningTransformation is not null)
        {
            Stop();
        }
        else
        {
            await RunAsync(writesOutputFile: true);
        }
    }

    private void OnRunWhileTypingChanged(object? sender, RoutedEventArgs eventArguments)
    {
        settings.RunWhileTyping = RunsWhileTyping;
        ShowRunWhileTyping();
        OnDocumentChanged(sender, eventArguments);
    }

    private void OnTabSelectionChanged(object? sender, SelectionChangedEventArgs eventArguments)
    {
        // Nothing is selected for a moment while a tab is being removed.
        if (TabList.SelectedItem is not null)
        {
            ShowCurrentTab();
        }
    }

    private async void OnTabPointerReleased(object? sender, PointerReleasedEventArgs eventArguments)
    {
        if (eventArguments.InitialPressMouseButton == MouseButton.Middle)
        {
            await CloseTabAsync((StylesheetTab)((Control)sender!).DataContext!);
        }
        else if (eventArguments.InitialPressMouseButton == MouseButton.Left)
        {
            // Also when the tab was already selected.
            ActivateStylesheet();
        }
    }

    private async void OnCloseTabClick(object? sender, RoutedEventArgs eventArguments) =>
        await CloseTabAsync((StylesheetTab)((Control)sender!).DataContext!);

    private void FillLayoutMenu()
    {
        var menu = (MenuFlyout)LayoutButton.Flyout!;
        foreach (var (name, layout) in LayoutTemplates.All)
        {
            var icon = new Avalonia.Controls.Shapes.Path { Data = LayoutIcon.Create(layout) };
            icon.Classes.Add("icon");
            var item = new MenuItem { Header = name, Icon = icon };
            item.Click += (_, _) => Workspace.CurrentLayout = layout;
            menu.Opening += (_, _) => item.Classes.Set("current", layout.IsArrangedLike(Workspace.CurrentLayout));
            menu.Items.Add(item);
        }
    }

    private void OnNewClick(object? sender, RoutedEventArgs eventArguments) => OpenNewTab();

    private async void OnOpenClick(object? sender, RoutedEventArgs eventArguments) =>
        await ActivePane.OpenAsync();

    private async void OnSaveClick(object? sender, RoutedEventArgs eventArguments) => await SaveAsync();

    private void OnFindClick(object? sender, RoutedEventArgs eventArguments) => ActivePane.ShowFind();

    private void OnFormatClick(object? sender, RoutedEventArgs eventArguments)
    {
        ActivePane.Format();
        ActivePane.FocusEditor();
    }

    private void OnCommentClick(object? sender, RoutedEventArgs eventArguments)
    {
        ActivePane.ToggleComment();
        ActivePane.FocusEditor();
    }

    private void OnMoreClick(object? sender, RoutedEventArgs eventArguments) =>
        ActivePane.ShowMoreMenu((Control)sender!);

    private void OnParametersClick(object? sender, RoutedEventArgs eventArguments) => ParametersTab.IsSelected = true;

    private void OnXPathClick(object? sender, RoutedEventArgs eventArguments)
    {
        XPathTab.IsSelected = true;
        // The box appears only after the tab has been laid out.
        Dispatcher.UIThread.Post(() => XPathBox.Focus(), DispatcherPriority.Background);
    }

    private void OnGitClick(object? sender, RoutedEventArgs eventArguments) => GitTab.IsSelected = true;

    private void OnMessageTapped(object? sender, TappedEventArgs eventArguments) => GoToSelectedMessage();

    private void OnMessageKeyDown(object? sender, KeyEventArgs eventArguments)
    {
        if (eventArguments.Key == Key.Enter)
        {
            GoToSelectedMessage();
        }
    }

    private void OnParameterValueChanged(object? sender, TextChangedEventArgs eventArguments) =>
        OnDocumentChanged(sender, eventArguments);

    private async void OnXPathKeyDown(object? sender, KeyEventArgs eventArguments)
    {
        if (eventArguments.Key == Key.Enter)
        {
            eventArguments.Handled = true;
            await EvaluateXPathAsync();
        }
    }

    private void OnWheelChanged(object? sender, PointerWheelEventArgs eventArguments)
    {
        if (eventArguments.KeyModifiers == KeyModifiers.Control && eventArguments.Delta.Y != 0)
        {
            ChangeTextSize(Math.Sign(eventArguments.Delta.Y));
            eventArguments.Handled = true;
        }
    }

    private async void OnSettingsClick(object? sender, RoutedEventArgs eventArguments) => await ShowSettingsAsync();

    private Task ShowSettingsAsync() => new SettingsWindow(settings, ApplySettings).ShowDialog(this);

    private void OnThemeButtonClick(object? sender, RoutedEventArgs eventArguments)
    {
        settings.Theme = ActualThemeVariant == ThemeVariant.Dark ? "Light" : "Dark";
        ApplyTheme();
    }

    private void OnShowBlocksClick(object? sender, RoutedEventArgs eventArguments) => ToggleBlocks();

    private void ToggleBlocks()
    {
        settings.ShowBlocks = !settings.ShowBlocks;
        ApplyEditorSettings();
    }
}
