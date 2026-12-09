using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.RunHost;

namespace TomasAI.IFM.Tools.BacktestingControlPipeProbe;

/// <summary>Type anchor for a real child-process pipe mechanics test. This
/// executable never creates an application, readiness receipt, store or order.</summary>
public sealed class ControlPipeProbeMarker;
internal static class Program
{
    static async Task<int> Main(string[] args)
    {
        var invocation = JsonSerializer.Deserialize<BacktestingWorkerInvocation>(await File.ReadAllBytesAsync(args[0]))!;
        using var channel = new ReplayWorkerCommandChannel(invocation);
        using var lifetime = new CancellationTokenSource();
        await using var input = new ReplayWorkerStandardInput();
        var reading = channel.RunAsync(input, lifetime.Token);
        channel.MarkReady(); // Control protocol gate only; no business readiness is claimed.
        Console.WriteLine("CONTROL_PIPE_READER_STARTED");
        if (args[1] == "cancel") lifetime.CancelAfter(TimeSpan.FromMilliseconds(150));
        try { await reading; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            await lifetime.CancelAsync();
            await input.DisposeAsync();
            try { await reading; } catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        }
        Console.WriteLine("CONTROL_PIPE_JOINED");
        Console.WriteLine($"STARTUP_CANCELLED={channel.StartupCancellation.IsCancellationRequested}");
        Console.WriteLine($"ADMISSION_STOPPED={channel.StopAdmission.IsCancellationRequested}");
        return 0;
    }
}
