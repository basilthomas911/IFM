using System.Diagnostics;
using System.Net;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Security.Cryptography;

/// <summary>Resident composition. Startup loads prepared market inputs and, when released,
/// prepares or reuses the clean financial seed. A trading Run is never started by startup.</summary>
internal static class BacktestingResidentHost
{
    internal static void ConfigureServices(IServiceCollection services)
    { services.AddBacktestingResidentSession(); services.AddBacktestingPreparedResidentLoader();
      services.AddSingleton<IBacktestingPreparedResidentRunnerFactory, TomasAI.IFM.Application.Backtesting.Resident.Runner.BacktestingPreparedWorkflowRunnerFactory>(); }

    internal static BacktestingResidentStorageSetup ConfigureServices(IServiceCollection services,
        BacktestingHostOptions options, Func<string, string?> environment)
    {
      ConfigureServices(services);
      if(options.FinancialExecutionReleased&&string.IsNullOrWhiteSpace(options.FinancialSetupPath))
        throw new InvalidDataException("BACKTEST.FINANCIAL.SAVED_NORMAL_SETUP_REQUIRED");
      if(options.FinancialSetupPath is{} path){
        if(!Path.IsPathFullyQualified(path)||new FileInfo(path).Length is <1 or >67108864)
          throw new InvalidDataException("BACKTEST.FINANCIAL.BOUNDED_BACKEND_SETUP_PATH_REQUIRED");
        var saved=ReadSavedFinancialSetup(File.ReadAllBytes(path));
        if(!string.Equals(Path.GetFullPath(saved.Workspace),Path.GetFullPath(options.Workspace),StringComparison.OrdinalIgnoreCase))
          throw new InvalidDataException("BACKTEST.FINANCIAL.SAVED_WORKSPACE_MISMATCH");
        var resources=options.FinancialResourcesPath is{} resourcePath?BacktestingResidentFinancialResources.FromFile(resourcePath):null;
        if(resources is not null){resources.BindSetup(saved);services.AddSingleton(resources);}
        var creator=new BacktestingPreparedRamNormalGraphCreator(saved,options.FinancialExecutionReleased,
          resources is null?null:resources.PrepareAsync);
        services.RemoveAll<IBacktestingPreparedResidentRunnerFactory>();
        var startup=resources is not null&&options.FinancialExecutionReleased?new BacktestingResidentFinancialStartup(saved,true,resources):null;
        if(startup is not null)services.AddSingleton(startup);
        services.AddSingleton<IBacktestingPreparedResidentRunnerFactory>(new BacktestingResidentFinancialScopeFactory(
          new(options.FinancialExecutionReleased,saved.FinancialSettings,Host:saved),options.FinancialExecutionReleased,
          startup is null?creator.CreateAsync:startup.CreateAsync));
      }
      var storage=BacktestingResidentStorage.Configure(services,options,environment);
      if(storage.Configured){
        services.AddSingleton<BacktestingResidentPostgresResultStore>(p=>new(p.GetRequiredService<Npgsql.NpgsqlDataSource>()){
          ResourceProfilePath=options.FinancialResourcesPath,
          ResourceProfileSha256=options.FinancialResourcesPath is{} profile?Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(profile))):null
        });
        services.AddSingleton<IBacktestingResidentResultStore>(p=>p.GetRequiredService<BacktestingResidentPostgresResultStore>());
        services.AddSingleton<IBacktestingResidentSavedResultStore>(p=>p.GetRequiredService<BacktestingResidentPostgresResultStore>());
        BacktestingResidentSavedQueries.Register(services,options);
      }
      // Normal Save commits a small immutable database record. Full file encoding is
      // retained only behind the separately requested optional Export operation.
      services.AddSingleton<IBacktestingResidentExportStore>(_=>new BacktestingResidentResultsFileStore(Path.Combine(options.StateRoot,"results","resident")));
      return storage;
    }

    // Existing authoring writes PascalCase; snapshot boundaries write camelCase. Both are the
    // same typed contract. Unknown members, numeric enums and invalid financial settings stay rejected.
    internal static BacktestingPreparedFinancialHostSetup ReadSavedFinancialSetup(ReadOnlySpan<byte> bytes)
    {
      var json=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailySnapshotJson.CreateOptions();
      json.PropertyNameCaseInsensitive=true;
      var saved=System.Text.Json.JsonSerializer.Deserialize<BacktestingPreparedFinancialHostSetup>(bytes,json)
        ??throw new InvalidDataException("BACKTEST.FINANCIAL.SAVED_NORMAL_SETUP_REQUIRED");
      saved.Validate();return saved;
    }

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
        BacktestingResidentSavedQueries.Map(app);
        using var current = Process.GetCurrentProcess();
        BacktestingHostOwnership.MapStop(app, access, lease.Token, StackProcessIdentity.Capture(current),
            app.Lifetime.StopApplication, () => diagnostics.Record("HostStopRequested"));
        Process? ui = null;
        using var uiJob = new BacktestingChildProcessJob();
        try
        {
            if(app.Services.GetService<BacktestingResidentFinancialResources>() is{} resources)
                await resources.InitializeAsync(app.Lifetime.ApplicationStopping).ConfigureAwait(false);
            if(app.Services.GetService<BacktestingResidentPostgresResultStore>() is{} results)
            {
                await results.InitializeAsync(app.Lifetime.ApplicationStopping).ConfigureAwait(false);
                diagnostics.Record("ResidentResultStoreReady");
            }
            await app.StartAsync();
            diagnostics.Record("ResidentControlStarted");
            await LoadPreparedAsync(app.Services, storage, app.Lifetime.ApplicationStopping);
            diagnostics.Record("ResidentSavedDataLoadFinished");
            if(app.Services.GetService<BacktestingResidentFinancialStartup>() is{} financialStartup)
            {
                diagnostics.Record("ResidentFinancialStartupStarted");
                using var preparation=app.Services.GetRequiredService<BacktestingResidentSession>().AcquireConfigurationChange();
                var prepared=app.Services.GetRequiredService<BacktestingPreparedResidentLoader>().Current
                    ??throw new InvalidDataException("BACKTEST.FINANCIAL.SAVED_PREPARED_INPUT_REQUIRED_AT_STARTUP");
                await financialStartup.PrepareAsync(prepared,app.Lifetime.ApplicationStopping).ConfigureAwait(false);
                diagnostics.Record("ResidentFinancialStartupReady");
            }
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
            try
            {
                await app.Services.GetRequiredService<BacktestingResidentSession>().StopAndJoinAsync(join.Token);
                // Session shutdown includes its independent audit owners. Never dispose the
                // shared financial graph before those original Run consumers have joined.
                if (app.Services.GetService<BacktestingResidentFinancialStartup>() is { } financialStartup)
                {
                    diagnostics.Record("ResidentFinancialShutdownStarted");
                    await financialStartup.DisposeAsync().ConfigureAwait(false);
                    diagnostics.Record("ResidentFinancialShutdownJoined");
                }
            }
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
