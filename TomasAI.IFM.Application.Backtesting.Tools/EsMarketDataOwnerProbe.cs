using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Shared.FuturesVwapSignal;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

/// <summary>Genuine file/normal publisher/actual isolated NATS actor mechanics.
/// Receiver actors only validate envelopes; they are not strategy/financial
/// actors. No order is created. This cannot satisfy the P4/P7 trading gate.</summary>
internal static class EsMarketDataOwnerProbe
{
    sealed class Store : IEmulatorLedgerStore
    {
        readonly InMemoryEmulatorLedgerStore inner = new(); internal int Writes;
        public EmulatorLedgerCheckpoint? Load() => inner.Load();
        public void Save(EmulatorLedgerCheckpoint value) { inner.Save(value); Writes++; }
    }
    sealed class LiveSink : ITickLiveEventSink
    {
        internal long Quotes, Trades; internal decimal Volume;
        public ValueTask OnQuoteAsync(LiveTickQuoteServiceEvent value) { Quotes++; return ValueTask.CompletedTask; }
        public ValueTask OnTradeAsync(LiveTickTradeServiceEvent value) { Trades++; Volume += value.Trade.Size; return ValueTask.CompletedTask; }
    }
    sealed class Receiver(ActorMailboxId id, IActorMailbox mailbox, ReplayTimeProvider clock) : IActor
    {
        public ActorMailboxId Id => id; public IActorMailbox Mailbox => mailbox; public bool IsRunning => true;
        internal long Count;
        public ValueTask StartAsync(IActorSupervisor supervisor) => ValueTask.CompletedTask;
        public ValueTask StopAsync() => ValueTask.CompletedTask;
        public ValueTask HandleMessageAsync(IActorMessage message)
        {
            if (clock.ReplayFrameId is null || message.Origin?.ReplayFrameId != clock.ReplayFrameId)
                throw new InvalidDataException("Genuine publication lost its causal frame.");
            var decoded = message.Subject.Verb switch
            {
                FuturesTickQuoteDataChangedEvent.Verb => message.AsEvent<FuturesTickQuoteDataChangedEvent>() is not null,
                FuturesTickTradeDataChangedEvent.Verb => message.AsEvent<FuturesTickTradeDataChangedEvent>() is not null,
                FuturesMarketPriceUpdatedRealtimeEvent.Verb => message.AsEvent<FuturesMarketPriceUpdatedRealtimeEvent>() is not null,
                _ => false
            };
            if (!decoded) throw new InvalidDataException("Genuine publication failed typed normal-envelope decoding.");
            Interlocked.Increment(ref Count); return ValueTask.CompletedTask;
        }
    }

    internal static async Task<int> RunAsync(string manifestPath, string credentialsPath, string reportPath)
    {
        var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllBytesAsync(credentialsPath))!;
        return await RunCoreAsync(manifestPath, credentials, reportPath);
    }

    internal sealed record Persistence(ReplayEsReferencePersistence References, ReplayEsCompositionPersistence Composition);
    internal static Task<int> RunWithPersistenceAsync(string manifestPath, string username, string password, ReplayGeneration generation,
        Func<ReplayTimeProvider, Persistence> persistence, string reportPath) => RunCoreAsync(manifestPath,
            new Dictionary<string, string> { ["nats-user"] = username, ["nats-runtime"] = password }, reportPath, generation, persistence);

    static async Task<int> RunCoreAsync(string manifestPath, Dictionary<string, string> credentials, string reportPath,
        ReplayGeneration? generation = null, Func<ReplayTimeProvider, Persistence>? persistenceFactory = null)
    {
        var dataset = JsonSerializer.Deserialize<ReplayEsDataset>(await File.ReadAllBytesAsync(manifestPath))
            ?? throw new InvalidDataException("Missing frozen ES dataset.");
        using var physical = new CancellationTokenSource(TimeSpan.FromMinutes(20), TimeProvider.System);
        var token = physical.Token;
        var clock = new ReplayTimeProvider(dataset.InitialHistoryStartUtc, generation ?? new(Guid.NewGuid(), 1));
        var persistence = persistenceFactory?.Invoke(clock);
        var barrier = new ReplayCausalBarrier(clock.Identity); var registry = new ReplayCausalWorkRegistry(clock, barrier);
        var container = new ContainerInstance(type => type == typeof(IActorThreadQueue) ? new ActorThreadQueueV2()
            : type == typeof(IRealtimePublicationCapture) ? null! : throw new InvalidOperationException("Unexpected technical actor dependency."));
        var supervisor = new ActorSupervisor(container, NullLogger<ActorSupervisor>.Instance,
            new ActorAdmissionOptions(), new ActorAdmissionController(new ActorAdmissionOptions()), messageOriginScope: registry);
        var receivers = new[] { FuturesTickTradeDataChangedEvent.Actor, FuturesMarketPriceUpdatedRealtimeEvent.Actor, FuturesVwapSourceCheckpoint.Actor }
            .Distinct().Select(name => new ActorMailboxId(ActorType.Realtime, name))
            .Select(id => new Receiver(id, new ActorMailbox(supervisor, id), clock)).ToArray();
        foreach (var receiver in receivers) supervisor.AddActor(receiver);
        await using var connection = new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,
            new NatsAuthOpts { Username = credentials.GetValueOrDefault("nats-user", "ifm_backtest_runtime"), Password = credentials["nats-runtime"] });
        var options = new BacktestingNatsOptions(clock.Identity, clock, connection, registry);
        await using var consumer = new NatsActorConsumer(options, NullLogger<NatsActorConsumer>.Instance);
        await using var producer = new NatsActorProducer(options, NullLogger.Instance);
        await using var publisher = new TickAggregationEventPublisher(supervisor, timeProvider: clock, replayBinding: registry);
        var liveSink = new LiveSink();
        var pool = new TickQuoteBufferPool([(1, 8)]); var store = new Store();
        var emulatorClock = new BacktestingEmulatorClock(clock);
        var ledger = new EmulatorLedger(emulatorClock.CreateScenario("BACKTEST_OWNER_PROOF", 1_000_000, 1, TimeSpan.FromSeconds(2)), emulatorClock, store);
        var active = false; string? error = null; object? evidence = null;
        try
        {
            await consumer.StartAsync(supervisor, ActorType.Realtime, "", token);
            var id = new ActorMailboxId(ActorType.Realtime, FuturesTickTradeDataChangedEvent.Actor);
            await producer.StartAsync(id, token); supervisor.AddProducer(id, producer);
            Console.WriteLine("Preparing genuine ES source, metadata and quiet initial history; no orders or business publications.");
            await using var owner = await ReplayEsMarketDataOwner.PrepareAsync(dataset, clock, barrier, registry,
                publisher, pool, liveSink, ledger, emulatorClock, () => active, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(15), token,
                references: persistence?.References, compositionPersistence: persistence?.Composition);
            if (receivers.Any(r => r.Count != 0) || liveSink.Trades != 0 || store.Writes != 0
                || owner.Api.DatasetRecoveryOwnership != MarketDataRecoveryOwnership.FileReplay || owner.Api.GetRuntimeStatus().IsRunning)
                throw new InvalidDataException("Quiet source preparation leaked business work.");
            var stoppedBackend = await owner.Api.GetBackendStatusAsync(token);
            if (stoppedBackend.Ready || stoppedBackend.Datasets.Any(d => d.Running || d.Healthy))
                throw new InvalidDataException("Prepared source reported an active/healthy feed before typed startup.");
            if (persistence is not null)
            {
                var preparedContracts = await owner.Api.PrepareSessionAsync(dataset.ValueDate, token);
                if (preparedContracts.Length != 1 || preparedContracts[0].ContractId != dataset.Contract || !preparedContracts[0].Rollover)
                    throw new InvalidDataException("Durable source preparation did not publish its committed ES role.");
            }
            // Explicit technical lifecycle call, not a production StartApplication
            // or strategy qualification. The real worker uses its typed feed actor.
            await owner.Api.StartAsync(dataset.ValueDate, cancellationToken: token);
            var startedBackend = await owner.Api.GetBackendStatusAsync(token);
            if (!startedBackend.Ready || startedBackend.RecoveryOwnership != MarketDataRecoveryOwnership.FileReplay
                || startedBackend.Datasets.Count != 1 || startedBackend.Datasets[0] is not { Role: "Futures", Dataset: "GLBX.MDP3", Running: true, Healthy: true }
                || startedBackend.Datasets[0].GenerationId != clock.WorkerGenerationId)
                throw new InvalidDataException("Backend readiness did not observe the actual selected native ES owner.");
            var ema = await owner.Api.ReadEmaSeedBarsAsync(dataset.Contract, TimeFrameType.FiveMinutes, 200, token);
            var atr = await owner.Api.ReadFiveMinuteSeedBarsAsync(dataset.Contract, token);
            var adx = await owner.Api.ReadIndicatorSeedBarsAsync(dataset.Contract, TimeFrameType.OneMinute, token);
            if (ema.Length != 200 || atr.Length != 48 || adx.Length != 48
                || !owner.Api.TryGetFuturesSessionStatistics(dataset.Contract, out var initial))
                throw new InvalidDataException("Prepared native/seed API is incomplete.");
            await publisher.StartAsync(token); active = true;
            var scheduled = 0;
            var compositionCommitted = false;
            using var businessTimer = owner.BusinessSchedule.Schedule("GenuineOwnerTechnicalTimerProof",
                TimeSpan.FromMilliseconds(500), Timeout.InfiniteTimeSpan, async dueCancellation =>
                {
                    dueCancellation.ThrowIfCancellationRequested();
                    var frame = clock.ReplayFrameId;
                    if (frame is null || clock.GetUtcNow() != dataset.BusinessStartUtc.AddMilliseconds(500))
                        throw new InvalidDataException("Technical logical activity ran outside its admitted timer frame.");
                    await Task.Yield();
                    if (clock.ReplayFrameId != frame) throw new InvalidDataException("Technical logical activity lost its frame across await.");
                    if (persistence is not null)
                    {
                        // This technical workflow key does not represent a
                        // trading workflow or authorize an order. It qualifies
                        // genuine quote capture and the normal persistence port.
                        var contract = await owner.Api.GetFuturesContractAsync(dataset.Contract)
                            ?? throw new InvalidDataException("The actual ES source definition is unavailable.");
                        var plan = new CompositionMarketDataPlan { ValueDate = dataset.ValueDate, ScopeComplete = true,
                            Futures = [ReplayEsCompositionPreparation.Definition(contract)] };
                        var key = new CompositionPreparationKey(Guid.NewGuid(), 1, dataset.OriginalDefinitions.Sha256);
                        var captured = await owner.Api.PrepareCompositionAsync(key, plan, "Daily", clock.GetUtcNow().AddSeconds(5), dueCancellation);
                        if (captured.Failure is not null || captured.Preparation is not { } prepared)
                            throw new InvalidDataException("Normal genuine-book preparation failed: " + captured.Failure?.Code);
                        CompositionPreparationService.Validate(prepared);
                        var restored = await persistence.Composition.Preparations.ReadAsync(key, dueCancellation);
                        var repeated = await owner.Api.PrepareCompositionAsync(key, plan, "Daily", clock.GetUtcNow().AddSeconds(5), dueCancellation);
                        var observed = prepared.Snapshot.Instruments.Single().Instrument.Quote;
                        if (restored?.Digest != prepared.Digest || repeated.Preparation?.Digest != prepared.Digest || observed is null
                            || observed.GenerationId != clock.WorkerGenerationId || observed.EventAtUtc > clock.GetUtcNow()
                            || prepared.DiscoveryLease is not null || prepared.Snapshot.Instruments.Single().Instrument.FutureDefinition?.Multiplier != 50)
                            throw new InvalidDataException("Genuine immutable composition persistence/retry disagreed.");
                        compositionCommitted = true;
                    }
                    scheduled++;
                });
            Console.WriteLine("Quiet preparation verified; replaying the genuine interval through normal publication and actual isolated actor transport.");
            // The cold compressed DBN scan must reach the requested interval
            // before yielding. Retain the already-qualified two-minute progress
            // watchdog; this is separate from the original whole-read budget.
            var completed = await owner.RunAsync(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(15), token);
            if (barrier.OutstandingCount != 0 || receivers.Sum(r => r.Count) == 0 || liveSink.Trades == 0 || scheduled != 1
                || !owner.Api.TryGetFuturesSessionStatistics(dataset.Contract, out var final)
                || final.Volume != initial.Volume + liveSink.Volume || store.Writes != 0
                || ledger.Journal.Length != 0 || ledger.Snapshot().Positions.Length != 0)
                throw new InvalidDataException("Genuine normal publication arithmetic, actor drain or idle-ledger isolation failed.");
            evidence = new { owner.InitialHistoryInputs, completed.InputFrames, completed.TimerFrames,
                completed.EndedAtUtc, AdmittedAsyncBusinessTimers = scheduled, NativeInitialVolume = initial.Volume, NativeFinalVolume = final.Volume,
                OriginalBusinessTrades = liveSink.Trades, OriginalBusinessVolume = liveSink.Volume,
                QuoteDeliveries = liveSink.Quotes, ActualActorEvents = receivers.Sum(r => r.Count), LedgerCheckpointWrites = store.Writes,
                EmaSeedBars = ema.Length, AtrSeedBars = atr.Length, AdxSeedBars = adx.Length,
                NativeBackendStatusQualified = true, NormalDurableCompositionCaptureQualified = compositionCommitted };
        }
        catch (Exception failure)
        {
            error = failure.ToString(); foreach (var secret in credentials.Values) error = error.Replace(secret, "[redacted]", StringComparison.Ordinal);
            if (error.Length > 6000) error = error[..6000];
        }
        finally
        {
            active = false;
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await publisher.StopAsync(shutdown.Token); await consumer.StopAsync(shutdown.Token); await supervisor.ShutdownAsync(shutdown.Token);
            pool.Dispose();
        }
        var report = new { Status = error is null ? "Passed" : "Failed", Scope = "GenuineEsMarketOwnerNormalPublicationAndTechnicalActorDeliveryOnly",
            Evidence = evidence, Error = error, StrategyActorsStarted = false, OrdersCreated = false, PaidData = false };
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(report)); return error is null ? 0 : 1;
    }
}
