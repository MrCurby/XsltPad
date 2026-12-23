using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace XsltPad.Git;

/// <summary>Git could not do what was asked; the message is the one from Git.</summary>
public sealed class GitException(string message) : Exception(message);

/// <summary>
/// Runs the installed Git, so that its settings and saved sign-ins are used. The paths of changes
/// are relative to the folder of the repository.
/// </summary>
public sealed class GitRepository
{
    private GitRepository(string folder) => Folder = folder;

    public string Folder { get; }

    /// <returns>Null when the folder is in no repository.</returns>
    /// <exception cref="GitException">Git is not installed.</exception>
    public static async Task<GitRepository?> FindAsync(string folder)
    {
        GitResult result = await RunAsync(folder, null, "rev-parse", "--show-toplevel");
        return result.ExitCode == 0 ? new GitRepository(Path.GetFullPath(result.Output.TrimEnd('\r', '\n'))) : null;
    }

    public async Task<GitStatus> GetStatusAsync() =>
        GitStatus.Parse(
            await GetOutputAsync("status", "--porcelain=v2", "--branch", "-z", "--untracked-files=all")
        );

    public async Task<IReadOnlyList<string>> GetBranchesAsync() =>
        (await GetOutputAsync("for-each-ref", "--format=%(refname:short)", "refs/heads")).Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );

    /// <summary>Compares the file with the last commit.</summary>
    public async Task<string> GetDifferenceAsync(GitChange change)
    {
        bool isCommitted = change.Kind != GitChangeKind.New && await HasCommitsAsync();
        // Without programs from the settings of the repository, which could be anyone's.
        string[] options = ["diff", "--no-color", "--no-ext-diff", "--no-textconv"];
        GitResult result = isCommitted
            ? await RunAsync(Folder, null, [.. options, "-M", "HEAD", "--", .. change.AllPaths])
            : await RunAsync(Folder, null, [.. options, "--no-index", "--", "/dev/null", change.Path]);
        // With --no-index, 1 only means that there are differences.
        if (result.ExitCode > (isCommitted ? 0 : 1))
        {
            throw new GitException(result.Error);
        }

        // The lines before the first @@ only repeat the name of the file.
        int start = result.Output.StartsWith("@@") ? 0 : result.Output.IndexOf("\n@@", StringComparison.Ordinal) + 1;
        return result.Output[start..];
    }

    /// <summary>Commits only the given changes, whatever else is staged.</summary>
    public async Task CommitAsync(string message, IReadOnlyCollection<GitChange> changes)
    {
        List<string> paths = changes.SelectMany(change => change.AllPaths).ToList();
        ILookup<bool, string> pathsByExistence = paths.ToLookup(path => Path.Exists(Path.Combine(Folder, path)));
        await RunWithPathsAsync(pathsByExistence[true], "add");
        // Unlike add, this accepts files whose removal is already staged.
        await RunWithPathsAsync(pathsByExistence[false], "rm", "--cached", "--force", "--quiet", "--ignore-unmatch");
        if (await IsMergingAsync())
        {
            // Git refuses to commit single files of a merge.
            await GetOutputAsync("commit", "-m", message);
        }
        else
        {
            await RunWithPathsAsync(paths, "commit", "-m", message, "--only");
        }
    }

    public async Task PushAsync(GitStatus status)
    {
        if (status.HasUpstream)
        {
            await GetOutputAsync("push");
            return;
        }

        string? remote = (await GetOutputAsync("remote")).Split('\n')[0].Trim();
        if (remote.Length == 0)
        {
            throw new GitException("This repository has no server to push to.");
        }

        await GetOutputAsync("push", "--set-upstream", remote, "HEAD");
    }

    /// <summary>Leaves everything as it was when there are conflicts.</summary>
    public async Task PullAsync()
    {
        bool wasMerging = await IsMergingAsync();
        GitResult result = await RunAsync(Folder, null, "pull", "--no-rebase", "--no-edit");
        if (result.ExitCode == 0)
        {
            return;
        }

        if (!wasMerging && await IsMergingAsync())
        {
            await GetOutputAsync("merge", "--abort");
            throw new GitException(
                "Your changes and those on the server are in the same lines.\n"
                    + "Nothing was changed. Merge them in Visual Studio, for example."
            );
        }

        throw new GitException(result.ErrorText);
    }

    public Task SwitchAsync(string branch) => GetOutputAsync("switch", "--no-guess", branch);

    public Task CreateBranchAsync(string branch) => GetOutputAsync("switch", "--create", branch);

    /// <summary>Brings back the file from the last commit.</summary>
    public Task UndoAsync(GitChange change) =>
        GetOutputAsync(["restore", "--source=HEAD", "--staged", "--worktree", "--", .. change.AllPaths]);

    private async Task<bool> HasCommitsAsync() => await ExistsAsync("HEAD");

    private async Task<bool> IsMergingAsync() => await ExistsAsync("MERGE_HEAD");

    private async Task<bool> ExistsAsync(string revision) =>
        (await RunAsync(Folder, null, "rev-parse", "--verify", "--quiet", revision)).ExitCode == 0;

    private async Task<string> GetOutputAsync(params string[] arguments) =>
        GetOutput(await RunAsync(Folder, null, arguments));

    /// <summary>Passes the paths as input, because a command line has a limited length.</summary>
    private async Task RunWithPathsAsync(IEnumerable<string> paths, params string[] arguments)
    {
        string input = string.Join('\0', paths);
        if (input.Length > 0)
        {
            GetOutput(await RunAsync(Folder, input, [.. arguments, "--pathspec-from-file=-", "--pathspec-file-nul"]));
        }
    }

    private static string GetOutput(GitResult result) =>
        result.ExitCode == 0 ? result.Output : throw new GitException(result.ErrorText);

    private static async Task<GitResult> RunAsync(string folder, string? input, params string[] arguments)
    {
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var startInformation = new ProcessStartInfo("git")
        {
            WorkingDirectory = folder,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = encoding,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
            // The setting could start a program from a repository that only gets looked at.
            ArgumentList = { "-c", "core.fsmonitor=false" },
            Environment =
            {
                // Nobody could answer in a terminal; the sign-in window of Git still opens.
                ["GIT_TERMINAL_PROMPT"] = "0",
                ["GIT_OPTIONAL_LOCKS"] = "0",
                // Characters such as * in a file name have no special meaning.
                ["GIT_LITERAL_PATHSPECS"] = "1",
                ["LC_ALL"] = "C.UTF-8",
            },
        };
        foreach (string argument in arguments)
        {
            startInformation.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInformation };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            throw new GitException("Git is not installed.");
        }

        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        try
        {
            await process.StandardInput.WriteAsync(input);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // Git ended without reading everything; its exit code tells why.
        }

        await process.WaitForExitAsync();
        return new GitResult(process.ExitCode, await output, await error);
    }

    private sealed record GitResult(int ExitCode, string Output, string Error)
    {
        /// <summary>Some commands, such as commit, explain a failure in the normal output.</summary>
        public string ErrorText => (Error.Trim().Length > 0 ? Error : Output).Trim();
    }
}
