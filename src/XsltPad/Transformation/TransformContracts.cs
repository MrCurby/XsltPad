namespace XsltPad.Transformation;

/// <summary>What the editor sends to the worker process.</summary>
/// <param name="StylesheetPath">Path of the saved file; relative xsl:include and xsl:import start there.</param>
/// <param name="InputPath">Path of the saved file; relative document() calls on its nodes start there.</param>
public sealed record TransformRequest(
    string Stylesheet,
    string? StylesheetPath,
    string Input,
    string? InputPath
);

/// <summary>What the worker process sends back.</summary>
/// <param name="Output">The result document, or null when the transformation failed.</param>
public sealed record TransformResult(string? Output, IReadOnlyList<TransformMessage> Messages);

/// <param name="Line">Line in the document, counted from 1; 0 when unknown.</param>
/// <param name="Column">Column in the line, counted from 1; 0 when unknown.</param>
public sealed record TransformMessage(
    MessageSeverity Severity,
    MessageSource Source,
    int Line,
    int Column,
    string Text
);

public enum MessageSeverity
{
    /// <summary>Output of xsl:message.</summary>
    Information,
    Warning,
    Error,
}

public enum MessageSource
{
    /// <summary>Another file, or no known place.</summary>
    Other,
    Stylesheet,
    Input,
}
