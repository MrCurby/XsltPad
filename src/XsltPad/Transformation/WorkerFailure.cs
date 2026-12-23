using System.Text.Json;

namespace XsltPad.Transformation;

/// <summary>The answer when a request could not be handled at all.</summary>
public static class WorkerFailure
{
    public static string ToJson(WorkerRequest request, string text) =>
        request is XPathRequest
            ? JsonSerializer.Serialize(new XPathResult([], 0, text))
            : JsonSerializer.Serialize(
                new TransformResult(
                    null,
                    [new TransformMessage(MessageSeverity.Error, MessageSource.Other, 0, 0, text)]
                )
            );
}
