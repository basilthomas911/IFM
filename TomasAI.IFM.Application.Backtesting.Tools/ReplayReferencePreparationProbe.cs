using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb.Schema;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.MarketDataDb.Schema;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Shared.Identity;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

/// <summary>Separate runtime-credential process: genuine native definitions and
/// the ordinary PostgreSQL assignment context, no actor/trading activation.</summary>
internal static class ReplayReferencePreparationProbe
{
    public static async Task<int> RunAsync(string datasetPath, string targetPath, string metadataPath, string reportPath, bool verifyMarket = false)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(verifyMarket ? 8 : 3)); var token = deadline.Token;
        string? error = null; object? result = null; var secrets = new List<string>();
        var variables = new[] { "DOTNET_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT", "POSTGRES_BACKTEST_KEY" };
        var saved = variables.ToDictionary(v => v, Environment.GetEnvironmentVariable);
        try
        {
            var manifestBytes = await File.ReadAllBytesAsync(targetPath, token);
            if (manifestBytes.Length > 65536) throw new InvalidDataException("Target manifest exceeds its bound.");
            using var manifest = JsonDocument.Parse(manifestBytes);
            var target = manifest.RootElement.GetProperty("Targets"); var identity = target.GetProperty("Identity");
            var generation = new ReplayGeneration(identity.GetProperty("RunId").GetGuid(), identity.GetProperty("Generation").GetInt64());
            var instance = target.GetProperty("InfrastructureInstance").GetString()!;
            var targets = new BacktestingRunTargets(generation, instance, "E:/IFM/Backtesting");
            targets.RequirePostgresTarget(target.GetProperty("PostgresDatabase").GetString()!);
            if (target.GetProperty("RuntimePrincipal").GetString() != targets.RuntimePrincipal)
                throw new InvalidDataException("Foreign runtime principal.");
            using var metadata = JsonDocument.Parse(await File.ReadAllBytesAsync(metadataPath, token));
            using var marker = JsonDocument.Parse(metadata.RootElement.GetProperty("Owner").GetString()!);
            if (metadata.RootElement.GetProperty("State").GetString() != "Prepared"
                || marker.RootElement.GetProperty("Instance").GetString() != instance
                || marker.RootElement.GetProperty("RunId").GetGuid() != generation.RunId
                || marker.RootElement.GetProperty("Generation").GetInt64() != generation.Generation
                || marker.RootElement.GetProperty("TargetSha256").GetString() != Convert.ToHexStringLower(SHA256.HashData(manifestBytes)))
                throw new InvalidDataException("Reference preparation requires the exact prepared resource owner.");
            var password = metadata.RootElement.GetProperty("Secrets").GetProperty("pg").GetString()!; secrets.Add(password);
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Backtesting");
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Backtesting");
            Environment.SetEnvironmentVariable("POSTGRES_BACKTEST_KEY", JsonSerializer.Serialize(new { userid = targets.RuntimePrincipal, password }));
            var dataset = JsonSerializer.Deserialize<ReplayEsDataset>(await File.ReadAllBytesAsync(datasetPath, token))!;
            var clock = new ReplayTimeProvider(dataset.InitialHistoryStartUtc, generation);
            await using var library = await VerifiedReplayArchive.OpenAsync(dataset.NativeLibrary.Path, dataset.NativeLibrary.Bytes, dataset.NativeLibrary.Sha256, token);
            await using var original = await VerifiedReplayArchive.OpenAsync(dataset.OriginalDefinitions.Path, dataset.OriginalDefinitions.Bytes, dataset.OriginalDefinitions.Sha256, token);
            if (dataset.OriginalDefinitions.Sha256 != dataset.Definitions.SourceSha256) throw new InvalidDataException("Original definitions differ.");
            await using var parser = new NativeMarketDataRuntime(dataset.NativeLibrary.Path);
            var definitions = await ReplayDefinitionPreparation.ReadAsync(parser, dataset.Definitions, clock.GetUtcNow(), token);
            var options = new DatabentoMarketDataRuntimeOptions { FeedOptions = DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development, "GLBX.MDP3"),
                Contracts = [new DatabentoContractRegistration { DomainContractId = dataset.Contract, ProviderContractName = dataset.ProviderSymbol,
                    Dataset = "GLBX.MDP3", AssetTypeId = AssetTypeId.Futures, OnTheRun = true }] };
            var catalog = await ReplayDefinitionPreparation.CreateCatalogAsync(parser, definitions, options, clock, token);
            var contract = catalog.FindFutures(dataset.Contract) ?? throw new InvalidDataException("ES source definition is missing.");
            var settings = new DbConnectionSettings().Add(MarketDataServiceDbContext.MarketDataServiceDbConnection,
                $"Host=127.0.0.1;Port=15432;Database={targets.PostgresDatabase};Timeout=5;Command Timeout=10", "System.Data.Postgres");
            var database = new MarketDataServiceDbContext(settings, NullLogger<DbProvider>.Instance);
            await new MarketDataServiceSchemaDb(settings, NullLogger<DbProvider>.Instance)
                .CreateAsync(["market_data_service", "futures_rollover_contract_assignment"], token);
            var registry = new DatabentoContractRegistrationRegistry([], options);
            using (var preparation = new ReplayEsSessionPreparation(clock, dataset.ValueDate, contract, database, registry))
            {
                var rows = await preparation.PrepareAsync(dataset.ValueDate, token);
                RequiredFuturesContractSet.ReplayEsDaily.Require(rows, clock);
                if (!registry.TryGetOnTheRunFuturesContract("ES", out var published) || published != rows.Single())
                    throw new InvalidDataException("Registry did not publish the committed exact native source.");
            }
            var before = (await database.ListAssignmentsAsync(token)).Single();
            var restartedRegistry = new DatabentoContractRegistrationRegistry([], options);
            using var restarted = new ReplayEsSessionPreparation(clock, dataset.ValueDate, contract, database, restartedRegistry);
            // Exercise the existing typed Host operation using a genuine local
            // warmup source as required by that adapter's construction contract.
            await using var originalWarmup = await VerifiedReplayArchive.OpenAsync(dataset.OriginalWarmup.Path,
                dataset.OriginalWarmup.Bytes, dataset.OriginalWarmup.Sha256, token);
            var warmup = await ReplayWarmupBarArchive.OpenAsync(dataset.Warmup, clock, token);
            var host = new ReplaySeedHostServices(clock, [warmup], new CmeFuturesMarketSessionCalendar(), restarted);
            var again = await host.PrepareSessionAsync(dataset.ValueDate, token);
            var after = (await database.ListAssignmentsAsync(token)).Single();
            if (before != after || after.RowVersion != 1 || again.Single().ContractId != contract.ContractId
                || !restartedRegistry.TryGetOnTheRunFuturesContract("ES", out var restored) || restored != again.Single())
                throw new InvalidDataException("Reference restart rewrote or changed the committed role.");
            result = new { generation.RunId, generation.Generation, Contract = contract.ContractId, after.RowVersion,
                contract.MultiplierValue, contract.TickSize, contract.Dataset, SourceDefinitionHash = dataset.OriginalDefinitions.Sha256,
                PreservedProviderEvidence = restored.EvidenceId == contract.EvidenceId, VxAssignmentsRequired = false,
                NormalAssignmentPersistence = true, RestartReusedCommittedAssignment = true };
            if (verifyMarket)
            {
                var connection = $"Host=127.0.0.1;Port=15432;Database={targets.PostgresDatabase};Timeout=5;Command Timeout=10";
                settings.Add(MarketDataDbContext.MarketDataDbConnection, connection, "System.Data.Postgres");
                var schema = new MarketDataSchemaDb(settings, NullLogger<DbProvider>.Instance);
                await schema.CreateAsync(["market_data"], token);
                await new MarketDataServiceSchemaDb(settings, NullLogger<DbProvider>.Instance).CreateAsync(["composition_route_plan"], token);
                var marketReport = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath))!, "genuine-es-market-durable-composition-proof.json");
                var verified = await EsMarketDataOwnerProbe.RunWithPersistenceAsync(datasetPath, targets.RuntimePrincipal,
                    metadata.RootElement.GetProperty("Secrets").GetProperty("nats").GetString()!, generation, ownerClock =>
                    {
                        // This narrow storage qualification must never allocate
                        // business IDs or reach another repository implicitly.
                        var factory = new DbContextFactory(new DbContextResolver(_ =>
                            throw new NotSupportedException("The preparation qualification has no cross-repository operation.")));
                        var captures = new MarketDataDbContext(settings, factory, new NoSequenceAllocation(), NullLogger<DbProvider>.Instance, ownerClock);
                        return new(new(database, new DatabentoContractRegistrationRegistry([], options)), new(captures, database));
                    }, marketReport);
                if (verified != 0) throw new InvalidDataException("Genuine market/preparation qualification failed; inspect its redacted report.");
            }
        }
        catch (Exception failure)
        { error = failure.ToString(); foreach (var secret in secrets) error = error.Replace(secret, "[redacted]", StringComparison.Ordinal); if (error.Length > 6000) error = error[..6000]; }
        finally { foreach (var variable in saved) Environment.SetEnvironmentVariable(variable.Key, variable.Value); }
        var report = new { Status = error is null ? "Passed" : "Failed", Scope = "GenuineEsDefinitionAndDurableSessionReferenceOnly",
            Evidence = result, Error = error, MarketAndDurableCompositionChecked = verifyMarket, StrategyActivated = false, OrdersCreated = false, PaidData = false };
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(report)); return error is null ? 0 : 1;
    }
    sealed class NoSequenceAllocation : ISequenceIdGenerator
    {
        public ValueTask<long> GetSequenceIdAsync(SequenceName name, CancellationToken token = default)
            => throw new NotSupportedException("Immutable preparation must not allocate business IDs.");
        public ValueTask<long> GetHighWatermarkAsync(SequenceName name, CancellationToken token = default)
            => throw new NotSupportedException("Immutable preparation must not inspect business sequences.");
    }
}
