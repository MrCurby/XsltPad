using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace XsltPad.Git;

/// <summary>Shows the changes in the repository of a file, commits them and talks to the server.</summary>
public partial class GitPanel : UserControl
{
    private const int LongestDifference = 200_000;

    private readonly HashSet<string> excludedPaths = [];
    private GitRepository? repository;
    private GitStatus? status;
    private string? filePath;
    private int refreshCount;
    private bool isBusy;

    public GitPanel()
    {
        InitializeComponent();
        DifferenceView.TextArea.TextView.BackgroundRenderers.Add(new DifferenceRenderer());
        DifferenceView.Options.EnableHyperlinks = false;
        DifferenceView.Options.EnableEmailHyperlinks = false;
        // Before the text box makes a new line of it.
        MessageBox.AddHandler(KeyDownEvent, OnMessageKeyDown, RoutingStrategies.Tunnel);
        ContentGrid.SizeChanged += (_, _) => Arrange();
        ShowStatus();
    }

    /// <summary>The branch, or the number of commits to push and pull, may be different now.</summary>
    public event EventHandler? SummaryChanged;

    /// <summary>Saves the open files in the given folder, because Git only sees saved files.</summary>
    /// <returns>Whether all of them are saved.</returns>
    public Func<string, Task<bool>> SaveFiles { get; set; } = _ => Task.FromResult(true);

    /// <summary>Reloads the open files in the given folder, after Git may have changed them.</summary>
    public Func<string, Task> ReloadFiles { get; set; } = _ => Task.CompletedTask;

    /// <summary>Such as "main ↑2 ↓1"; null outside of a repository.</summary>
    public string? Summary =>
        status is null
            ? null
            : (status.Branch ?? "No branch")
                + (status.Ahead > 0 ? $" ↑{status.Ahead}" : "")
                + (status.Behind > 0 ? $" ↓{status.Behind}" : "");

    /// <summary>Shows the repository that contains the file.</summary>
    public async Task ShowRepositoryOfAsync(string? path)
    {
        filePath = path;
        await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        // While an action runs, the state is only half changed; it refreshes at its end.
        if (!isBusy)
        {
            await ReadStatusAsync();
        }
    }

    private async Task ReadStatusAsync()
    {
        int thisRefresh = ++refreshCount;
        GitRepository? foundRepository = null;
        GitStatus? foundStatus = null;
        IReadOnlyList<string> branches = [];
        string problem = "Save the stylesheet in a Git repository to see changes here";
        try
        {
            string? folder = Path.GetDirectoryName(filePath);
            foundRepository = Directory.Exists(folder) ? await GitRepository.FindAsync(folder) : null;
            if (foundRepository is not null)
            {
                foundStatus = await foundRepository.GetStatusAsync();
                branches = await foundRepository.GetBranchesAsync();
            }
        }
        catch (GitException exception)
        {
            problem = exception.Message;
        }

        if (thisRefresh != refreshCount)
        {
            // Overtaken by a newer refresh.
            return;
        }

        if (repository?.Folder != foundRepository?.Folder)
        {
            excludedPaths.Clear();
            ActionText.Text = "";
        }

        repository = foundRepository;
        status = foundStatus;
        NoRepositoryText.Text = problem;
        // Also right for a branch without commits, which is not in the list yet.
        BranchBox.ItemsSource = status?.Branch is { } branch ? branches.Union([branch]).ToList() : branches;
        BranchBox.SelectedItem = status?.Branch;
        ShowStatus();
        SummaryChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowStatus()
    {
        RepositoryPanel.IsVisible = status is not null;
        NoRepositoryText.IsVisible = status is null;
        IReadOnlyList<GitChange> changes = status?.Changes ?? [];
        string? selectedPath = (ChangeList.SelectedItem as GitChangeRow)?.Change.Path;
        List<GitChangeRow> rows = changes
            .Select(change => new GitChangeRow(change, !excludedPaths.Contains(change.Path)))
            .ToList();
        ChangeList.ItemsSource = rows;
        ChangeList.SelectedItem = rows.Find(row => row.Change.Path == selectedPath);
        NoChangesText.IsVisible = rows.Count == 0;
        PullText.Text = status?.Behind > 0 ? $"Pull {status.Behind}" : "Pull";
        PushText.Text = status?.Ahead > 0 ? $"Push {status.Ahead}" : "Push";
        UpdateCommitButtons();
    }

    private IEnumerable<GitChangeRow> Rows => ChangeList.Items.OfType<GitChangeRow>();

    private void UpdateCommitButtons()
    {
        bool canCommit = !string.IsNullOrWhiteSpace(MessageBox.Text) && Rows.Any(row => row.IsIncluded);
        CommitButton.IsEnabled = canCommit;
        CommitAndPushButton.IsEnabled = canCommit;
    }

    /// <summary>Side by side in a wide area, below each other in a tall one.</summary>
    private void Arrange()
    {
        bool isWide = ContentGrid.Bounds.Width > ContentGrid.Bounds.Height * 1.2;
        ContentGrid.ColumnDefinitions = isWide ? new ColumnDefinitions("230,12,*,12,1.4*") : [];
        ContentGrid.RowDefinitions = isWide ? [] : new RowDefinitions("110,10,*,10,1.4*");
        foreach (var (panel, index) in new[] { ((Control)CommitPanel, 0), (ChangesPanel, 2), (DifferencePanel, 4) })
        {
            Grid.SetColumn(panel, isWide ? index : 0);
            Grid.SetRow(panel, isWide ? 0 : index);
        }
    }

    /// <summary>Saves the open files, runs the action, and shows what is different afterwards.</summary>
    private async Task<bool> RunAsync(string progress, string success, Func<GitRepository, GitStatus, Task> action)
    {
        if (isBusy || repository is not { } currentRepository || status is not { } currentStatus)
        {
            return false;
        }

        isBusy = true;
        RepositoryPanel.IsEnabled = false;
        ActionText.Text = progress;
        string result = "";
        string? problem = null;
        try
        {
            if (await SaveFiles(currentRepository.Folder))
            {
                await action(currentRepository, currentStatus);
                result = success;
            }
        }
        catch (GitException exception)
        {
            problem = exception.Message;
        }

        await ReloadFiles(currentRepository.Folder);
        await ReadStatusAsync();
        isBusy = false;
        RepositoryPanel.IsEnabled = true;
        ActionText.Text = result;
        if (problem is not null)
        {
            await ChoiceDialog.ShowAsync(ParentWindow, problem, "OK");
        }

        return result.Length > 0;
    }

    private Window ParentWindow => (Window)TopLevel.GetTopLevel(this)!;

    private async Task<bool> CommitAsync()
    {
        if (!CommitButton.IsEnabled)
        {
            return false;
        }

        List<GitChange> changes = Rows.Where(row => row.IsIncluded).Select(row => row.Change).ToList();
        string message = MessageBox.Text!.Trim();
        bool isCommitted = await RunAsync(
            "Committing…",
            "Committed",
            async (currentRepository, currentStatus) =>
            {
                if (currentStatus.Changes.Any(change => change.Kind == GitChangeKind.Conflict))
                {
                    throw new GitException("Some files have conflicts. Solve them first.");
                }

                await currentRepository.CommitAsync(message, changes);
            }
        );
        if (isCommitted)
        {
            MessageBox.Text = "";
        }

        return isCommitted;
    }

    private Task<bool> PushAsync() =>
        RunAsync(
            "Pushing…",
            "Pushed",
            (currentRepository, currentStatus) => currentRepository.PushAsync(currentStatus)
        );

    private async void OnCommitClick(object? sender, RoutedEventArgs eventArguments) => await CommitAsync();

    private async void OnCommitAndPushClick(object? sender, RoutedEventArgs eventArguments)
    {
        if (await CommitAsync())
        {
            await PushAsync();
        }
    }

    private async void OnMessageKeyDown(object? sender, KeyEventArgs eventArguments)
    {
        if (eventArguments is { Key: Key.Enter, KeyModifiers: KeyModifiers.Control or KeyModifiers.Meta })
        {
            eventArguments.Handled = true;
            await CommitAsync();
        }
    }

    private async void OnPushClick(object? sender, RoutedEventArgs eventArguments) => await PushAsync();

    private async void OnPullClick(object? sender, RoutedEventArgs eventArguments) =>
        await RunAsync("Pulling…", "Up to date", (currentRepository, _) => currentRepository.PullAsync());

    private async void OnBranchSelected(object? sender, SelectionChangedEventArgs eventArguments)
    {
        // Also called when a refresh fills the list.
        if (BranchBox.SelectedItem is string branch && status is not null && branch != status.Branch)
        {
            await RunAsync(
                "Switching…",
                $"Switched to {branch}",
                (currentRepository, _) => currentRepository.SwitchAsync(branch)
            );
        }
    }

    private void OnNewBranchOpened(object? sender, EventArgs eventArguments) => NewBranchBox.Focus();

    private async void OnNewBranchKeyDown(object? sender, KeyEventArgs eventArguments)
    {
        if (eventArguments.Key != Key.Enter || string.IsNullOrWhiteSpace(NewBranchBox.Text))
        {
            return;
        }

        // Git does not allow spaces.
        string branch = NewBranchBox.Text.Trim().Replace(' ', '-');
        NewBranchBox.Text = "";
        NewBranchButton.Flyout!.Hide();
        await RunAsync(
            "Creating…",
            $"Created {branch}",
            (currentRepository, _) => currentRepository.CreateBranchAsync(branch)
        );
    }

    private void OnMessageChanged(object? sender, TextChangedEventArgs eventArguments) => UpdateCommitButtons();

    /// <summary>Only for clicks: the check boxes also change when the list gets new rows.</summary>
    private void OnIncludedClick(object? sender, RoutedEventArgs eventArguments)
    {
        var checkBox = (CheckBox)sender!;
        var row = (GitChangeRow)checkBox.DataContext!;
        row.IsIncluded = checkBox.IsChecked == true;
        if (row.IsIncluded)
        {
            excludedPaths.Remove(row.Change.Path);
        }
        else
        {
            excludedPaths.Add(row.Change.Path);
        }

        UpdateCommitButtons();
    }

    private async void OnChangeSelected(object? sender, SelectionChangedEventArgs eventArguments)
    {
        string difference = "";
        var row = ChangeList.SelectedItem as GitChangeRow;
        if (row is not null && repository is not null)
        {
            try
            {
                difference = await repository.GetDifferenceAsync(row.Change);
            }
            catch (GitException exception)
            {
                difference = exception.Message;
            }
        }

        // Another file may have been selected in the meantime.
        if (row == ChangeList.SelectedItem)
        {
            DifferenceView.Text = difference.Length > LongestDifference ? difference[..LongestDifference] : difference;
        }
    }

    private async void OnUndoClick(object? sender, RoutedEventArgs eventArguments)
    {
        var row = (GitChangeRow)((Control)sender!).DataContext!;
        string? choice = await ChoiceDialog.ShowAsync(
            ParentWindow,
            $"Undo all changes to {row.FileName}? They are lost then.",
            "Cancel",
            "Undo changes"
        );
        if (choice == "Undo changes")
        {
            await RunAsync("Undoing…", "Undone", (currentRepository, _) => currentRepository.UndoAsync(row.Change));
        }
    }
}
