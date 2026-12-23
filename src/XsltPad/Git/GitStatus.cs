using System.Globalization;

namespace XsltPad.Git;

public enum GitChangeKind
{
    Modified,
    Added,
    Deleted,
    Renamed,

    /// <summary>Not known to Git yet.</summary>
    New,
    Conflict,
}

/// <param name="Path">Relative to the folder of the repository, with slashes.</param>
/// <param name="OriginalPath">The old path of a renamed file.</param>
public sealed record GitChange(string Path, GitChangeKind Kind, string? OriginalPath = null)
{
    public IEnumerable<string> AllPaths => OriginalPath is null ? [Path] : [Path, OriginalPath];
}

/// <param name="Branch">Null when no branch is checked out.</param>
/// <param name="Ahead">Commits that were not pushed yet.</param>
/// <param name="Behind">Commits that were not pulled yet, as far as is known from the last contact.</param>
public sealed record GitStatus(
    string? Branch,
    bool HasUpstream,
    int Ahead,
    int Behind,
    IReadOnlyList<GitChange> Changes
)
{
    /// <param name="output">Of git status --porcelain=v2 --branch -z</param>
    public static GitStatus Parse(string output)
    {
        string? branch = null;
        bool hasUpstream = false;
        int ahead = 0;
        int behind = 0;
        var changes = new List<GitChange>();
        var entries = new Queue<string>(output.Split('\0', StringSplitOptions.RemoveEmptyEntries));
        while (entries.TryDequeue(out string? entry))
        {
            switch (entry[0])
            {
                case '#':
                    string[] header = entry.Split(' ');
                    if (header[1] == "branch.head" && header[2] != "(detached)")
                    {
                        branch = header[2];
                    }
                    else if (header[1] == "branch.upstream")
                    {
                        hasUpstream = true;
                    }
                    else if (header[1] == "branch.ab")
                    {
                        ahead = int.Parse(header[2], CultureInfo.InvariantCulture);
                        behind = -int.Parse(header[3], CultureInfo.InvariantCulture);
                    }

                    break;
                // The path is the last field and may itself contain spaces.
                case '1':
                    changes.Add(new GitChange(entry.Split(' ', 9)[8], KindOf(entry[2], entry[3])));
                    break;
                case '2':
                    changes.Add(new GitChange(entry.Split(' ', 10)[9], GitChangeKind.Renamed, entries.Dequeue()));
                    break;
                case 'u':
                    changes.Add(new GitChange(entry.Split(' ', 11)[10], GitChangeKind.Conflict));
                    break;
                case '?':
                    changes.Add(new GitChange(entry[2..], GitChangeKind.New));
                    break;
            }
        }

        return new GitStatus(branch, hasUpstream, ahead, behind, changes);
    }

    private static GitChangeKind KindOf(char staged, char unstaged) =>
        unstaged == 'D' || staged == 'D' ? GitChangeKind.Deleted
        : staged == 'A' ? GitChangeKind.Added
        : GitChangeKind.Modified;
}
