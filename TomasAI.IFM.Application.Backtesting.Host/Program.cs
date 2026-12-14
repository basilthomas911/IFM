using System.Diagnostics;
using System.Net;
using System.Text.Json;
using NATS.Client.Core;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

return await BacktestingHostProgram.RunAsync(args);

internal static class BacktestingHostProgram
{
    public static async Task<int> RunAsync(string[] args)
    {
        if ((args.Length != 2 && (args.Length != 5 || args[2] != "--external-ui")) || args[0] != "--configuration" || !Path.IsPathFullyQualified(args[1]))
        { Console.Error.WriteLine("Usage: IFM.Backtesting.Host --configuration <absolute backend-owned configuration.json>"); return 2; }
        BacktestingHostLifecycleDiagnostics? diagnostics = null;
        try
        {
            var options = await BacktestingControlEvidence.ReadAsync<BacktestingHostOptions>(args[1], default);
            Validate(options);
            using var externalUi = OpenExternalUi(args, options);
            var externalUiIdentity = externalUi is null ? null : StackProcessIdentity.Capture(externalUi);
            using (var hostProcess = Process.GetCurrentProcess()) diagnostics = new(options.StateRoot, StackProcessIdentity.Capture(hostProcess));
            diagnostics.Record("ConfigurationValidated");
            if (externalUi is not null) diagnostics.Record("ExternalUiAttached", ui: externalUi);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Backtesting");
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Backtesting");
            using var secrets = JsonDocument.Parse(await BacktestingControlEvidence.ReadAsync(options.CredentialsPath, default));
            using var infrastructure = JsonDocument.Parse(await BacktestingControlEvidence.ReadAsync(options.InfrastructureEvidencePath, default));
            var instance = secrets.RootElement.GetProperty("instance").GetString()!;
            if (infrastructure.RootElement.GetProperty("Instance").GetString() != instance)
                throw new InvalidDataException("BACKTEST.HOST.INFRASTRUCTURE_FENCED");
            var containers = infrastructure.RootElement.GetProperty("Containers").EnumerateArray()
                .ToDictionary(row => row.GetProperty("Name").GetString()!, row => row.GetProperty("Id").GetString()!);
            Environment.SetEnvironmentVariable("POSTGRES_BACKTEST_KEY", JsonSerializer.Serialize(new
                { userid = "ifm_backtest_control", password = secrets.RootElement.GetProperty("pg-control").GetString() }));
            var token = (await File.ReadAllTextAsync(options.ControlTokenPath)).Trim();
            var access = new BacktestingControlHttpAccess(token);
            var catalog = await BacktestingControlEvidence.ReadAsync<BacktestingLocalInput[]>(options.InputsPath, default);
            var legacy = options.LegacyDevelopmentSessions.SelectMany(path => LegacyDevelopmentOwnership.Read(options.Workspace, path)).ToArray();
            using var lease = await StackSessionLease.AcquireForLaunchAsync(options.Workspace, StackMode.Backtesting,
                options.OwnershipDirectory, legacy, Environment.GetEnvironmentVariable, default);
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Backtesting", ContentRootPath = options.Workspace });
            builder.WebHost.ConfigureKestrel(server => { server.Listen(IPAddress.Loopback, options.Port); server.Limits.MaxRequestBodySize = 65536; });
            var pg = new NpgsqlConnectionStringBuilder { Host = "127.0.0.1", Port = 15432, Database = "ifm_backtest_control",
                Timeout = 5, CommandTimeout = 15 };
            builder.Services.AddBacktestingControlRuntime(pg.ConnectionString, new NatsAuthOpts
                { Username = "ifm_backtest_control", Password = secrets.RootElement.GetProperty("nats-control").GetString() });
            builder.Services.AddSingleton(options); builder.Services.AddSingleton(lease);
            builder.Services.AddSingleton<HostAdmission>();
            builder.Services.AddSingleton<IBacktestingRunAdmissionReadiness>(provider => provider.GetRequiredService<HostAdmission>());
            builder.Services.AddSingleton<BacktestingControlGateway>();
            builder.Services.AddSingleton<BacktestingFrozenInputPreparation>(provider => new(provider.GetRequiredService<BacktestingControlGateway>(), instance,
                options.StateRoot, containers, catalog));
            builder.Services.AddSingleton<IBacktestingControlInputPreparation>(provider => provider.GetRequiredService<BacktestingFrozenInputPreparation>());
            builder.Services.AddSingleton<IBacktestingResourceProcess>(new BacktestingResourceProcess(options.PythonExecutablePath, options.ResourceScriptPath,
                Path.GetDirectoryName(options.CredentialsPath)!, Path.Combine(options.StateRoot, "control", "resource-evidence"), TimeSpan.FromMinutes(3)));
            builder.Services.AddSingleton<BacktestingGenerationReset>();
            builder.Services.AddSingleton<IBacktestingWorkerProcess, BacktestingOwnedWorkerProcess>();
            builder.Services.AddSingleton<BacktestingProcessRunEffects>();
            builder.Services.AddSingleton<IBacktestingRunEffects>(provider => provider.GetRequiredService<BacktestingProcessRunEffects>());
            builder.Services.AddSingleton<BacktestingRunCoordinator>();
            builder.Services.AddSingleton<BacktestingRunSupervisor>(provider => new(provider.GetRequiredService<BacktestingControlGateway>(),
                provider.GetRequiredService<BacktestingRunCoordinator>(), joinBudget: options.WorkerStopTimeout + TimeSpan.FromSeconds(20)));
            builder.Services.AddSingleton<BacktestingControlOutput>();
            await using var app = builder.Build();
            BacktestingHostOwnership.UseOwnerFence(app, access, lease.Token);
            app.MapBacktestingControl(access);
            using var controllerProcess = Process.GetCurrentProcess();
            BacktestingHostOwnership.MapStop(app, access, lease.Token, StackProcessIdentity.Capture(controllerProcess),
                app.Lifetime.StopApplication, () => diagnostics.Record("HostStopRequested"));
            var runtime = app.Services.GetRequiredService<BacktestingControlRuntime>();
            await runtime.StartAsync(default);
            diagnostics.Record("AdministrativeRuntimeStarted");
            var supervisor = app.Services.GetRequiredService<BacktestingRunSupervisor>();
            using var controlStop = new CancellationTokenSource();
            var controller = supervisor.RunAsync(controlStop.Token);
            diagnostics.Record("SupervisorStarted", controller: controller);
            Task? uiExit = externalUi?.WaitForExitAsync(); Process? ui = null;
            using var uiJob = new BacktestingChildProcessJob();
            try
            {
                while (!supervisor.RecoveryCompleted)
                {
                    if (controller.IsCompleted) { await controller; throw new InvalidOperationException("BACKTEST.HOST.RECOVERY_INCOMPLETE"); }
                    await Task.Delay(50);
                }
                // Resolving immutable catalog files may fail without disabling
                // Stop/status. Admission stays false until every check succeeds.
                try
                {
                    await app.Services.GetRequiredService<BacktestingFrozenInputPreparation>().ListAsync(default);
                    app.Services.GetRequiredService<HostAdmission>().Qualify(supervisor);
                }
                catch (Exception error) when (error is IOException or BacktestingControlFailure)
                { /* Status/Stop remain available; admission stays explicitly unqualified. */ }
                await app.StartAsync();
                diagnostics.Record("HttpStarted", controller: controller);
                using var stoppingObservation = app.Lifetime.ApplicationStopping.Register(() => diagnostics.Record("ApplicationStopping", controller: controller));
                using var current = Process.GetCurrentProcess();
                var discovery = BacktestingHostOwnership.Discovery(options, lease, StackProcessIdentity.Capture(current), externalUiIdentity);
                var discoveryPath = Path.Combine(options.StateRoot, "control", "host.json"); Directory.CreateDirectory(Path.GetDirectoryName(discoveryPath)!);
                var temporary = discoveryPath + "." + Guid.NewGuid().ToString("N") + ".pending";
                await File.WriteAllBytesAsync(temporary, discovery); File.Move(temporary, discoveryPath, true);
                if (externalUi is null && options.UiExecutablePath is { } uiPath)
                {
                    var start = new ProcessStartInfo(uiPath) { UseShellExecute = false, CreateNoWindow = true,
                        WorkingDirectory = options.UiWorkingDirectory ?? Path.GetDirectoryName(uiPath)! };
                    BacktestingChildEnvironment.Sanitize(start);
                    start.Environment["IFM_RUST_UI_MODE"] = "backtesting";
                    start.Environment["DOTNET_ENVIRONMENT"] = "Backtesting";
                    start.Environment["IFM_BACKTEST_CONTROL_URL"] = $"http://127.0.0.1:{options.Port}";
                    start.Environment["IFM_BACKTEST_CONTROL_TOKEN_FILE"] = options.ControlTokenPath;
                    ui = Process.Start(start) ?? throw new InvalidOperationException("BACKTEST.HOST.UI_START_FAILED");
                    uiJob.Assign(ui);
                    lease.TrackChild(StackProcessIdentity.Capture(ui));
                    uiExit = ui.WaitForExitAsync();
                    diagnostics.Record("UiStarted", controller: controller, ui: ui);
                }
                var stopped = app.WaitForShutdownAsync();
                var finished = uiExit is null ? await Task.WhenAny(stopped, controller) : await Task.WhenAny(stopped, controller, uiExit);
                diagnostics.Record("ExitSelected", finished == controller ? "Controller" : finished == uiExit ? "Ui" : "HostShutdown",
                    controller, ui, finished == controller ? controller.Exception : finished == uiExit ? uiExit?.Exception : stopped.Exception);
                if (finished == controller) await controller;
                app.Lifetime.StopApplication();
                await stopped;
            }
            finally
            {
                // Join run writers before releasing either the control runtime
                // or shared mode ownership, even on UI/HTTP/controller failure.
                try
                {
                    diagnostics.Record("ControllerJoinStarted", controller: controller, ui: ui);
                    await controlStop.CancelAsync();
                    await controller.WaitAsync(options.WorkerStopTimeout + TimeSpan.FromSeconds(20));
                    diagnostics.Record("ControllerJoined", controller: controller, ui: ui);
                }
                finally
                {
                    try
                    {
                        if (ui is not null)
                        {
                            diagnostics.Record("UiJoinStarted", controller: controller, ui: ui);
                            try
                            {
                                if (!ui.HasExited)
                                {
                                    ui.CloseMainWindow();
                                    try { await ui.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                                    catch (TimeoutException) { if (!ui.HasExited) ui.Kill(true); await ui.WaitForExitAsync(); }
                                }
                            }
                            finally { await uiJob.TerminateAndJoinAsync(TimeSpan.FromSeconds(20)); diagnostics.Record("UiJoined", controller: controller, ui: ui); ui.Dispose(); }
                        }
                    }
                    finally { diagnostics.Record("RuntimeJoinStarted", controller: controller); await runtime.StopAsync(default); diagnostics.Record("RuntimeJoined", controller: controller); }
                }
            }
            diagnostics.Record("HostExited");
            return 0;
        }
        catch (Exception error)
        {
            diagnostics?.Record("HostFailed", failure: error);
            // Connection strings/credential material are never copied into a
            // launcher diagnostic. Detailed domain failures remain in receipts.
            var safeReason = error.Message.StartsWith("BACKTEST.", StringComparison.Ordinal) || error.Message.StartsWith("STACK.", StringComparison.Ordinal)
                ? error.Message.Replace('\r', ' ').Replace('\n', ' ')[..Math.Min(error.Message.Length, 512)] : error.GetType().Name;
            Console.Error.WriteLine("BACKTEST.HOST.START_OR_LIFECYCLE_FAILED: " + safeReason);
            return 1;
        }
    }

    static Process? OpenExternalUi(string[] args, BacktestingHostOptions options)
    {
        if (args.Length == 2) return null;
        if (!int.TryParse(args[3], out var pid) || !long.TryParse(args[4], out var ticks) || options.UiExecutablePath is null)
            throw new InvalidDataException("BACKTEST.SHELL.UI_IDENTITY_REQUIRED");
        var identity = new StackProcessIdentity(pid, ticks, Path.GetFullPath(options.UiExecutablePath));
        var process = Process.GetProcessById(pid);
        if (new StackProcessInspector().Inspect(identity) == ProcessIdentityStatus.Live) return process;
        process.Dispose();
        throw new InvalidDataException("BACKTEST.SHELL.UI_IDENTITY_CHANGED");
    }

    static void Validate(BacktestingHostOptions options)
    {
        if (options.Version != 1 || options.Port is < 1024 or > 65535 || options.WorkerReadinessTimeout <= TimeSpan.Zero
            || options.WorkerReadinessTimeout > TimeSpan.FromHours(2) || options.WorkerStopTimeout <= TimeSpan.Zero
            || options.WorkerStopTimeout > TimeSpan.FromMinutes(4) || options.LegacyDevelopmentSessions is null)
            throw new InvalidDataException("BACKTEST.HOST.CONFIGURATION_INVALID");
        foreach (var path in new[] { options.Workspace, options.StateRoot, options.OwnershipDirectory, options.CredentialsPath,
            options.InfrastructureEvidencePath, options.InputsPath, options.WorkerExecutablePath, options.PythonExecutablePath,
            options.ResourceScriptPath, options.ControlTokenPath }.Concat(options.LegacyDevelopmentSessions))
            if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException("BACKTEST.HOST.ABSOLUTE_PATH_REQUIRED");
        if (options.WorkerAssemblyPath is { } assembly && !Path.IsPathFullyQualified(assembly)
            || options.UiExecutablePath is { } ui && !Path.IsPathFullyQualified(ui)
            || options.UiWorkingDirectory is { } working && !Path.IsPathFullyQualified(working))
            throw new InvalidDataException("BACKTEST.HOST.ABSOLUTE_PATH_REQUIRED");
        // The resource adapter has a closed physical root, independently checked
        // again before mutation. Arbitrary filesystem/database roots are forbidden.
        if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.StateRoot)), "E:\\IFM\\Backtesting", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("BACKTEST.HOST.STATE_ROOT_NOT_APPROVED");
        var sharedOwnership = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TomasAI", "IFM", "StackOwnership");
        if (!string.Equals(Path.GetFullPath(options.OwnershipDirectory), Path.GetFullPath(sharedOwnership), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("BACKTEST.HOST.SHARED_OWNERSHIP_REQUIRED");
    }

    sealed class HostAdmission(BacktestingHostOptions options) : IBacktestingRunAdmissionReadiness
    {
        BacktestingRunSupervisor? supervisor;
        public void Qualify(BacktestingRunSupervisor owner) => supervisor = owner;
        public bool IsQualified => supervisor?.RecoveryCompleted == true && File.Exists(options.WorkerExecutablePath)
            && (options.WorkerAssemblyPath is null || File.Exists(options.WorkerAssemblyPath));
        public string? UnavailableReason => IsQualified ? null : "BACKTEST.WORKER.EXECUTABLE_OR_INPUT_PREPARATION_UNAVAILABLE";
    }
}
