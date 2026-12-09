using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.Core;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Actor;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Query.Actor;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

/// <summary>Real administrative actors, PostgreSQL and account-isolated NATS; no reset/replay/order effects are installed.</summary>
internal static class ControlRuntimeProbe
{
    public static async Task<int> RunAsync(string credentialPath, string outputPath, bool exerciseGenerationResources = false, Guid? resumeQualification = null)
    {
        var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(credentialPath))!;
        var checks = new List<string>();
        var status = "Failed";
        string? error = null;
        Guid? runId = null;
        string[] variables = ["DOTNET_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT", "POSTGRES_BACKTEST_KEY"];
        var prior = variables.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(exerciseGenerationResources ? 8 : 2));
        var token = deadline.Token;
        try
        {
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Backtesting");
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Backtesting");
            Environment.SetEnvironmentVariable("POSTGRES_BACKTEST_KEY", JsonSerializer.Serialize(new { userid = "ifm_backtest_control", password = credentials["pg-control"] }));
            var services = new ServiceCollection();
            services.AddBacktestingControlRuntime("Host=127.0.0.1;Port=15432;Database=ifm_backtest_control;Timeout=5;Command Timeout=10",
                new NatsAuthOpts { Username = "ifm_backtest_control", Password = credentials["nats-control"] });
            await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
            var runtime = provider.GetRequiredService<BacktestingControlRuntime>();
            IActorService? actorService = null;
            BacktestingRunId? ownedAttempt = null;
            GenerationResourceProbe? generationProbe = null;
            try
            {
                Require(!runtime.IsReady, "Control readiness cannot precede bootstrap completion.");
                await runtime.StartAsync(token);
                Require(runtime.IsReady && !runtime.TradingBusinessActivated, "Control bootstrap must not activate trading.");
                Require(provider.GetRequiredService<IActorRegistry>().ActorTypes.Length == 2, "Only the command and projected-query actors may be registered.");
                checks.Add("AdministrativeActorsBootstrappedWithoutTradingBusinessActivation");
                await using (var conflictingProvider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }))
                {
                    try
                    {
                        await conflictingProvider.GetRequiredService<BacktestingControlRuntime>().StartAsync(token);
                        throw new InvalidDataException("A second runtime acquired the same control endpoint.");
                    }
                    catch (InvalidOperationException conflict) when (conflict.Message == "BACKTEST.CONTROL.ENDPOINT_ALREADY_OWNED") { }
                }
                checks.Add("ConcurrentControlRuntimeRefusedBeforeSchemaOrConsumerStartup");
                var actors = actorService = provider.GetRequiredService<IActorService>();
                var queryId = new BacktestingRunId(Guid.NewGuid());
                GetSystemAdminBacktestingStatusQuery Status() => new()
                {
                    EntityId = queryId, Subject = new(ActorType.Query, SystemAdminBacktestingRunQueryActor.Actor,
                        GetSystemAdminBacktestingStatusQuery.Verb, queryId.Format())
                };
                var initial = await actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Status(), token);
                if (resumeQualification is { } resumeId)
                {
                    Require(exerciseGenerationResources && initial.Success && initial.Value?.ActiveRun is { } active &&
                        active.Id.Value == resumeId && active.Stage == BacktestingRunStage.Quiesced && active.Generation == 1 && active.Revision == 2 &&
                        active.InfrastructureInstance == credentials["instance"] && active.RequestSha256 == new string('a', 64),
                        "Only the explicitly identified quiesced resource qualification can be resumed.");
                    var activeReceipt = initial.Value!.ActiveRun!;
                    var recovered = await GenerationResourceProbe.CreateAsync(credentialPath, outputPath, credentials["instance"], resumeId, token);
                    Require(activeReceipt.TargetRegistrySha256 == recovered.ManifestSha256 && activeReceipt.EvidenceSha256 == recovered.QuiescenceSha256,
                        "Qualification source evidence differs from the committed receipt.");
                    ownedAttempt = activeReceipt.Id; runId = resumeId; generationProbe = recovered;
                    await recovered.VerifyAsync(checks, token);
                    checks.Add("ExplicitResourceQualificationRecoveryAndRepeatResetVerified");
                    goto QualificationFinished;
                }
                Require(initial.Success && initial.Value is { ActiveRun: null }, "Qualification requires an idle control store.");
                checks.Add("IdleStatusQueryRoundTripThroughNatsActor");
                var id = new BacktestingRunId(Guid.NewGuid()); runId = id.Value; ownedAttempt = id;
                generationProbe = exerciseGenerationResources
                    ? await GenerationResourceProbe.CreateAsync(credentialPath, outputPath, credentials["instance"], id.Value, token)
                    : null;
                var start = new StartSystemAdminBacktestingRunCommand
                {
                    CommandId = Guid.NewGuid(), EntityId = id, OperationId = Guid.NewGuid(), Generation = 1,
                    RequestSha256 = new('a', 64), TargetRegistrySha256 = generationProbe?.ManifestSha256 ?? new('b', 64), EvidenceSha256 = new('c', 64),
                    InfrastructureInstance = credentials["instance"], RequestedAtUtc = DateTimeOffset.UtcNow,
                    PredecessorFenceRequired = true, PreviousRunId = initial.Value!.CurrentRun?.Id.Value,
                    PreviousTargetSha256 = initial.Value.CurrentRun?.TargetRegistrySha256 ?? "",
                    Detail = "Administrative actor qualification only; no reset/replay/order effect subscriber installed.",
                    Subject = new(ActorType.Command, SystemAdminBacktestingRunCommandActor.Actor, StartSystemAdminBacktestingRunCommand.Verb, id.Format())
                };
                var accepted = await actors.SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(start, id, token);
                Require(accepted.Success, "Control Start receipt was not committed.");
                GetSystemAdminBacktestingRunQuery GetRun() => new()
                {
                    EntityId = id, Subject = new(ActorType.Query, SystemAdminBacktestingRunQueryActor.Actor, GetSystemAdminBacktestingRunQuery.Verb, id.Format())
                };
                var read = await actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(GetRun(), token);
                Require(read.Success && read.Value is { Revision: 1, Stage: BacktestingRunStage.Accepted }, "Accepted receipt must be queryable after acknowledgement.");
                checks.Add("AcceptedSourceAndProjectionCommitBeforeCommandAcknowledgement");
                var duplicate = await actors.SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(start with { CommandId = Guid.NewGuid() }, id, token);
                Require(duplicate.Success, "Duplicate operation must resolve its original attempt.");
                read = await actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(GetRun(), token);
                Require(read.Success && read.Value is { Revision: 1 }, "Duplicate Start must not append another lifecycle transition.");
                checks.Add("RepeatedStartReturnsOriginalAttemptWithoutSecondTransition");
                var revision = 1L;
                if (generationProbe is not null)
                {
                    var quiesced = new RecordSystemAdminBacktestingRunQuiescenceCommand
                    {
                        CommandId = Guid.NewGuid(), EntityId = id, Generation = 1, ExpectedRevision = 1,
                        EvidenceSha256 = generationProbe.QuiescenceSha256, RequestedAtUtc = DateTimeOffset.UtcNow,
                        Detail = "Controlled resource qualification: this generation has no API/native/emulator workers or domain stores.",
                        Subject = new(ActorType.Command, SystemAdminBacktestingRunCommandActor.Actor,
                            RecordSystemAdminBacktestingRunQuiescenceCommand.Verb, id.Format())
                    };
                    Require((await actors.SendAsync<RecordSystemAdminBacktestingRunQuiescenceCommand, BacktestingRunId>(quiesced, id, token)).Success,
                        "Resource operations require committed quiescence.");
                    revision = 2;
                    await generationProbe.VerifyAsync(checks, token);
                    checks.Add("FreshGenerationResourcesAndRepeatResetVerifiedWithoutTradingWorkers");
                }
                var finish = new FailSystemAdminBacktestingRunCommand
                {
                    CommandId = Guid.NewGuid(), EntityId = id, Generation = 1, ExpectedRevision = revision,
                    EvidenceSha256 = new('d', 64), RequestedAtUtc = DateTimeOffset.UtcNow,
                    Detail = "Qualification complete; intentionally terminated without a reset, replay or trading worker.",
                    Subject = new(ActorType.Command, SystemAdminBacktestingRunCommandActor.Actor, FailSystemAdminBacktestingRunCommand.Verb, id.Format())
                };
                Require((await actors.SendAsync<FailSystemAdminBacktestingRunCommand, BacktestingRunId>(finish, id, token)).Success,
                    "Qualification attempt must be terminal before releasing the control runtime.");
                var final = await actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Status(), token);
                Require(final.Success && final.Value is { ActiveRun: null } && !runtime.TradingBusinessActivated, "Control store must return to idle without trading activation.");
                checks.Add("TerminalReceiptReleasesActiveSlotWithoutTradingActivation");
                Require(final.Value!.CurrentRun is { Stage: BacktestingRunStage.Failed } current && current.Id == id,
                    "Terminal current receipt must remain visible after releasing the active slot.");
                checks.Add("TerminalCurrentReceiptRetainedByAtomicPointer");
                await runtime.StopAsync(token); actorService = null;
                await using (var reopenedProvider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }))
                {
                    var reopened = reopenedProvider.GetRequiredService<BacktestingControlRuntime>();
                    try
                    {
                        await reopened.StartAsync(token);
                        var restored = await reopenedProvider.GetRequiredService<IActorService>()
                            .RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Status(), token);
                        Require(restored.Success && restored.Value is { ActiveRun: null, CurrentRun: { Stage: BacktestingRunStage.Failed } terminal }
                            && terminal.Id == id && terminal.Revision == final.Value.CurrentRun!.Revision && !reopened.TradingBusinessActivated,
                            "Control restart must recover the same terminal receipt without activating trading.");
                        checks.Add("ControlRestartPreservesTerminalCurrentReceiptWithoutRunWorker");
                    }
                    finally { await reopened.StopAsync(token); }
                }
                QualificationFinished:;
            }
            finally
            {
                using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                if (actorService is not null && ownedAttempt is { } owned && (generationProbe is null || generationProbe.CleanupCompleted))
                {
                    var read = await actorService.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(new()
                    {
                        EntityId = owned, Subject = new(ActorType.Query, SystemAdminBacktestingRunQueryActor.Actor,
                            GetSystemAdminBacktestingRunQuery.Verb, owned.Format())
                    }, shutdown.Token);
                    if (read.Success && read.Value is { } receipt && receipt.Stage is not (BacktestingRunStage.Failed or BacktestingRunStage.Stopped or BacktestingRunStage.Completed))
                    {
                        var cleanup = new FailSystemAdminBacktestingRunCommand
                        {
                            CommandId = Guid.NewGuid(), EntityId = owned, Generation = receipt.Generation, ExpectedRevision = receipt.Revision,
                            EvidenceSha256 = new('d', 64), RequestedAtUtc = DateTimeOffset.UtcNow,
                            Detail = "Administrative qualification cleanup; no reset/replay/order subscriber is installed.",
                            Subject = new(ActorType.Command, SystemAdminBacktestingRunCommandActor.Actor, FailSystemAdminBacktestingRunCommand.Verb, owned.Format())
                        };
                        Require((await actorService.SendAsync<FailSystemAdminBacktestingRunCommand, BacktestingRunId>(cleanup, owned, shutdown.Token)).Success,
                            "Owned qualification receipt could not be terminated.");
                    }
                }
                await runtime.StopAsync(shutdown.Token);
            }
            checks.Add("AdministrativeRuntimeShutdownCompleted");
            status = "Passed";
        }
        catch (Exception failure)
        {
            error = failure.ToString();
            foreach (var value in credentials.Values) error = error.Replace(value, "[redacted]", StringComparison.Ordinal);
            if (error.Length > 6000) error = error[..6000];
        }
        finally { foreach (var value in prior) Environment.SetEnvironmentVariable(value.Key, value.Value); }
        return await FinishReportAsync();

        async Task<int> FinishReportAsync()
        {
        var report = new { Status = status, RunId = runId, Checks = checks, Error = error,
            RetainedHistory = "Minimal qualification control receipts only", TradingWorkersStarted = false, FinancialDataChanged = false };
        var output = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(report));
        return status == "Passed" ? 0 : 1;
        }
    }

    static void Require(bool value, string message) { if (!value) throw new InvalidDataException(message); }
}
