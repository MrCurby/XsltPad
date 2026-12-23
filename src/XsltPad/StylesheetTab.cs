using System.ComponentModel;
using XsltPad.Transformation;

namespace XsltPad;

/// <summary>An open stylesheet with everything that belongs to it.</summary>
public sealed class StylesheetTab : INotifyPropertyChanged
{
    public StylesheetTab(DocumentPane stylesheetPane, DocumentPane outputPane)
    {
        StylesheetPane = stylesheetPane;
        OutputPane = outputPane;
        stylesheetPane.FileNameChanged += (_, _) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DocumentPane StylesheetPane { get; }

    /// <summary>Keeps the last successful result when a later run fails.</summary>
    public DocumentPane OutputPane { get; }

    public string FileName => StylesheetPane.FilePath is null ? "New stylesheet" : Path.GetFileName(StylesheetPane.FilePath);

    public string? FilePath => StylesheetPane.FilePath;

    public bool HasUnsavedChanges => StylesheetPane.HasUnsavedChanges;

    /// <summary>Whether opening a file may take this tab instead of a new one.</summary>
    public bool IsUntouched =>
        StylesheetPane.FilePath is null
        && !HasUnsavedChanges
        && OutputPane.FilePath is null
        && !OutputPane.HasUnsavedChanges;

    public List<ParameterRow> ParameterRows { get; set; } = [];

    /// <summary>Null until the stylesheet has been run.</summary>
    public TransformResult? LastResult { get; set; }

    public long LastDuration { get; set; }

    /// <summary>What was run last; null when it has to be run again in any case.</summary>
    public TransformRequest? LastRequest { get; set; }

    /// <summary>Whether running the request would only repeat the last run.</summary>
    public bool WasRunWith(TransformRequest request) =>
        LastRequest is not null
        && LastRequest with { Parameters = null } == request with { Parameters = null }
        && LastRequest.Parameters!.SequenceEqual(request.Parameters!);
}
