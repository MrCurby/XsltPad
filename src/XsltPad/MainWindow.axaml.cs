using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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
        RunWhileTypingBox.IsCheckedChanged += OnDocumentChanged;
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
        StatusText.Text = "Running…";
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
            StatusText.Text = "Stopped";
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            StatusText.Text = $"Could not start: {exception.Message}";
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
        if (result.Output is null)
        {
            StatusText.Text = "Failed";
            OutputPane.Note = OutputPane.Text.Length > 0 ? "from the last successful run" : null;
            return;
        }

        StatusText.Text = $"Done in {milliseconds} ms";
        OutputPane.Note = null;
        // Setting the text scrolls to the top, so it is left alone when nothing changed.
        if (OutputPane.Text != result.Output)
        {
            OutputPane.Load(result.Output);
        }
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
        if (RunWhileTypingBox.IsChecked == true)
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
