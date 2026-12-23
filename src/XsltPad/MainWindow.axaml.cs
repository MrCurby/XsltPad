using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using XsltPad.Transformation;

namespace XsltPad;

public partial class MainWindow : Window
{
    private const double SmallestTextSize = 8;
    private const double LargestTextSize = 40;

    private readonly UserSettings settings = UserSettings.Load();
    private readonly TransformWorkerClient workerClient = new();

    // Separate, so that trying an XPath does not have to wait for a running stylesheet.
    private readonly TransformWorkerClient xpathWorkerClient = new();
    private readonly DispatcherTimer parameterTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private List<ParameterRow> parameterRows = [];
    private CancellationTokenSource? runningXPath;
    private readonly DispatcherTimer typingPauseTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CancellationTokenSource? runningTransformation;
    private bool runAgain;
    private bool closeConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        LoadDocument(StylesheetPane, settings.LastStylesheet, "example.xsl");
        LoadDocument(XmlInputPane, settings.LastInput, "example.xml");
        StylesheetPane.InputDocument = () => XmlInputPane.Text;
        StylesheetPane.RecentFiles = settings.RecentStylesheets;
        XmlInputPane.RecentFiles = settings.RecentInputs;
        ActualThemeVariantChanged += (_, _) => UpdateThemeButton();
        ApplySettings();
        UpdateThemeButton();
        UpdateParameters();

        StylesheetPane.TextChanged += OnDocumentChanged;
        StylesheetPane.TextChanged += (_, _) =>
        {
            parameterTimer.Stop();
            parameterTimer.Start();
        };
        XmlInputPane.TextChanged += OnDocumentChanged;
        RunWhileTypingSwitch.IsCheckedChanged += OnDocumentChanged;
        foreach (DocumentPane pane in new[] { StylesheetPane, XmlInputPane })
        {
            pane.ActionFailed += (_, text) => ShowStatus(text, "ErrorBrush");
            pane.FilePathChanged += (_, _) => UserSettings.AddRecentFile(pane.RecentFiles, pane.FilePath!);
        }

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
            StylesheetPane.GoTo(1, 1);
            await RunAsync();
        };
    }

    /// <summary>Opens the file from last time, or the example when there is none.</summary>
    private static void LoadDocument(DocumentPane pane, string? path, string exampleName)
    {
        try
        {
            if (File.Exists(path))
            {
                pane.Load(XmlTextFile.Read(path), path);
                return;
            }
        }
        catch (Exception exception) when (XmlTextFile.IsFileProblem(exception))
        {
            // Not readable any more: show the example.
        }

        pane.Load(EmbeddedFile.ReadText(exampleName));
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

    private void ApplyTextSettings()
    {
        foreach (DocumentPane pane in new[] { StylesheetPane, XmlInputPane, OutputPane })
        {
            pane.TextSize = settings.FontSize;
            pane.WordWrap = settings.WordWrap;
        }
    }

    private void ApplySettings()
    {
        ApplyTheme();
        ApplyTextSettings();
        RunWhileTypingSwitch.IsChecked = settings.RunWhileTyping;
        Width = settings.WindowWidth;
        Height = settings.WindowHeight;
        WindowState = settings.IsWindowMaximized ? WindowState.Maximized : WindowState.Normal;
    }

    private void SaveSettings()
    {
        settings.RunWhileTyping = RunWhileTypingSwitch.IsChecked == true;
        settings.LastStylesheet = StylesheetPane.FilePath;
        settings.LastInput = XmlInputPane.FilePath;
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
        if (closeConfirmed || !(StylesheetPane.HasUnsavedChanges || XmlInputPane.HasUnsavedChanges))
        {
            SaveSettings();
            return;
        }

        // The window has to stay open while the questions are shown.
        eventArguments.Cancel = true;
        if (await StylesheetPane.ConfirmLosingChangesAsync() && await XmlInputPane.ConfirmLosingChangesAsync())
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
        StopButton.IsEnabled = true;
        ShowStatus("Running…", "WarningBrush");
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var request = new TransformRequest(
                StylesheetPane.Text,
                StylesheetPane.FilePath,
                XmlInputPane.Text,
                XmlInputPane.FilePath,
                parameterRows
                    .Where(row => !string.IsNullOrEmpty(row.Value))
                    .ToDictionary(row => row.Parameter.Name, row => row.Value)
            );
            TransformResult result = await workerClient.TransformAsync(request, cancellation.Token);
            ShowResult(result, stopwatch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            ShowStatus("Stopped", "SecondaryTextBrush");
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            ShowStatus($"Could not start: {exception.Message}", "ErrorBrush");
        }
        finally
        {
            runningTransformation = null;
            StopButton.IsEnabled = false;
        }
    }

    private void ShowResult(TransformResult result, long milliseconds)
    {
        MessageList.ItemsSource = result.Messages.Select(message => new MessageRow(message)).ToList();
        NoMessagesText.IsVisible = result.Messages.Count == 0;
        StylesheetPane.MarkErrorLines(ErrorLines(result, MessageSource.Stylesheet));
        XmlInputPane.MarkErrorLines(ErrorLines(result, MessageSource.Input));
        if (result.Output is null)
        {
            ShowStatus("Failed", "ErrorBrush");
            if (RunWhileTypingSwitch.IsChecked != true)
            {
                MessagesTab.IsSelected = true;
            }

            OutputPane.Note = OutputPane.Text.Length > 0 ? "from the last successful run" : null;
            return;
        }

        ShowStatus($"Done in {milliseconds} ms", "SuccessBrush");
        OutputPane.Note = null;
        // Setting the text scrolls to the top, so it is left alone when nothing changed.
        if (OutputPane.Text != result.Output)
        {
            OutputPane.Load(result.Output);
        }
    }

    private static IEnumerable<int> ErrorLines(TransformResult result, MessageSource source) =>
        result
            .Messages.Where(message => message.Severity == MessageSeverity.Error && message.Source == source)
            .Select(message => message.Line);

    private void UpdateParameters()
    {
        // While the stylesheet is not well-formed, the parameters from before stay.
        if (
            StylesheetInspector.FindParameters(StylesheetPane.Text) is not { } parameters
            || parameters.SequenceEqual(parameterRows.Select(row => row.Parameter))
        )
        {
            return;
        }

        Dictionary<string, string> values = parameterRows
            .DistinctBy(row => row.Parameter.Name)
            .ToDictionary(row => row.Parameter.Name, row => row.Value);
        parameterRows = parameters
            .DistinctBy(parameter => parameter.Name)
            .Select(parameter => new ParameterRow(parameter, values.GetValueOrDefault(parameter.Name, "")))
            .ToList();
        ParameterList.ItemsSource = parameterRows;
        NoParametersText.IsVisible = parameterRows.Count == 0;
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
            string stylesheet = StylesheetPane.Text;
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
        settings.FontSize = Math.Clamp(settings.FontSize + change, SmallestTextSize, LargestTextSize);
        ApplyTextSettings();
    }

    private void ShowStatus(string text, string dotBrushName)
    {
        StatusText.Text = text;
        // Bound instead of set, so that the color follows a change of the theme.
        StatusDot[!Shape.FillProperty] = new DynamicResourceExtension(dotBrushName);
    }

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
            MessageSource.Stylesheet => StylesheetPane,
            MessageSource.Input => XmlInputPane,
            _ => null,
        };
        pane?.GoTo(message.Line, message.Column);
    }

    private void OnDocumentChanged(object? sender, EventArgs eventArguments)
    {
        typingPauseTimer.Stop();
        if (RunWhileTypingSwitch.IsChecked == true)
        {
            typingPauseTimer.Start();
        }
    }

    private void OnShortcutKeyDown(object? sender, KeyEventArgs eventArguments)
    {
        KeyModifiers commandKey = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        DocumentPane focusedPane =
            XmlInputPane.IsKeyboardFocusWithin ? XmlInputPane
            : OutputPane.IsKeyboardFocusWithin ? OutputPane
            : StylesheetPane;

        Action? action = (eventArguments.Key, eventArguments.KeyModifiers) switch
        {
            (Key.F5, KeyModifiers.None) => async () => await RunAsync(),
            (Key.F5, KeyModifiers.Shift) => Stop,
            // On some keyboards + needs Shift.
            (Key.OemPlus or Key.Add, var modifiers) when (modifiers & ~KeyModifiers.Shift) == commandKey => () =>
                ChangeTextSize(1),
            (Key.OemMinus or Key.Subtract, var modifiers) when modifiers == commandKey => () => ChangeTextSize(-1),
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

    private async void OnRunClick(object? sender, RoutedEventArgs eventArguments) => await RunAsync();

    private void OnStopClick(object? sender, RoutedEventArgs eventArguments) => Stop();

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

    private void OnViewMenuOpening(object? sender, EventArgs eventArguments)
    {
        SystemThemeItem.IsChecked = settings.Theme is null;
        LightThemeItem.IsChecked = settings.Theme == "Light";
        DarkThemeItem.IsChecked = settings.Theme == "Dark";
        WordWrapItem.IsChecked = settings.WordWrap;
    }

    private void OnThemeButtonClick(object? sender, RoutedEventArgs eventArguments)
    {
        settings.Theme = ActualThemeVariant == ThemeVariant.Dark ? "Light" : "Dark";
        ApplyTheme();
    }

    private void OnThemeClick(object? sender, RoutedEventArgs eventArguments)
    {
        settings.Theme = (string?)((MenuItem)sender!).Tag;
        ApplyTheme();
    }

    private void OnWordWrapClick(object? sender, RoutedEventArgs eventArguments)
    {
        settings.WordWrap = !settings.WordWrap;
        ApplyTextSettings();
    }

    private void OnLargerTextClick(object? sender, RoutedEventArgs eventArguments) => ChangeTextSize(1);

    private void OnSmallerTextClick(object? sender, RoutedEventArgs eventArguments) => ChangeTextSize(-1);
}
