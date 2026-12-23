using System.ComponentModel;
using XsltPad.Transformation;

namespace XsltPad;

/// <summary>An open stylesheet with everything that belongs to it.</summary>
public sealed class StylesheetTab : INotifyPropertyChanged
{
    public StylesheetTab(DocumentPane pane)
    {
        Pane = pane;
        pane.FileNameChanged += (_, _) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DocumentPane Pane { get; }

    public string FileName => Pane.FilePath is null ? "New stylesheet" : Path.GetFileName(Pane.FilePath);

    public string? FilePath => Pane.FilePath;

    public bool HasUnsavedChanges => Pane.HasUnsavedChanges;

    /// <summary>Whether opening a file may take this tab instead of a new one.</summary>
    public bool IsUntouched => Pane.FilePath is null && !Pane.HasUnsavedChanges;

    public List<ParameterRow> ParameterRows { get; set; } = [];

    /// <summary>Null until the stylesheet has been run.</summary>
    public TransformResult? LastResult { get; set; }

    public long LastDuration { get; set; }

    /// <summary>Kept when a later run fails.</summary>
    public string LastOutput { get; set; } = "";
}
