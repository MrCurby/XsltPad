using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace XsltPad.Transformation;

/// <summary>
/// Runs transformations in the worker process. The process stays alive between runs because
/// starting Saxon takes about a second. Only one transformation may run at a time.
/// </summary>
public sealed class TransformWorkerClient : IDisposable
{
    private Process? worker;

    /// <summary>Cancelling ends the worker process; the next run starts a new one.</summary>
    public async Task<TransformResult> TransformAsync(
        TransformRequest request,
        CancellationToken cancellationToken
    ) => JsonSerializer.Deserialize<TransformResult>(await AskAsync(request, cancellationToken))!;

    /// <summary>Cancelling ends the worker process; the next run starts a new one.</summary>
    public async Task<XPathResult> EvaluateAsync(XPathRequest request, CancellationToken cancellationToken) =>
        JsonSerializer.Deserialize<XPathResult>(await AskAsync(request, cancellationToken))!;

    /// <returns>The result as JSON.</returns>
    private async Task<string> AskAsync(WorkerRequest request, CancellationToken cancellationToken)
    {
        if (worker is { HasExited: true })
        {
            StopWorker();
        }

        worker ??= StartWorker();
        try
        {
            await worker.StandardInput.WriteLineAsync(
                JsonSerializer.Serialize(request).AsMemory(),
                cancellationToken
            );
            await worker.StandardInput.FlushAsync(cancellationToken);
            string? resultLine = await worker.StandardOutput.ReadLineAsync(cancellationToken);
            if (resultLine is not null)
            {
                return resultLine;
            }
        }
        catch (OperationCanceledException)
        {
            StopWorker();
            throw;
        }
        catch (IOException)
        {
            // The worker ended while the request was being sent.
        }

        StopWorker();
        return WorkerFailure.ToJson(
            request,
            "The transformation crashed. Does a template or function call itself endlessly?"
        );
    }

    public void Dispose() => StopWorker();

    private static Process StartWorker()
    {
        string executableName = OperatingSystem.IsWindows() ? "XsltPad.exe" : "XsltPad";
        var startInfo = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, executableName))
        {
            ArgumentList = { TransformWorker.CommandLineArgument },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // A stylesheet that builds endless output must not use up all memory: 32 is hexadecimal
        // for 50 percent.
        startInfo.Environment["DOTNET_GCHeapHardLimitPercent"] = "32";

        Process process = Process.Start(startInfo)!;
        // Nobody reads the error stream, but it has to be emptied or the worker would block.
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        return process;
    }

    private void StopWorker()
    {
        if (worker is null)
        {
            return;
        }

        if (!worker.HasExited)
        {
            worker.Kill();
        }

        worker.Dispose();
        worker = null;
    }
}
