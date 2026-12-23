using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Threading;
using XsltPad.Transformation;

namespace XsltPad;

public partial class MainWindow : Window
{
    private readonly TransformWorkerClient workerClient = new();
    private readonly DispatcherTimer typingPauseTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CancellationTokenSource? runningTransformation;
    private bool runAgain;
    private bool closeConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        StylesheetPane.Load(EmbeddedFile.ReadText("example.xsl"));
        XmlInputPane.Load(EmbeddedFile.ReadText("example.xml"));

        StylesheetPane.TextChanged += OnDocumentChanged;
        XmlInputPane.TextChanged += OnDocumentChanged;
        RunWhileTypingSwitch.IsCheckedChanged += OnDocumentChanged;
        typingPauseTimer.Tick += async (_, _) =>
        {
            typingPauseTimer.Stop();
            await RunAsync();
        };
        // Before the editors see the keys.
        AddHandler(KeyDownEvent, OnShortcutKeyDown, RoutingStrategies.Tunnel);
        Opened += async (_, _) =>
        {
            StylesheetPane.GoTo(1, 1);
            await RunAsync();
        };
    }

    protected override async void OnClosing(WindowClosingEventArgs eventArguments)
    {
        base.OnClosing(eventArguments);
        if (closeConfirmed || !(StylesheetPane.HasUnsavedChanges || XmlInputPane.HasUnsavedChanges))
        {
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
        workerClient.Dispose();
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
                XmlInputPane.FilePath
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
        if (result.Output is null)
        {
            ShowStatus("Failed", "ErrorBrush");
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

    private async void OnShortcutKeyDown(object? sender, KeyEventArgs eventArguments)
    {
        KeyModifiers commandKey = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        DocumentPane focusedPane =
            XmlInputPane.IsKeyboardFocusWithin ? XmlInputPane
            : OutputPane.IsKeyboardFocusWithin ? OutputPane
            : StylesheetPane;

        Func<Task>? action = (eventArguments.Key, eventArguments.KeyModifiers) switch
        {
            (Key.F5, KeyModifiers.None) => RunAsync,
            (Key.F5, KeyModifiers.Shift) => () =>
            {
                Stop();
                return Task.CompletedTask;
            },
            (Key.O, var modifiers) when modifiers == commandKey => focusedPane.OpenAsync,
            (Key.S, var modifiers) when modifiers == commandKey => () => focusedPane.SaveAsync(),
            (Key.S, var modifiers) when modifiers == (commandKey | KeyModifiers.Shift) => () =>
                focusedPane.SaveAsync(askForPath: true),
            _ => null,
        };
        if (action is not null)
        {
            eventArguments.Handled = true;
            await action();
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
}
