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
    private DocumentPane focusedPane;
    private CancellationTokenSource? runningXPath;
    private readonly DispatcherTimer typingPauseTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CancellationTokenSource? runningTransformation;
    private bool runAgain;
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
        Workspace.AddArea(WorkspaceArea.Stylesheet, StylesheetArea, StylesheetHandle);
        Workspace.AddArea(WorkspaceArea.Input, InputArea, XmlInputPane.DragHandle);
        Workspace.AddArea(WorkspaceArea.Output, OutputArea, OutputPane.DragHandle);
        Workspace.AddArea(WorkspaceArea.Tools, ToolsArea, ToolsHandle);
        Workspace.CurrentLayout = settings.Layout is { IsComplete: true } layout ? layout : LayoutTemplates.Standard;
        FillLayoutMenu();
        SetUpGit();
        focusedPane = XmlInputPane;
        TabList.ItemsSource = tabs;
        if (!TryLoad(XmlInputPane, settings.LastInput))
        {
            XmlInputPane.Load(EmbeddedFile.ReadText("example.xml"));
        }

        XmlInputPane.RecentFiles = settings.RecentInputs;
        OpenLastStylesheets();
        SetUpPane(XmlInputPane);
        SetUpPane(OutputPane);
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
            await RunAsync();
        };
        AddHandler(PointerWheelChangedEvent, OnWheelChanged, RoutingStrategies.Tunnel);
        // Before the editors see the keys.
        AddHandler(KeyDownEvent, OnShortcutKeyDown, RoutingStrategies.Tunnel);
        Opened += async (_, _) =>
        {
            FitIntoScreen();
            CurrentTab.Pane.GoTo(1, 1);
            await RunAsync();
        };
    }

    // One tab is always open.
    private StylesheetTab CurrentTab => (StylesheetTab)TabList.SelectedItem!;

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

    private void SetUpPane(DocumentPane pane)
    {
        pane.CaretMoved += (_, _) =>
        {
            if (pane == focusedPane)
            {
                ShowCaret();
            }
        };
        pane.GotFocus += (_, _) =>
        {
            focusedPane = pane;
            ShowCaret();
        };
        if (pane.IsReadOnly)
        {
            return;
        }

        pane.TextChanged += OnDocumentChanged;
        pane.ActionFailed += (_, text) => ShowStatus(text, isFailure: true);
        pane.FilePathChanged += async (_, _) =>
        {
            UserSettings.AddRecentFile(pane.RecentFiles, pane.FilePath!);
            await ShowRepositoryAsync();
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
        pane.ApplySettings(settings);
        SetUpPane(pane);
        pane.TextChanged += (_, _) =>
        {
            parameterTimer.Stop();
            parameterTimer.Start();
        };
        StylesheetPanes.Children.Add(pane);
        var tab = new StylesheetTab(pane);
        tabs.Add(tab);
        return tab;
    }

    /// <summary>Opens the stylesheets from last time, or the example when there are none.</summary>
    private void OpenLastStylesheets()
    {
        foreach (string path in settings.LastStylesheets)
        {
            StylesheetTab tab = AddTab();
            if (!TryLoad(tab.Pane, path))
            {
                RemoveTab(tab);
            }
        }

        if (tabs.Count == 0)
        {
            AddTab().Pane.Load(EmbeddedFile.ReadText("example.xsl"));
        }

        TabList.SelectedItem = tabs.FirstOrDefault(tab => tab.FilePath == settings.SelectedStylesheet) ?? tabs[0];
    }

    private void RemoveTab(StylesheetTab tab)
    {
        tabs.Remove(tab);
        StylesheetPanes.Children.Remove(tab.Pane);
    }

    private void OpenNewTab()
    {
        StylesheetTab tab = AddTab();
        tab.Pane.Load(EmbeddedFile.ReadText("new.xsl"));
        TabList.SelectedItem = tab;
    }

    private async Task OpenStylesheetAsync(string path)
    {
        StylesheetTab? openTab = tabs.FirstOrDefault(tab => tab.FilePath == path);
        if (openTab is not null)
        {
            TabList.SelectedItem = openTab;
            return;
        }

        bool usesCurrentTab = CurrentTab.IsUntouched;
        StylesheetTab tab = usesCurrentTab ? CurrentTab : AddTab();
        if (await tab.Pane.LoadFileAsync(path))
        {
            tab.LastResult = null;
            tab.LastOutput = "";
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
        if (tab.HasUnsavedChanges)
        {
            // Show what the question is about.
            TabList.SelectedItem = tab;
        }

        if (!await tab.Pane.ConfirmLosingChangesAsync())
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

    private void SelectNextTab(int step) =>
        TabList.SelectedIndex = (TabList.SelectedIndex + step + tabs.Count) % tabs.Count;

    private void ShowCurrentTab()
    {
        foreach (StylesheetTab tab in tabs)
        {
            tab.Pane.IsVisible = tab == CurrentTab;
        }

        focusedPane = CurrentTab.Pane;
        CurrentTab.Pane.FocusEditor();
        ShowCaret();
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
        tabs.Select(tab => tab.Pane)
            .Append(XmlInputPane)
            .Where(pane =>
                pane.FilePath is not null
                && Path.GetRelativePath(folder, pane.FilePath) is var relativePath
                && !Path.IsPathRooted(relativePath)
                && relativePath.Split(Path.DirectorySeparatorChar)[0] != ".."
            )
            .ToList();

    private void ShowCaret()
    {
        var (line, column) = focusedPane.CaretPosition;
        CaretText.Text = $"Line {line}, column {column}";
        EncodingText.Text = focusedPane.EncodingName;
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
        foreach (DocumentPane pane in tabs.Select(tab => tab.Pane).Append(XmlInputPane).Append(OutputPane))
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
        if (closeConfirmed || !(tabs.Any(tab => tab.HasUnsavedChanges) || XmlInputPane.HasUnsavedChanges))
        {
            SaveSettings();
            return;
        }

        // The window has to stay open while the questions are shown.
        eventArguments.Cancel = true;
        foreach (StylesheetTab tab in tabs.Where(tab => tab.HasUnsavedChanges).ToList())
        {
            TabList.SelectedItem = tab;
            if (!await tab.Pane.ConfirmLosingChangesAsync())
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

    private async Task RunAsync()
    {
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
        ShowStatus("Running…");
        ShowStopButtonAfterDelay(cancellation);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var request = new TransformRequest(
                tab.Pane.Text,
                tab.Pane.FilePath,
                XmlInputPane.Text,
                XmlInputPane.FilePath,
                tab.ParameterRows
                    .Where(row => !string.IsNullOrEmpty(row.Value))
                    .ToDictionary(row => row.Parameter.Name, row => row.Value)
            );
            TransformResult result = await workerClient.TransformAsync(request, cancellation.Token);
            tab.LastResult = result;
            tab.LastDuration = stopwatch.ElapsedMilliseconds;
            tab.LastOutput = result.Output ?? tab.LastOutput;
            tab.Pane.MarkErrorLines(ErrorLines(result, MessageSource.Stylesheet));
            if (tab == CurrentTab)
            {
                ShowResult(tab);
                if (result.Output is null && !RunsWhileTyping)
                {
                    MessagesTab.IsSelected = true;
                }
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
        OutputPane.Note = hasFailed && tab.LastOutput.Length > 0 ? "from the last successful run" : null;
        // Setting the text scrolls to the top, so it is left alone when nothing changed.
        if (OutputPane.Text != tab.LastOutput)
        {
            OutputPane.Load(tab.LastOutput);
        }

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
            StylesheetInspector.FindParameters(tab.Pane.Text) is not { } parameters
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
            string stylesheet = CurrentTab.Pane.Text;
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
            MessageSource.Stylesheet => CurrentTab.Pane,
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
            (Key.F5, KeyModifiers.None) => async () => await RunAsync(),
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
            (Key.G, var modifiers) when modifiers == commandKey => focusedPane.ShowGoToLine,
            (Key.K, var modifiers) when modifiers == commandKey => focusedPane.ToggleComment,
            (Key.F, var modifiers) when modifiers == (commandKey | KeyModifiers.Shift) => focusedPane.Format,
            (Key.O, var modifiers) when modifiers == commandKey => async () => await focusedPane.OpenAsync(),
            (Key.S, var modifiers) when modifiers == commandKey => async () => await focusedPane.SaveAsync(),
            (Key.S, var modifiers) when modifiers == (commandKey | KeyModifiers.Shift) => async () =>
                await focusedPane.SaveAsync(askForPath: true),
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
            await RunAsync();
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
        await CurrentTab.Pane.OpenAsync();

    private async void OnSaveClick(object? sender, RoutedEventArgs eventArguments) =>
        await CurrentTab.Pane.SaveAsync();

    private void OnFindClick(object? sender, RoutedEventArgs eventArguments) => CurrentTab.Pane.ShowFind();

    private void OnFormatClick(object? sender, RoutedEventArgs eventArguments) => CurrentTab.Pane.Format();

    private void OnCommentClick(object? sender, RoutedEventArgs eventArguments)
    {
        CurrentTab.Pane.ToggleComment();
        CurrentTab.Pane.FocusEditor();
    }

    private void OnMoreClick(object? sender, RoutedEventArgs eventArguments) =>
        CurrentTab.Pane.ShowMoreMenu((Control)sender!);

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
