using System.Text;
using System.Text.Json;

namespace XsltPad.Transformation;

/// <summary>
/// The worker process: reads requests from standard input and writes results to standard output,
/// one JSON document per line. Endless recursion in a stylesheet ends the whole process, so this
/// must not happen in the process of the editor.
/// </summary>
public static class TransformWorker
{
    public const string CommandLineArgument = "--transform-worker";

    // Room for stylesheets that legitimately recurse deeply.
    private const int StackSizeInBytes = 64 * 1024 * 1024;

    public static void Run()
    {
        using var requests = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var results = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));

        // Reading on this thread ends the process as soon as the editor is gone, even while a
        // stylesheet runs forever on the other thread.
        while (requests.ReadLine() is { } requestLine)
        {
            var transformThread = new Thread(() => Answer(requestLine, results), StackSizeInBytes)
            {
                IsBackground = true,
            };
            transformThread.Start();
        }
    }

    private static void Answer(string requestLine, StreamWriter results)
    {
        WorkerRequest request = JsonSerializer.Deserialize<WorkerRequest>(requestLine)!;
        string resultLine;
        try
        {
            resultLine = request switch
            {
                TransformRequest transform => JsonSerializer.Serialize(SaxonTransformer.Transform(transform)),
                XPathRequest xpath => JsonSerializer.Serialize(SaxonTransformer.Evaluate(xpath)),
                _ => throw new NotSupportedException(),
            };
        }
        catch (Exception exception)
        {
            resultLine = WorkerFailure.ToJson(request, $"Unexpected error: {exception.Message}");
        }

        results.WriteLine(resultLine);
        results.Flush();
    }
}
