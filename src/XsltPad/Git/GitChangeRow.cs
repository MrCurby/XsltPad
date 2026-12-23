namespace XsltPad.Git;

/// <summary>A changed file in the list.</summary>
public sealed class GitChangeRow(GitChange change, bool isIncluded)
{
    public GitChange Change { get; } = change;

    /// <summary>Whether the next commit contains the file.</summary>
    public bool IsIncluded { get; set; } = isIncluded;

    public string FileName => Path.GetFileName(Change.Path);

    public string Folder => Path.GetDirectoryName(Change.Path)?.Replace('\\', '/') ?? "";

    public string FullText => Change.OriginalPath is null ? Change.Path : $"{Change.OriginalPath} → {Change.Path}";

    public string Letter => Change.Kind.ToString()[..1];

    public bool IsNew => Change.Kind is GitChangeKind.New or GitChangeKind.Added;

    public bool IsLost => Change.Kind is GitChangeKind.Deleted or GitChangeKind.Conflict;

    public bool CanUndo => Change.Kind is GitChangeKind.Modified or GitChangeKind.Deleted;
}
