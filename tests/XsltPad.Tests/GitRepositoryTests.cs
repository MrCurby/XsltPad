using System.Diagnostics;
using Xunit;
using XsltPad.Git;

namespace XsltPad.Tests;

/// <summary>Works with real repositories: two copies of one "server" in a temporary folder.</summary>
public sealed class GitRepositoryTests : IDisposable
{
    private readonly string testFolder = Directory.CreateTempSubdirectory("XsltPad").FullName;
    private readonly string mine;
    private readonly string theirs;

    public GitRepositoryTests()
    {
        mine = Path.Combine(testFolder, "mine");
        theirs = Path.Combine(testFolder, "theirs");
        Git(testFolder, "init", "--quiet", "--bare", "--initial-branch=main", "server");
        Git(testFolder, "clone", "--quiet", "server", "mine");
        SetUp(mine);
        File.WriteAllText(Path.Combine(mine, "a.xsl"), "one\ntwo\nthree\n");
        File.WriteAllText(Path.Combine(mine, "b c.xsl"), "b\n");
        Git(mine, "add", ".");
        Git(mine, "commit", "--quiet", "-m", "First");
        Git(mine, "push", "--quiet", "-u", "origin", "HEAD:main");
        Git(testFolder, "clone", "--quiet", "server", "theirs");
        SetUp(theirs);
    }

    [Fact]
    public async Task ReadsAllKindsOfChanges()
    {
        File.WriteAllText(Path.Combine(mine, "a.xsl"), "changed\n");
        File.Delete(Path.Combine(mine, "b c.xsl"));
        Directory.CreateDirectory(Path.Combine(mine, "new folder"));
        File.WriteAllText(Path.Combine(mine, "new folder", "ä [1].xsl"), "new\n");
        GitRepository repository = await OpenAsync(Path.Combine(mine, "new folder"));

        GitStatus status = await repository.GetStatusAsync();

        Assert.Equal("main", status.Branch);
        Assert.True(status.HasUpstream);
        Assert.Equal(
            [
                new GitChange("a.xsl", GitChangeKind.Modified),
                new GitChange("b c.xsl", GitChangeKind.Deleted),
                new GitChange("new folder/ä [1].xsl", GitChangeKind.New),
            ],
            status.Changes
        );
        Assert.Contains("+changed", await repository.GetDifferenceAsync(status.Changes[0]));
        Assert.Contains("-b", await repository.GetDifferenceAsync(status.Changes[1]));
        Assert.Contains("+new", await repository.GetDifferenceAsync(status.Changes[2]));
    }

    [Fact]
    public async Task CommitsOnlyTheChosenFiles()
    {
        File.WriteAllText(Path.Combine(mine, "a.xsl"), "changed\n");
        File.WriteAllText(Path.Combine(mine, "new.xsl"), "new\n");
        Git(mine, "add", "a.xsl");
        GitRepository repository = await OpenAsync(mine);

        await repository.CommitAsync("Zwölf\n\n-m \"quoted\"", [new GitChange("new.xsl", GitChangeKind.New)]);

        GitStatus status = await repository.GetStatusAsync();
        Assert.Equal([new GitChange("a.xsl", GitChangeKind.Modified)], status.Changes);
        Assert.Equal(1, status.Ahead);
        Assert.Equal("Zwölf\n\n-m \"quoted\"", Git(mine, "log", "-1", "--format=%B").Trim());
    }

    [Fact]
    public async Task CommitsRenamedFiles()
    {
        Git(mine, "mv", "a.xsl", "renamed.xsl");
        GitRepository repository = await OpenAsync(mine);
        GitChange change = Assert.Single((await repository.GetStatusAsync()).Changes);
        Assert.Equal(new GitChange("renamed.xsl", GitChangeKind.Renamed, "a.xsl"), change);

        await repository.CommitAsync("Rename", [change]);

        Assert.Empty((await repository.GetStatusAsync()).Changes);
    }

    [Fact]
    public async Task PushesANewBranch()
    {
        GitRepository repository = await OpenAsync(mine);
        await repository.CreateBranchAsync("feature");

        await repository.PushAsync(await repository.GetStatusAsync());

        Assert.Equal("feature", (await repository.GetStatusAsync()).Branch);
        Assert.Contains("feature", Git(Path.Combine(testFolder, "server"), "branch"));
        await repository.SwitchAsync("main");
        Assert.Equal(["feature", "main"], await repository.GetBranchesAsync());
    }

    [Fact]
    public async Task PullMergesOtherLines()
    {
        CommitTheirs("one\ntwo\nthree\ntheirs\n");
        File.WriteAllText(Path.Combine(mine, "b c.xsl"), "mine\n");
        GitRepository repository = await OpenAsync(mine);
        await repository.CommitAsync("Mine", (await repository.GetStatusAsync()).Changes.ToList());

        await repository.PullAsync();

        Assert.Contains("theirs", File.ReadAllText(Path.Combine(mine, "a.xsl")));
        Assert.Equal("mine\n", File.ReadAllText(Path.Combine(mine, "b c.xsl")).ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task PullWithConflictsChangesNothing()
    {
        CommitTheirs("theirs\n");
        File.WriteAllText(Path.Combine(mine, "a.xsl"), "mine\n");
        GitRepository repository = await OpenAsync(mine);
        await repository.CommitAsync("Mine", (await repository.GetStatusAsync()).Changes.ToList());

        await Assert.ThrowsAsync<GitException>(repository.PullAsync);

        Assert.Equal("mine\n", File.ReadAllText(Path.Combine(mine, "a.xsl")).ReplaceLineEndings("\n"));
        GitStatus status = await repository.GetStatusAsync();
        Assert.Empty(status.Changes);
        Assert.Equal((1, 1), (status.Ahead, status.Behind));
    }

    [Fact]
    public async Task UndoesOnlyTheGivenFile()
    {
        File.WriteAllText(Path.Combine(mine, "a.xsl"), "changed\n");
        File.Delete(Path.Combine(mine, "b c.xsl"));
        GitRepository repository = await OpenAsync(mine);

        await repository.UndoAsync(new GitChange("b c.xsl", GitChangeKind.Deleted));

        Assert.True(File.Exists(Path.Combine(mine, "b c.xsl")));
        Assert.Equal([new GitChange("a.xsl", GitChangeKind.Modified)], (await repository.GetStatusAsync()).Changes);
    }

    [Fact]
    public async Task CommitsInARepositoryWithoutCommits()
    {
        string folder = Directory.CreateDirectory(Path.Combine(testFolder, "empty")).FullName;
        Git(folder, "init", "--quiet", "--initial-branch=main");
        SetUp(folder);
        File.WriteAllText(Path.Combine(folder, "a.xsl"), "a\n");
        Git(folder, "add", "a.xsl");
        GitRepository repository = await OpenAsync(folder);
        GitChange change = Assert.Single((await repository.GetStatusAsync()).Changes);
        Assert.Contains("+a", await repository.GetDifferenceAsync(change));

        await repository.CommitAsync("First", [change]);

        Assert.Empty((await repository.GetStatusAsync()).Changes);
    }

    [Fact]
    public async Task FindsNoRepositoryInANormalFolder() => Assert.Null(await GitRepository.FindAsync(testFolder));

    public void Dispose()
    {
        // Git writes its files read-only, and Windows does not delete those.
        foreach (string file in Directory.EnumerateFiles(testFolder, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(testFolder, recursive: true);
    }

    private static async Task<GitRepository> OpenAsync(string folder) =>
        await GitRepository.FindAsync(folder) ?? throw new InvalidOperationException("No repository");

    private void CommitTheirs(string text)
    {
        File.WriteAllText(Path.Combine(theirs, "a.xsl"), text);
        Git(theirs, "commit", "--quiet", "--all", "-m", "Theirs");
        Git(theirs, "push", "--quiet");
    }

    private static void SetUp(string folder)
    {
        Git(folder, "config", "user.name", "Test");
        Git(folder, "config", "user.email", "test@example.com");
        Git(folder, "config", "commit.gpgsign", "false");
    }

    private static string Git(string folder, params string[] arguments)
    {
        var startInformation = new ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        using Process process = Process.Start(startInformation)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output;
    }
}
