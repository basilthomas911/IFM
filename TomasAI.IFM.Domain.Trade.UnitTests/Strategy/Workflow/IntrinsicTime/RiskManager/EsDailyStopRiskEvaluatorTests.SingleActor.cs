using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Identity;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.RiskManager;

public sealed partial class EsDailyStopRiskEvaluatorTests
{
    static long NativeNs(DateTime utc) => (utc - DateTime.UnixEpoch).Ticks * 100;

    // Genuine session/monitor calculations and actual emulator fills, with controlled indicators and supplied financial authority.
    // This does not qualify actual publisher loading, PostgreSQL financial adoption or full application startup.
    static EsDailySessionDefinition NativeSession(EsDailyStrategyKind kind, decimal entry, DateTime signalTime)
    {
        var bullish = kind is EsDailyStrategyKind.MorningBull or EsDailyStrategyKind.AfternoonBullFade;
        var dc = kind switch { EsDailyStrategyKind.MorningBull => entry - 3.75m,
            EsDailyStrategyKind.MorningBear => entry + 7.5m, EsDailyStrategyKind.AfternoonBullFade => entry - 15.25m, _ => entry + 18m };
        var prices = kind switch
        {
            EsDailyStrategyKind.MorningBull => new[] { dc, dc - 15, dc, entry },
            EsDailyStrategyKind.MorningBear => new[] { dc + 15, dc, entry },
            EsDailyStrategyKind.AfternoonBullFade => new[] { dc, dc - 15, dc, entry },
            _ => new[] { dc + 15, dc, dc - 15, entry }
        };
        var date = DateOnly.FromDateTime(signalTime);
        var session = new EsDailySessionDefinition { Id = new(Guid.NewGuid(), date, "ES20261218", "RawWithInitialBarCalibration.v1"),
            Activation = new() { SourceEpoch = Guid.NewGuid(), RthOpenUtc = date.ToDateTime(new TimeOnly(14, 30), DateTimeKind.Utc),
                FlattenUtc = date.ToDateTime(new TimeOnly(20, 55), DateTimeKind.Utc), MorningBear = new(),
                History = new(new(Guid.NewGuid(), "RawWithInitialBarCalibration.v1"), 0, [], []),
                Guard = new() { ForecastMonth = new(date.Year, date.Month, 1), CalculationEventId = Guid.NewGuid(),
                    AtrQ40 = 2, EfficiencyQ40 = 2, VwapQ80 = 100, RthReturnQ80 = 100, DownsideQ60 = 1 } } };
        var detector = new EsDailyOriginalAsymmetricDetector();
        for (var index = 0; index < prices.Length; index++)
        {
            var at = signalTime.AddMinutes(index + 1 - prices.Length);
            session = EsDailySessionCalculation.Observe(session, new(index + 1, NativeNs(at), prices[index], 10,
                NativeIndicators(at, bullish)), detector);
        }
        return session;
    }

    static EsDailyIndicatorEvidence NativeIndicators(DateTime utc, bool bullish) => new()
    {
        EmaEventId = Guid.NewGuid(), AtrEventId = Guid.NewGuid(), BarEndNs = NativeNs(utc.AddMinutes(-5)),
        PublishedNs = NativeNs(utc.AddMinutes(-4)), Ema20 = bullish ? 6002 : 5998, Ema50 = 6000,
        Ema200 = bullish ? 5998 : 6002, Atr14 = 15
    };

    static async Task SingleActorRoundTrip(PreparedActorCalculation prepared, EsDailyEntryEvidence evidence,
        EsDailySessionDefinition session, CapacityRequirements requirements)
    {
        var now = DateTime.UnixEpoch.AddTicks(evidence.Decision.SignalNs / 100);
        var clock = new RoundTripClock(now);
        // Preserve the existing Development emulator's legacy principal economics. The fund has a $50k envelope
        // inside a $1m synthetic account; this is not a margin-policy or real financial-ledger qualification.
        const decimal accountCash = 1_000_000m;
        var grant = prepared.Grant with { BookId = 1, GrantRevision = 1, InitialAccountCash = accountCash,
            MaximumConsumedIntents = 100, Envelope = prepared.Grant.Envelope,
            Limits = requirements.Exposures.Select(value => new CapacityLimit(value.ScopeKind, value.ScopeKey,
                value.Measure, value.Unit, Math.Abs(value.Amount))).ToArray() };
        var ledger = new EmulatorLedger(new(grant.AccountAlias, "USD", accountCash, .65m, TimeSpan.FromSeconds(2)), clock);
        ITradeBroker broker = new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger), new EmulatedBrokerAccount(ledger), timeProvider: clock);
        var recoveryRequest = new BrokerSubmissionRecoveryRequest(grant.AccountAlias, 0, 0, 1000);
        var recovery = await broker.CaptureSubmissionRecoveryAsync(recoveryRequest);
        var context = Substitute.For<ICommandActorContext<EsDailyTradeExecutionCommandActor>>();
        context.ActorId.Returns(new ActorMailboxId(ActorType.Command, EsDailyTradeExecutionCommandActor.ActorName));
        var bootstrap = new ActorSystemBootstrap(); bootstrap.RequireCoordinatedStartup(); bootstrap.Complete(); await bootstrap.ActivateAsync(default);
        var permit = new EsDailyExecutionHostPermit();
        var buffer = new EsDailyExecutionSourceBuffer(64);
        var facts = new ConcurrentQueue<EsDailyTradeExecutionChangedEvent>();
        using var stop = new CancellationTokenSource();
        var writer = buffer.RunWriterAsync((events, _) => { foreach (var value in events) facts.Enqueue(value); return Task.CompletedTask; }, stop.Token);
        await using var actor = new EsDailyTradeExecutionCommandActor(context, broker, new RoundTripPool(SequenceName.Trade_OrderId, 100),
            new RoundTripPool(SequenceName.Trade_OrderId, 200), new RoundTripPool(SequenceName.Trade_TradeId, 300), buffer,
            new(true, grant.Lane, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)), permit, bootstrap,
            prepared.Evaluator, NullLogger<EsDailyTradeExecutionCommandActor>.Instance, clock);
        try
        {
            await ((ICommandActor<EsDailyTradeExecutionCommandActor>)actor).OnStartup(context);
            var route = new ActorSubject(ActorType.Command, ArmEsDailyExecutionCommand.Actor, ArmEsDailyExecutionCommand.Verb, grant.Lane);
            Assert.True(actor.ApplyPreparedControl(new AdoptEsDailySubmissionRecoveryCommand { CommandId = Guid.NewGuid(),
                Subject = route with { Verb = AdoptEsDailySubmissionRecoveryCommand.Verb }, EntityId = new(grant.Lane),
                OwnerGeneration = grant.OwnerGeneration, Evidence = EsDailyBrokerRecoveryNormalizer.Normalize(grant, recovery, recoveryRequest.RecoveryOperationId) }, permit).Success);
            Assert.True(actor.ApplyPreparedControl(new ArmEsDailyExecutionCommand { CommandId = Guid.NewGuid(), Subject = route,
                EntityId = new(grant.Lane), OwnerGeneration = grant.OwnerGeneration, Grant = grant,
                BrokerOwnerEpoch = recovery.OwnerEpoch, RecoveryCommitRevision = recovery.CommitRevision }, permit).Success);
            var exposure = new EsDailyExposureEvidence { BrokerOwnerEpoch = recovery.OwnerEpoch, SnapshotRevision = recovery.CommitRevision,
                ObservedAtUtc = now, ConfirmedCash = accountCash, CoverageComplete = true };
            void Adopt(EsDailyExposureEvidence value)
            {
                var adopted = actor.ApplyPreparedControl(new AdoptEsDailyExposureEvidenceCommand
                    { CommandId = Guid.NewGuid(), Subject = route with { Verb = AdoptEsDailyExposureEvidenceCommand.Verb }, EntityId = new(grant.Lane),
                        OwnerGeneration = grant.OwnerGeneration, Evidence = value }, permit);
                Assert.True(adopted.Success, adopted.ErrorMessage);
            }
            var opening = prepared.Opening with { Proposal = prepared.Opening.Proposal! with { BrokerOwnerEpoch = recovery.OwnerEpoch,
                SnapshotRevision = exposure.SnapshotRevision } };
            opening = opening with { Proposal = opening.Proposal! with
                { PayloadHash = TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.EsDailyExecutionPayloadHash.Compute(opening.Proposal!) } };
            var accepted = await actor.TryExecute(opening);
            Assert.Equal("Accepted", accepted.Outcome);
            Assert.True(ledger.TryMatch(accepted.BrokerOrderId,
                [new(grant.ExactContract, opening.Proposal!.LimitPrice, opening.Proposal.LimitPrice, 10, 10, now, 1, 1)]));
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (buffer.DurableRevision < actor.StateRevision) await Task.Delay(1, deadline.Token);
            var reserved = Assert.Single(facts, value => value.Transition == EsDailyExecutionTransition.Reserved);
            Assert.NotNull(reserved.Proposal!.CalculatedRiskEvidence);
            var account = await broker.GetAccountSnapshotAsync();
            Assert.Equal(evidence.Decision.TradeDirection, Assert.Single(account.Positions).SignedQuantity);
            var position = exposure with { SnapshotRevision = account.SourceSequence, TradeId = reserved.Hold!.TradeId,
                SignedPosition = evidence.Decision.TradeDirection, PositionGeneration = Guid.NewGuid(), Contract = grant.ExactContract,
                ConfirmedCash = account.CashBalance, CoveredSubmissionIds = [opening.Proposal.IntentId] };
            Adopt(position);
            var monitor = EsDailyMonitoring.Start(evidence, Guid.NewGuid(), opening.Proposal.LimitPrice, NativeNs(now),
                evidence.Decision.SignalOrdinal + 1, evidence.Decision.TrailDistance, true, grant.ValidUntilUtc, .65m);
            Assert.Null(monitor.ExitReason);
            var exit = evidence.Decision.Policy == EsDailyPolicyIds.MorningBear ? evidence.Decision.DcPrice - 18m
                : monitor.Target ?? throw new InvalidOperationException("Missing researched target.");
            exit = evidence.Decision.TradeDirection == 1 ? decimal.Ceiling(exit * 4) / 4 : decimal.Floor(exit * 4) / 4;
            clock.Now = now.AddMilliseconds(1);
            var ordinal = session.LastOrdinal + 1;
            var next = EsDailySessionCalculation.Observe(session, new(ordinal, NativeNs(clock.Now), exit, 10,
                NativeIndicators(clock.Now, evidence.Decision.WaveDirection == 1)), new EsDailyOriginalAsymmetricDetector());
            monitor = EsDailyMonitoring.Observe(monitor, new(evidence.SourceEpoch, grant.ExactContract, session.Id.Date,
                ordinal, NativeNs(clock.Now), exit, 10, next.BullWave?.FirstExtensionObserved == true, next.BullWave?.Direction ?? 0,
                next.BearWave?.FirstExtensionObserved == true, next.BearWave?.Direction ?? 0));
            Assert.NotNull(monitor.ExitReason);
            var producer = new EsDailyExecutionCommandProducer(permit, clock);
            producer.Publish(grant, position, permit);
            Assert.True(producer.TryCreateClosing(Guid.NewGuid(), opening.Proposal.Strategy, ordinal, exit, out var closing));
            var closed = await actor.TryExecute(closing!);
            Assert.Equal("Accepted", closed.Outcome);
            Assert.True(ledger.TryMatch(closed.BrokerOrderId, [new(grant.ExactContract, exit, exit, 10, 10, clock.Now, 1, 2)]));
            var flat = await broker.GetAccountSnapshotAsync();
            Assert.Empty(flat.Positions);
            Assert.Equal(accountCash + evidence.Decision.TradeDirection * (exit - opening.Proposal.LimitPrice) * 50 - 1.30m, flat.CashBalance);
            Assert.Equal(2, ledger.Journal.Count(value => value.Kind == "Place"));
            Adopt(position with { SnapshotRevision = flat.SourceSequence, ObservedAtUtc = clock.Now, SignedPosition = 0,
                TradeId = 0, PositionGeneration = Guid.Empty, Contract = string.Empty, ConfirmedCash = flat.CashBalance,
                CoveredSubmissionIds = [closing!.Proposal!.IntentId] });
            Assert.True(actor.ApplyPreparedControl(new ArmEsDailyExecutionCommand { CommandId = Guid.NewGuid(), Subject = route,
                EntityId = new(grant.Lane), OwnerGeneration = grant.OwnerGeneration, Grant = grant,
                BrokerOwnerEpoch = recovery.OwnerEpoch, RecoveryCommitRevision = recovery.CommitRevision }, permit).Success);
            while (buffer.DurableRevision < actor.StateRevision) await Task.Delay(1, deadline.Token);
            var artifacts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.test-results/es-daily-single-actor-implementation"));
            Directory.CreateDirectory(artifacts);
            await File.WriteAllTextAsync(Path.Combine(artifacts, $"native-roundtrip-{opening.Proposal.Strategy}.json"),
                System.Text.Json.JsonSerializer.Serialize(new { Scope = "Genuine C# calculations and emulator; supplied authority, memory source writer; not full application/financial adoption",
                    Policy = evidence.Decision.Policy, evidence.Decision.DcPrice, evidence.Decision.Threshold, evidence.Decision.EntryFraction,
                    evidence.Decision.TrailDistance, EntryPrice = opening.Proposal.LimitPrice, ExitPrice = exit, monitor.ExitReason,
                    GrossPnlUsd = evidence.Decision.TradeDirection * (exit - opening.Proposal.LimitPrice) * 50,
                    CommissionsUsd = 1.30m, NetPnlUsd = flat.CashBalance - accountCash, BrokerPlacements = 2,
                    FinalBrokerPositions = flat.Positions.Length, actor.IsPrepared, buffer.DurableRevision,
                    FinancialLedgerAdoptionQualified = false, LiveOrders = false }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        finally { await actor.DisposeAsync(); stop.Cancel(); try { await writer; } catch (OperationCanceledException) { } }
    }

    sealed class RoundTripClock(DateTime utc) : TimeProvider, IEmulatorClock
    {
        public DateTime Now = utc;
        public DateTime UtcNow => Now;
        public override DateTimeOffset GetUtcNow() => new(Now);
    }
    sealed class RoundTripPool(SequenceName sequence, int first) : ICachedSequenceIdPool
    {
        int current = first;
        public string Owner => "controlled-native-strategy-component";
        public SequenceName Sequence => sequence;
        public int Available => 100;
        public bool TryGetNext(out long value) { value = Interlocked.Increment(ref current); return true; }
        public ValueTask ReplenishAsync(CancellationToken cancellationToken = default) => throw new InvalidOperationException("No hot refill.");
    }
}
