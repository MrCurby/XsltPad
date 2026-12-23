using System.Text.Json.Serialization;

namespace XsltPad.Transformation;

/// <summary>What the editor sends to the worker process.</summary>
[JsonDerivedType(typeof(TransformRequest), "transform")]
[JsonDerivedType(typeof(XPathRequest), "xpath")]
public abstract record WorkerRequest;

/// <param name="StylesheetPath">Path of the saved file; relative xsl:include and xsl:import start there.</param>
/// <param name="InputPath">Path of the saved file; relative document() calls on its nodes start there.</param>
/// <param name="Parameters">Values for global stylesheet parameters; names as {namespace}name.</param>
public sealed record TransformRequest(
    string Stylesheet,
    string? StylesheetPath,
    string Input,
    string? InputPath,
    IReadOnlyDictionary<string, string>? Parameters = null
) : WorkerRequest;

/// <summary>The answer to a <see cref="TransformRequest"/>.</summary>
/// <param name="Output">The result document, or null when the transformation failed.</param>
public sealed record TransformResult(string? Output, IReadOnlyList<TransformMessage> Messages);

/// <param name="Namespaces">Namespaces of the prefixes in the expression.</param>
/// <param name="DefaultNamespace">Namespace of element names without a prefix.</param>
public sealed record XPathRequest(
    string Expression,
    string Input,
    string? InputPath,
    IReadOnlyDictionary<string, string> Namespaces,
    string DefaultNamespace
) : WorkerRequest;

/// <summary>The answer to an <see cref="XPathRequest"/>.</summary>
/// <param name="Items">The first found nodes and values.</param>
/// <param name="ItemCount">How many there are in total.</param>
/// <param name="Error">Null when the evaluation succeeded.</param>
public sealed record XPathResult(IReadOnlyList<string> Items, int ItemCount, string? Error);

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
