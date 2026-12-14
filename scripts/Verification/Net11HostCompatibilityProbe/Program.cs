using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

if (args.Length != 2 || args[0] is not ("configuration" or "shutdown" or "fault-ignore" or "fault-stop" or "monitor" or "monitor-contention"))
    throw new ArgumentException("Expected configuration|shutdown|fault-ignore|fault-stop|monitor and output JSON path.");
var mode = args[0];
object observations;
Exception? failure = null;
if (mode == "configuration")
{
    using var source = (ConfigurationRoot)new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Empty"] = "", ["Null"] = null, ["Set"] = "override" }).Build();
    using var chained = (ConfigurationRoot)new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Empty"] = "baseline", ["Null"] = "baseline", ["Set"] = "baseline" }).AddConfiguration(source).Build();
    observations = new { Empty = chained["Empty"], Null = chained["Null"], Set = chained["Set"], Missing = chained["Missing"] };
}
else if (mode == "monitor-contention")
{
    var samples = new List<object>();
    for (var i = 0; i < 8; i++)
    {
        var gate = new object();
        lock (gate) Monitor.PulseAll(gate);
        long allocated = 0;
        var thread = new Thread(() =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            lock (gate) { }
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        });
        lock (gate)
        {
            thread.Start();
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while ((thread.ThreadState & ThreadState.WaitSleepJoin) == 0)
            {
                if (timeout.Elapsed > TimeSpan.FromSeconds(5)) throw new TimeoutException("Contention probe did not block.");
                Thread.Sleep(1);
            }
        }
        thread.Join();
        samples.Add(new { ContendedEnterBytes = allocated });
    }
    observations = samples;
}
else if (mode == "monitor")
{
    var samples = new List<object>();
    for (var i = 0; i < 8; i++)
    {
        var gate = new object();
        lock (gate) { }
        var before = GC.GetAllocatedBytesForCurrentThread();
        lock (gate) Monitor.PulseAll(gate);
        var first = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        lock (gate) Monitor.PulseAll(gate);
        var repeated = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        lock (gate) Monitor.Wait(gate, 0);
        var zeroWait = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        lock (gate) Monitor.Wait(gate, 1);
        var positiveWait = GC.GetAllocatedBytesForCurrentThread() - before;
        samples.Add(new { FirstPulseBytes = first, RepeatedPulseBytes = repeated, ZeroWaitBytes = zeroWait, PositiveWaitBytes = positiveWait });
    }
    observations = samples;
}
else
{
    var trace = new ConcurrentQueue<string>();
    var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        { DisableDefaults = true, EnvironmentName = Environments.Production });
    builder.Logging.ClearProviders();
    builder.Services.Configure<HostOptions>(options =>
    {
        options.BackgroundServiceExceptionBehavior = mode == "fault-ignore"
            ? BackgroundServiceExceptionBehavior.Ignore : BackgroundServiceExceptionBehavior.StopHost;
        options.ShutdownTimeout = TimeSpan.FromSeconds(5);
    });
    builder.Services.AddSingleton<IHostedService>(_ => new ProbeWorker(trace, gate, exited, mode != "shutdown"));
    using (var host = builder.Build())
    {
        await host.StartAsync();
        trace.Enqueue("host-started");
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        gate.SetResult();
        if (mode == "fault-stop")
        {
            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = stopping.Register(() => stopped.TrySetResult());
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        else if (mode == "fault-ignore")
            await exited.Task.WaitAsync(TimeSpan.FromSeconds(5));
        trace.Enqueue(stopping.IsCancellationRequested ? "stopping-signaled" : "host-still-running");
        try { await host.StopAsync(); }
        catch (Exception error) { failure = error; trace.Enqueue("host-stop-fault:" + error.GetType().FullName); }
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(5));
        trace.Enqueue("host-stopped");
    }
    observations = new { Trace = trace.ToArray(), ExitCode = Environment.ExitCode, Failure = failure?.GetType().FullName };
}
File.WriteAllText(args[1], JsonSerializer.Serialize(new
{
    Mode = mode, Runtime = RuntimeInformation.FrameworkDescription,
    CoreLib = typeof(object).Assembly.Location,
    Hosting = typeof(Host).Assembly.Location, Observations = observations
}, new JsonSerializerOptions { WriteIndented = true }));
// Preserve the process failure: recording evidence must not convert it to success.
if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();

sealed class ProbeWorker(ConcurrentQueue<string> trace, TaskCompletionSource gate, TaskCompletionSource exited, bool fault)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await gate.Task.WaitAsync(stoppingToken);
            trace.Enqueue("worker-entered");
            if (fault) { trace.Enqueue("worker-fault"); throw new InvalidOperationException("Controlled offline compatibility fault"); }
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { trace.Enqueue("worker-canceled"); }
        finally { trace.Enqueue("worker-exited"); exited.TrySetResult(); }
    }

    public override void Dispose() { trace.Enqueue("worker-disposed"); base.Dispose(); }
}
