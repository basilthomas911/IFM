using System.Diagnostics;
using System.Net;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

/// <summary>Resident nonfinancial composition. Startup never prepares a case or creates a run worker.</summary>
internal static class BacktestingResidentHost
{
    internal static void ConfigureServices(IServiceCollection services)
    { services.AddBacktestingResidentSession(); services.AddBacktestingPreparedResidentLoader();
      services.AddSingleton<IBacktestingPreparedResidentRunnerFactory, TomasAI.IFM.Application.Backtesting.Resident.Runner.BacktestingPreparedWorkflowRunnerFactory>(); }

    internal static BacktestingResidentStorageSetup ConfigureServices(IServiceCollection services,
        BacktestingHostOptions options, Func<string, string?> environment)
    { ConfigureServices(services); services.AddSingleton<IBacktestingResidentResultStore>(_ => new BacktestingResidentResultsFileStore(Path.Combine(options.StateRoot,"results","resident"))); return BacktestingResidentStorage.Configure(services, options, environment); }

    internal static async Task LoadPreparedAsync(IServiceProvider services, BacktestingResidentStorageSetup setup, CancellationToken token)
    {
        var loader = services.GetRequiredService<BacktestingPreparedResidentLoader>();
        if (setup.Error is { } error) loader.ReportLoadFailure(error);
        else if (setup.Configured) await loader.LoadSelectedAsync(token).ConfigureAwait(false);
    }

    internal static async Task<int> RunAsync(BacktestingHostOptions options, Process? externalUi,
        StackProcessIdentity? externalUiIdentity, BacktestingHostLifecycleDiagnostics diagnostics,long startupTimestamp=0)
    {
        var token = (await File.ReadAllTextAsync(options.ControlTokenPath)).Trim();
        var access = new BacktestingControlHttpAccess(token);
        // Ownership inspection is shared with the legacy host; this does not start its runtime.
        var legacy = (options.LegacyDevelopmentSessions ?? []).SelectMany(path =>
            LegacyDevelopmentOwnership.Read(options.Workspace, path)).ToArray();
        using var lease = await StackSessionLease.AcquireForLaunchAsync(options.Workspace, StackMode.Backtesting,
            options.OwnershipDirectory, legacy, Environment.GetEnvironmentVariable, default);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
            { Args = [], EnvironmentName = "Backtesting", ContentRootPath = options.Workspace });
        builder.WebHost.ConfigureKestrel(server => { server.Listen(IPAddress.Loopback, options.Port); server.Limits.MaxRequestBodySize = 65536; });
        var storage = ConfigureServices(builder.Services, options, Environment.GetEnvironmentVariable);
        await using var app = builder.Build();
        BacktestingHostOwnership.UseOwnerFence(app, access, lease.Token);
        app.MapBacktestingResidentControl(access);
        using var current = Process.GetCurrentProcess();
        BacktestingHostOwnership.MapStop(app, access, lease.Token, StackProcessIdentity.Capture(current),
            app.Lifetime.StopApplication, () => diagnostics.Record("HostStopRequested"));
        Process? ui = null;
        using var uiJob = new BacktestingChildProcessJob();
        try
        {
            await app.StartAsync();
            diagnostics.Record("ResidentControlStarted");
            await LoadPreparedAsync(app.Services, storage, app.Lifetime.ApplicationStopping);
            diagnostics.Record("ResidentSavedDataLoadFinished");
            var discovery = BacktestingHostOwnership.Discovery(options, lease, StackProcessIdentity.Capture(current), externalUiIdentity);
            var path = Path.Combine(options.StateRoot, "control", "host.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
            await File.WriteAllBytesAsync(temporary, discovery); File.Move(temporary, path, true);
            if(startupTimestamp!=0)app.Services.GetRequiredService<BacktestingResidentSession>().RecordColdStartup(Stopwatch.GetElapsedTime(startupTimestamp).TotalMilliseconds);
            Task? uiExit = externalUi?.WaitForExitAsync();
            if (externalUi is null && options.UiExecutablePath is { } executable)
            {
                var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
                    WorkingDirectory = options.UiWorkingDirectory ?? Path.GetDirectoryName(executable)! };
                BacktestingChildEnvironment.Sanitize(start);
                start.Environment["IFM_RUST_UI_MODE"] = "backtesting";
                start.Environment["DOTNET_ENVIRONMENT"] = "Backtesting";
                start.Environment["IFM_BACKTEST_CONTROL_URL"] = $"http://127.0.0.1:{options.Port}";
                start.Environment["IFM_BACKTEST_CONTROL_TOKEN_FILE"] = options.ControlTokenPath;
                ui = Process.Start(start) ?? throw new InvalidOperationException("BACKTEST.HOST.UI_START_FAILED");
                uiJob.Assign(ui); lease.TrackChild(StackProcessIdentity.Capture(ui));
                uiExit = ui.WaitForExitAsync(); diagnostics.Record("UiStarted", ui: ui);
            }
            var stopped = app.WaitForShutdownAsync();
            if (uiExit is null) await stopped;
            else { await Task.WhenAny(stopped, uiExit); app.Lifetime.StopApplication(); await stopped; }
            return 0;
        }
        finally
        {
            // Join the session before releasing the shared physical owner.
            using var join = new CancellationTokenSource(options.WorkerStopTimeout);
            try { await app.Services.GetRequiredService<BacktestingResidentSession>().StopAndJoinAsync(join.Token); }
            finally
            {
                if (ui is not null)
                {
                    try
                    {
                        if (!ui.HasExited)
                        {
                            ui.CloseMainWindow();
                            try { await ui.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                            catch (TimeoutException) { if (!ui.HasExited) ui.Kill(true); await ui.WaitForExitAsync(); }
                        }
                    }
                    finally { await uiJob.TerminateAndJoinAsync(TimeSpan.FromSeconds(20)); ui.Dispose(); }
                }
            }
        }
    }
}
