using System.Diagnostics;
using System.Text;

namespace TomasAI.IFM.Application.Backtesting.Control;

public interface IBacktestingResourceProcess
{
    Task<string> ExecuteAsync(string action, string manifestPath, string? successorManifestPath, CancellationToken physicalCancellation);
}

/// <summary>Controller-only invocation of the closed resource adapter. No secret
/// is passed in argv or returned in diagnostics. Cancellation joins the actual
/// child/process tree before returning, including failed or ambiguous steps.</summary>
public sealed class BacktestingResourceProcess : IBacktestingResourceProcess
{
    readonly string python, script, stateDirectory, evidenceDirectory;
    readonly TimeSpan timeout;
    public BacktestingResourceProcess(string pythonExecutable, string scriptPath, string stateDirectory,
        string evidenceDirectory, TimeSpan timeout)
    {
        if (!Path.IsPathFullyQualified(pythonExecutable) || !Path.IsPathFullyQualified(scriptPath)
            || !Path.IsPathFullyQualified(stateDirectory) || !Path.IsPathFullyQualified(evidenceDirectory)
            || timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(10))
            throw new ArgumentException("Absolute controller-owned paths and a bounded physical timeout are required.");
        (python, script, this.stateDirectory, this.evidenceDirectory, this.timeout) =
            (pythonExecutable, scriptPath, stateDirectory, evidenceDirectory, timeout);
    }

    public async Task<string> ExecuteAsync(string action, string manifestPath, string? successorManifestPath, CancellationToken physicalCancellation)
    {
        if (action is not ("prepare" or "retire") || !Path.IsPathFullyQualified(manifestPath)
            || successorManifestPath is not null && (action != "retire" || !Path.IsPathFullyQualified(successorManifestPath)))
            throw new ArgumentException("Only closed owned generation operations are supported.");
        physicalCancellation.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(python)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(script)!
        };
        foreach (var argument in new[] { script, action, "--state-directory", stateDirectory,
            "--evidence-directory", evidenceDirectory, "--manifest", manifestPath }) start.ArgumentList.Add(argument);
        if (successorManifestPath is not null)
        { start.ArgumentList.Add("--successor-manifest"); start.ArgumentList.Add(successorManifestPath); }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation);
        deadline.CancelAfter(timeout);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("BACKTEST.RESOURCE.PROCESS_NOT_STARTED");
        var output = ReadBoundedAsync(process.StandardOutput);
        var error = ReadBoundedAsync(process.StandardError);
        try { await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false); }
        catch
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false); }
            catch { throw new InvalidOperationException("BACKTEST.RESOURCE.PROCESS_EXIT_UNVERIFIED"); }
            await Task.WhenAll(output, error).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
            throw;
        }
        await Task.WhenAll(output, error).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        var stdout = await output.ConfigureAwait(false); var stderr = await error.ConfigureAwait(false);
        if (process.ExitCode != 0 || stdout.Oversized || stderr.Oversized)
            throw new InvalidOperationException("BACKTEST.RESOURCE.ADAPTER_FAILED");
        return stdout.Value;
    }

    static async Task<(string Value, bool Oversized)> ReadBoundedAsync(StreamReader reader)
    {
        const int maximum = 65536;
        var result = new StringBuilder(); var buffer = new char[4096]; var oversized = false;
        int read;
        while ((read = await reader.ReadAsync(buffer).ConfigureAwait(false)) != 0)
        {
            var keep = Math.Min(read, maximum - result.Length);
            result.Append(buffer, 0, keep); oversized |= keep != read;
        }
        return (result.ToString(), oversized);
    }
}
