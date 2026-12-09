using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Runs checked-in source guards against the checkout. These are source
/// regression checks, not proof of all runtime clock bindings or strategy fills.</summary>
public sealed class ReplaySourceGuardTests
{
    [Theory]
    [InlineData("scripts/Backtesting/Verify-SharedReplayClockSources.py")]
    [InlineData("-m", "unittest", "discover", "-s", "scripts/Backtesting/tests", "-p", "test_shared_replay_clock_guard.py")]
    [InlineData("-m", "unittest", "discover", "-s", "scripts/Backtesting/tests", "-p", "test_market_capability_classifier.py")]
    public async Task Reviewed_source_guards_and_negative_parser_cases_pass(params string[] arguments)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("IFM_BACKTESTING_PYTHON") ?? "python")
        { WorkingDirectory = Checkout(), UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Python source-guard process did not start.");
        var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(deadline.Token); }
        catch { if (!process.HasExited) process.Kill(entireProcessTree: true); throw; }
        Assert.True(process.ExitCode == 0, await output + await errors);
    }
    static string Checkout([CallerFilePath] string source = "")
    {
        for (var directory = new DirectoryInfo(Path.GetDirectoryName(source)!); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "scripts", "Backtesting", "Verify-SharedReplayClockSources.py"))) return directory.FullName;
        throw new DirectoryNotFoundException("Source guards require their original checkout; no skipped convention check.");
    }
}
