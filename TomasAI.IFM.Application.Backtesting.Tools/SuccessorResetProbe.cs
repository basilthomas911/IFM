using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.Core;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

/// <summary>Real empty-generation reset qualification. No trading worker,
/// market subscription, strategy, financial actor or provider is started.</summary>
internal static class SuccessorResetProbe
{
    public static async Task<int> RunAsync(string credentialsPath, string reportPath, string python, string? referenceDataset = null, bool verifyMarket = false, bool verifyActors = false, string? historyManifest = null)
    {
        var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(credentialsPath))!;
        var evidence = Path.GetDirectoryName(Path.GetFullPath(reportPath))!;
        var checks = new List<string>(); string? failure = null;
        var variables = new[] { "DOTNET_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT", "POSTGRES_BACKTEST_KEY" };
        var saved = variables.ToDictionary(v => v, Environment.GetEnvironmentVariable);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(historyManifest is not null ? 45 : verifyActors ? 22 : verifyMarket ? 15 : 10)); var token = deadline.Token;
        try
        {
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Backtesting");
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Backtesting");
            Environment.SetEnvironmentVariable("POSTGRES_BACKTEST_KEY", JsonSerializer.Serialize(new { userid = "ifm_backtest_control", password = credentials["pg-control"] }));
            var services = new ServiceCollection().AddBacktestingControlRuntime(
                "Host=127.0.0.1;Port=15432;Database=ifm_backtest_control;Timeout=5;Command Timeout=10",
                new NatsAuthOpts { Username = "ifm_backtest_control", Password = credentials["nats-control"] });
            await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
            var runtime = provider.GetRequiredService<BacktestingControlRuntime>(); await runtime.StartAsync(token);
            var actors = provider.GetRequiredService<IActorService>();
            var gateway = new BacktestingControlGateway(actors, runtime, new Unqualified());
            GenerationResourceProbe? current = null; BacktestingRun? run = null;
            var process = new BacktestingResourceProcess(python,
                Path.Combine(Directory.GetCurrentDirectory(), "scripts/Backtesting/Manage-BacktestingRunResources.py"),
                Path.GetDirectoryName(Path.GetFullPath(credentialsPath))!, evidence, TimeSpan.FromMinutes(5));
            var reset = new BacktestingGenerationReset(process);
            async Task<BacktestingRun> AcceptAsync(GenerationResourceProbe resources)
            {
                // Deliberately bypass product admission only in this explicitly
                // labelled resource qualification, using normal admin actors.
                var id = new BacktestingRunId(resources.Targets.Identity.RunId);
                var predecessor = (await gateway.GetStatusAsync(token)).CurrentRun;
                var command = new StartSystemAdminBacktestingRunCommand { CommandId = Guid.NewGuid(), EntityId = id,
                    OperationId = Guid.NewGuid(), Generation = 1, RequestSha256 = new('a', 64),
                    TargetRegistrySha256 = resources.ManifestSha256, EvidenceSha256 = resources.ManifestSha256,
                    InfrastructureInstance = credentials["instance"], RequestedAtUtc = DateTimeOffset.UtcNow,
                    PredecessorFenceRequired = true, PreviousRunId = predecessor?.Id.Value,
                    PreviousTargetSha256 = predecessor?.TargetRegistrySha256 ?? "",
                    Detail = "Concrete resource reset qualification only; no business worker or trading admission.",
                    Subject = new(ActorType.Command, StartSystemAdminBacktestingRunCommand.Actor, StartSystemAdminBacktestingRunCommand.Verb, id.Format()) };
                Require((await actors.SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(command, id, token)).Success, "Start was rejected.");
                var q = new RecordSystemAdminBacktestingRunQuiescenceCommand { CommandId = Guid.NewGuid(), EntityId = id, Generation = 1,
                    ExpectedRevision = 1, EvidenceSha256 = resources.QuiescenceSha256, RequestedAtUtc = DateTimeOffset.UtcNow,
                    Detail = "No business workers have been created in this resource-only qualification.",
                    Subject = new(ActorType.Command, RecordSystemAdminBacktestingRunQuiescenceCommand.Actor, RecordSystemAdminBacktestingRunQuiescenceCommand.Verb, id.Format()) };
                Require((await actors.SendAsync<RecordSystemAdminBacktestingRunQuiescenceCommand, BacktestingRunId>(q, id, token)).Success, "Quiescence was rejected.");
                return await gateway.GetRunAsync(id, token);
            }
            async Task FinishAsync(BacktestingRun value, CancellationToken cancellation)
            {
                var command = new FailSystemAdminBacktestingRunCommand { CommandId = Guid.NewGuid(), EntityId = value.Id, Generation = value.Generation,
                    ExpectedRevision = value.Revision, EvidenceSha256 = value.EvidenceSha256, RequestedAtUtc = DateTimeOffset.UtcNow,
                    Detail = "Resource-only qualification ended intentionally without preparation, replay, financial actors or orders.",
                    Subject = new(ActorType.Command, FailSystemAdminBacktestingRunCommand.Actor, FailSystemAdminBacktestingRunCommand.Verb, value.Id.Format()) };
                Require((await actors.SendAsync<FailSystemAdminBacktestingRunCommand, BacktestingRunId>(command, value.Id, cancellation)).Success, "Qualification finish was rejected.");
            }
            try
            {
                Require((await gateway.GetStatusAsync(token)).ActiveRun is null, "An active control run already exists.");
                current = await GenerationResourceProbe.CreateAsync(credentialsPath, reportPath, credentials["instance"], Guid.NewGuid(), token);
                run = await AcceptAsync(current);
                var receiptPath = Path.Combine(evidence, "generation-manifests", run.Id.Value.ToString("N") + ".reset.json");
                var effect = BacktestingRunEffect.Create(run, "Quiesced");
                var first = await reset.ResetAsync(effect, current.ManifestPath, null, receiptPath, token); first.Require(effect);
                if (referenceDataset is not null)
                {
                    await VerifyReferenceChildAsync(current, referenceDataset, credentialsPath,
                        Path.Combine(evidence, verifyActors ? Path.GetFileNameWithoutExtension(reportPath) + ".worker.json" : verifyMarket ? "genuine-es-session-reference-and-market-proof.json" : "genuine-es-session-reference-proof.json"), token, verifyMarket, verifyActors, historyManifest);
                    checks.Add(verifyActors ? "FullApiActorsBootstrappedAgainstFreshRestrictedRunStoresWithoutBusinessActivation"
                        : "GenuineNativeEsDefinitionPersistedAndRecoveredThroughNormalRunDbContextAndTypedHostOperation");
                }
                var oldSecrets = await current.SecretsAsync(token);
                await current.ExerciseOwnedStoresAsync(oldSecrets, token);
                await File.WriteAllTextAsync(Path.Combine(current.Targets.MutableDirectory, "previous-owned-marker.txt"), "qualification", token);
                checks.Add("ConcreteAdapterPreparedDedicatedPostgresScyllaNatsAndOwnedFiles");
                var previous = current;
                await FinishAsync(run, token); run = null;
                current = await GenerationResourceProbe.CreateAsync(credentialsPath, reportPath, credentials["instance"], Guid.NewGuid(), token, previous);
                run = await AcceptAsync(current);
                effect = BacktestingRunEffect.Create(run, "Quiesced");
                receiptPath = Path.Combine(evidence, "generation-manifests", run.Id.Value.ToString("N") + ".reset.json");
                var second = await reset.ResetAsync(effect, current.ManifestPath, previous.ManifestPath, receiptPath, token);
                Require(!Directory.Exists(previous.Targets.MutableDirectory), "Previous generation files survived retirement.");
                await previous.RequireOldPostgresDeniedAsync(oldSecrets, token);
                await previous.RequireOldScyllaDeniedAsync(oldSecrets, token);
                await previous.RequireOldNatsDeniedAsync(oldSecrets, token);
                checks.Add("AcceptedQuiescedSuccessorRetiredOnlyExplicitTerminalPredecessorAndRevokedItsCredentials");
                Require(second == await reset.ResetAsync(effect, current.ManifestPath, previous.ManifestPath, receiptPath, token), "Lost actor acknowledgement changed the reset receipt.");
                checks.Add("DurableCompletionReconcilesLostActorAcknowledgementWithoutAnotherReset");
                var status = await gateway.GetStatusAsync(token);
                Require(status.CurrentRun?.Id == run.Id && status.CurrentRun.Stage == BacktestingRunStage.Quiesced && !runtime.TradingBusinessActivated,
                    "Reset changed control state or activated trading.");
                checks.Add("ControlActorsCurrentPointerAndMessagingSurvivedBothResourceGenerations");
            }
            finally
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                // Preserve a Quiesced receipt if resource cleanup fails, making
                // ambiguity visible and permitting an explicit identified audit.
                if (current is not null && run is not null)
                { await current.ManageAsync("retire", cleanup.Token); await FinishAsync(run, cleanup.Token); }
                await runtime.StopAsync(cleanup.Token);
            }
        }
        catch (Exception error)
        {
            failure = error.ToString(); foreach (var secret in credentials.Values) failure = failure.Replace(secret, "[redacted]", StringComparison.Ordinal);
            if (failure.Length > 6000) failure = failure[..6000];
        }
        finally { foreach (var variable in saved) Environment.SetEnvironmentVariable(variable.Key, variable.Value); }
        var report = new { Status = failure is null ? "Passed" : "Failed", Scope = "ConcreteSuccessorResourceResetOnly",
            Checks = checks, Error = failure, TradingWorkersStarted = false, OrdersCreated = false, PaidData = false };
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(report)); return failure is null ? 0 : 1;
    }
    sealed class Unqualified : IBacktestingRunAdmissionReadiness
    { public bool IsQualified => false; public string? UnavailableReason => "Resource qualification never enables trading admission."; }
    static void Require(bool condition, string reason) { if (!condition) throw new InvalidDataException(reason); }

    static async Task VerifyReferenceChildAsync(GenerationResourceProbe resources, string dataset, string credentials,
        string report, CancellationToken token, bool verifyMarket, bool verifyActors, string? historyManifest)
    {
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { typeof(SuccessorResetProbe).Assembly.Location,
            historyManifest is not null ? "verify-run-historical-startup" : verifyActors ? "verify-run-actor-bootstrap" : verifyMarket ? "verify-replay-session-reference-and-market" : "verify-replay-session-reference", dataset,
            resources.ManifestPath, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(credentials))!, "generations",
                Path.GetFileName(resources.Targets.MutableDirectory) + ".json"), report }) start.ArgumentList.Add(argument);
        if (historyManifest is not null) start.ArgumentList.Add(historyManifest);
        using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("Reference child did not start.");
        var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(token); }
        catch
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20)); throw;
        }
        await Task.WhenAll(output, errors).WaitAsync(TimeSpan.FromSeconds(20));
        Require(process.ExitCode == 0, "Genuine reference child failed; inspect its redacted report.");
    }
}
